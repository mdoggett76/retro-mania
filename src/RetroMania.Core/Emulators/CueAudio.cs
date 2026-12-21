using System.Text;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Emulators;

/// <summary>
/// Makes a disc's music playable in cores that only read plain audio. Homebrew CD games often ship a cue sheet
/// whose music tracks are MP3 files, which the Amiga core (PUAE) is built without: the game runs with no music.
/// The tracks are unpacked once to WAV files beside the originals, with a second cue sheet that names them.
/// </summary>
public static partial class CueAudio
{
    private const int Rate = 44100;
    private const int SectorBytes = 2352;

    [GeneratedRegex("^(\\s*FILE\\s+)\"?(.+?\\.mp3)\"?\\s+MP3\\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Mp3Line();

    /// <summary>The cue sheet made for <paramref name="cuePath"/>, whether or not it exists yet.</summary>
    public static string WavSheetOf(string cuePath) =>
        Path.Combine(Path.GetDirectoryName(cuePath)!, Path.GetFileNameWithoutExtension(cuePath) + " (wav).cue");

    /// <summary>
    /// The sheet to hand to the emulator: the one given, or for a sheet with MP3 tracks a copy that names WAV
    /// files, which are made the first time. Anything going wrong leaves the game to start as it was.
    /// </summary>
    public static string Playable(string cuePath)
    {
        try
        {
            if (!Path.GetExtension(cuePath).Equals(".cue", StringComparison.OrdinalIgnoreCase) || !File.Exists(cuePath))
                return cuePath;
            var lines = File.ReadAllLines(cuePath);
            if (!lines.Any(l => Mp3Line().IsMatch(l)))
                return cuePath;

            var folder = Path.GetDirectoryName(cuePath)!;
            for (var i = 0; i < lines.Length; i++)
            {
                if (Mp3Line().Match(lines[i]) is not { Success: true } m)
                    continue;
                var mp3 = Path.Combine(folder, m.Groups[2].Value);
                var wavName = Path.ChangeExtension(m.Groups[2].Value, ".wav");
                var wav = Path.Combine(folder, wavName);
                if (!File.Exists(mp3))
                    return cuePath;
                if (!File.Exists(wav) || File.GetLastWriteTimeUtc(wav) < File.GetLastWriteTimeUtc(mp3))
                    Decode(mp3, wav);
                lines[i] = $"{m.Groups[1].Value}\"{wavName}\" WAVE";
            }
            var sheet = WavSheetOf(cuePath);
            var text = string.Join("\r\n", lines) + "\r\n";
            if (!File.Exists(sheet) || File.ReadAllText(sheet) != text)
                File.WriteAllText(sheet, text, new UTF8Encoding(false));
            return sheet;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
                                      or ArgumentException or NotSupportedException or IndexOutOfRangeException or NullReferenceException)
        {
            return cuePath;
        }
    }

    /// <summary>Unpacks an MP3 to CD audio: 44.1 kHz, stereo, 16 bit, a whole number of disc sectors long.</summary>
    public static void Decode(string mp3Path, string wavPath)
    {
        var temp = wavPath + ".part";
        try
        {
            using (var mp3 = new NLayer.MpegFile(mp3Path))
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            using (var writer = new BinaryWriter(output))
            {
                var channels = Math.Max(1, mp3.Channels);
                var rate = mp3.SampleRate > 0 ? mp3.SampleRate : Rate;
                writer.Write(new byte[44]);
                var buffer = new float[channels * 8192];
                // For other rates: the position in the source of the next frame to write, and the last frame read.
                double position = 0;
                long sourceFrame = 0;
                float lastL = 0, lastR = 0;
                long written = 0;
                int read;
                while ((read = mp3.ReadSamples(buffer, 0, buffer.Length)) > 0)
                {
                    for (var i = 0; i + channels <= read; i += channels)
                    {
                        var l = buffer[i];
                        var r = channels > 1 ? buffer[i + 1] : l;
                        if (rate == Rate)
                        {
                            Write(writer, l, r);
                            written++;
                        }
                        else
                        {
                            // Straight-line resampling between this frame and the one before.
                            while (position <= sourceFrame)
                            {
                                var t = (float)(position - (sourceFrame - 1));
                                Write(writer, lastL + ((l - lastL) * t), lastR + ((r - lastR) * t));
                                written++;
                                position += (double)rate / Rate;
                            }
                        }
                        (lastL, lastR) = (l, r);
                        sourceFrame++;
                    }
                }
                var bytes = written * 4;
                var pad = (int)((SectorBytes - (bytes % SectorBytes)) % SectorBytes);
                writer.Write(new byte[pad]);
                bytes += pad;

                output.Position = 0;
                writer.Write("RIFF"u8);
                writer.Write((uint)(36 + bytes));
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)2);
                writer.Write(Rate);
                writer.Write(Rate * 4);
                writer.Write((short)4);
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write((uint)bytes);
            }
            File.Move(temp, wavPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static void Write(BinaryWriter writer, float left, float right)
    {
        writer.Write((short)Math.Clamp((int)MathF.Round(left * 32767f), short.MinValue, short.MaxValue));
        writer.Write((short)Math.Clamp((int)MathF.Round(right * 32767f), short.MinValue, short.MaxValue));
    }
}

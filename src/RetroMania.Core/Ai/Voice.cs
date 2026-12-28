using System.Buffers.Binary;

namespace RetroMania.Core.Ai;

/// <summary>How the Virtual Assistant hears and speaks.</summary>
public enum VoiceMode
{
    Off,

    /// <summary>Windows' own speech: free, and nothing leaves this PC.</summary>
    Windows,

    /// <summary>The AI service's speech (OpenAI): more accurate, costs a little, and the recording is sent to the service.</summary>
    Ai,
}

/// <summary>The AI service's speech models, as the user set them or as usual.</summary>
public sealed record VoiceModels(string Listen, string Speak, string Voice)
{
    public static VoiceModels Usual { get; } = new("gpt-4o-transcribe", "gpt-4o-mini-tts", "alloy");
}

/// <summary>
/// Decides when someone has finished speaking, from the sound coming in from the microphone: recording
/// stops after a pause that follows speech, when nothing is said at all, or at the longest time allowed.
/// </summary>
public sealed class SpeechEnd(int sampleRate, double pauseSeconds = 1.3, double waitSeconds = 6, double longestSeconds = 20, int loudness = 900)
{
    private long _samples;
    private long _quiet;

    /// <summary>Whether anything loud enough to be speech has been heard.</summary>
    public bool Heard { get; private set; }

    /// <summary>Takes the next piece of 16-bit mono sound. True when recording should stop.</summary>
    public bool Add(ReadOnlySpan<byte> pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var level = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]));
            _samples++;
            if (level >= loudness)
            {
                Heard = true;
                _quiet = 0;
            }
            else
            {
                _quiet++;
            }
        }
        var seconds = (double)_samples / sampleRate;
        if (seconds >= longestSeconds)
            return true;
        return Heard ? (double)_quiet / sampleRate >= pauseSeconds : seconds >= waitSeconds;
    }

    /// <summary>16-bit mono sound as a WAV file.</summary>
    public static byte[] Wav(ReadOnlySpan<byte> pcm, int sampleRate)
    {
        var wav = new byte[44 + pcm.Length];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), pcm.Length);
        pcm.CopyTo(wav.AsSpan(44));
        return wav;
    }

    /// <summary>An answer as it should be read aloud: no longer than a few sentences' worth, with nothing a voice would stumble on.</summary>
    public static string ForSpeaking(string text, int most = 600)
    {
        text = string.Join(' ', text.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace("*", "").Replace("#", "");
        if (text.Length <= most)
            return text;
        var cut = text.LastIndexOfAny(['.', '!', '?'], most - 1);
        return cut > most / 2 ? text[..(cut + 1)] : text[..most];
    }
}

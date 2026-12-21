using RetroMania.Core.Emulators;
using RetroMania.Core.Import;

namespace RetroMania.Tests;

public class CueAudioTests
{
    [Fact]
    public void A_sheet_without_mp3_tracks_or_with_one_missing_is_left_alone()
    {
        using var tmp = new TempDir();
        var plain = Path.Combine(tmp.Path, "game.cue");
        File.WriteAllText(plain, "FILE \"game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");
        var missing = Path.Combine(tmp.Path, "data.cue");
        File.WriteAllText(missing, "FILE \"data.iso\" BINARY\n  TRACK 01 MODE1/2048\nFILE \"tune.mp3\" MP3\n  TRACK 02 AUDIO\n");

        Assert.Equal(plain, CueAudio.Playable(plain));
        Assert.Equal(missing, CueAudio.Playable(missing));
        Assert.Equal(Path.Combine(tmp.Path, "rom.zip"), CueAudio.Playable(Path.Combine(tmp.Path, "rom.zip")));
        Assert.Equal(Path.Combine(tmp.Path, "data (wav).cue"), CueAudio.WavSheetOf(missing));
    }

    [Theory]
    [InlineData("GhostsNGoblins_AGA_v1.2 (1)", "GhostsNGoblins AGA")]
    [InlineData("Ghosts and Goblins CD32", "Ghosts and Goblins CD32")]
    [InlineData("turbo-sprint-1.0", "turbo-sprint")]
    [InlineData("Level 2", "Level")]
    public void A_download_name_reads_as_a_game_name(string download, string title) =>
        Assert.Equal(title, ModernImport.DownloadTitle(download));

    [Fact]
    public void Real_mp3_tracks_unpack_to_cd_audio()
    {
        var folder = Environment.GetEnvironmentVariable("RM_CDTEST");
        if (folder is null)
            return;
        var sheet = CueAudio.Playable(Path.Combine(folder, "data.cue"));
        Assert.EndsWith("data (wav).cue", sheet);
        var text = File.ReadAllText(sheet);
        Assert.DoesNotContain("MP3", text);
        Assert.Contains("FILE \"data.iso\" BINARY", text);
        foreach (var wav in Directory.GetFiles(folder, "*.wav"))
        {
            var bytes = new FileInfo(wav).Length - 44;
            Assert.True(bytes > 0 && bytes % 2352 == 0, wav);
            using var r = new BinaryReader(File.OpenRead(wav));
            Assert.Equal("RIFF", new string(r.ReadChars(4)));
            Console.WriteLine($"{Path.GetFileName(wav)} {bytes / 176400.0:F1}s");
        }
        Assert.Equal(Directory.GetFiles(folder, "*.mp3").Length, Directory.GetFiles(folder, "*.wav").Length);
    }
}

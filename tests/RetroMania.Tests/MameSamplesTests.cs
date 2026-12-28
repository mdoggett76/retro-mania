using System.IO.Compression;
using RetroMania.Core.Mame;

namespace RetroMania.Tests;

public sealed class MameSamplesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rm-samples-" + Guid.NewGuid().ToString("N"));

    public MameSamplesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Zip(string folder, string name, params string[] entries)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        var path = Path.Combine(_root, folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
            zip.CreateEntry(entry);
        return path;
    }

    private static MameMachine Machine(string name, string title, string? sampleOf, params string[] samples)
    {
        var m = new MameMachine { Name = name, Description = title, SampleOf = sampleOf };
        m.Samples.AddRange(samples);
        return m;
    }

    [Fact]
    public void The_machine_list_gives_each_games_samples()
    {
        using var xml = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            <mame>
              <machine name="dkongjr" sampleof="dkong"><description>Donkey Kong Junior</description>
                <sample name="jump"/><sample name="land"/></machine>
              <machine name="pacman"><description>Pac-Man</description></machine>
            </mame>
            """));
        var machines = MameXml.Read(xml).ToDictionary(m => m.Name);

        Assert.Equal("dkong", machines["dkongjr"].SampleOf);
        Assert.Equal(["jump", "land"], machines["dkongjr"].Samples);
        Assert.Empty(machines["pacman"].Samples);
    }

    [Fact]
    public void A_set_is_missing_when_absent_or_short_of_a_sound_and_games_share_a_set()
    {
        var samples = Path.Combine(_root, "samples");
        Zip("samples", "zaxxon.zip", "0.wav", "1.WAV");
        Zip("samples", "qbert.zip", "fx_17a.wav");
        Directory.CreateDirectory(Path.Combine(samples, "galaga"));
        File.WriteAllText(Path.Combine(samples, "galaga", "bang.flac"), "");
        MameMachine[] machines =
        [
            Machine("dkong", "Donkey Kong", null, "jump", "land"),
            Machine("dkongjr", "Donkey Kong Junior", "dkong", "jump", "roar"),
            Machine("zaxxon", "Zaxxon", null, "0", "1"),
            Machine("qbert", "Q*bert", null, "fx_17a", "fx_22"),
            Machine("galaga", "Galaga", null, "bang"),
            Machine("pacman", "Pac-Man", null),
        ];

        var missing = MameSamples.Missing(machines, [samples]);

        Assert.Equal(["dkong", "qbert"], missing.Select(s => s.Set));
        Assert.Equal(["Donkey Kong", "Donkey Kong Junior"], missing[0].Games);
        Assert.Equal(["jump", "land", "roar"], missing[0].Files);
        Assert.False(missing[0].Partial);
        Assert.Equal("Donkey Kong and 1 more", missing[0].Title);
        Assert.True(missing[1].Partial);
        Assert.Equal(["fx_22"], missing[1].Files);
        Assert.Contains("qbert.zip\tQ*bert\t(has the set, but without: fx_22)", MameSamples.ListText(missing), StringComparison.Ordinal);
    }

    [Fact]
    public void Samples_are_taken_from_a_folder_only_when_they_hold_the_sounds()
    {
        var target = Path.Combine(_root, "samples");
        var good = Zip(Path.Combine("mine", "deep"), "dkong.zip", "jump.wav", "land.wav");
        Zip("mine", "zaxxon.zip", "zaxxon.rom");       // a ROM set of the same name
        Zip("mine", "qbert.zip", "fx_17a.wav");        // samples, but short of one
        MissingSamples[] missing =
        [
            new("dkong", ["Donkey Kong"], ["jump", "land"], false),
            new("zaxxon", ["Zaxxon"], ["0"], false),
            new("qbert", ["Q*bert"], ["fx_17a", "fx_22"], false),
        ];

        var result = MameSamples.AddFrom(Path.Combine(_root, "mine"), missing, target, CancellationToken.None);

        Assert.Equal(1, result.Added);
        Assert.Equal(["qbert.zip"], result.Incomplete);
        Assert.Equal(2, result.StillMissing);
        Assert.Equal(["dkong.zip"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.True(File.Exists(good));
        Assert.Empty(MameSamples.Missing([Machine("dkong", "Donkey Kong", null, "jump", "land")], [target]));
    }

    [Fact]
    public void The_samples_folder_is_the_one_mame_ini_names()
    {
        Assert.Equal([Path.Combine(_root, "samples")], MameSamples.Folders(_root));
        File.WriteAllText(Path.Combine(_root, "mame.ini"), "rompath   roms\nsamplepath                samples;D:\\More Samples\n");
        Assert.Equal([Path.Combine(_root, "samples"), "D:\\More Samples"], MameSamples.Folders(_root));
    }
}

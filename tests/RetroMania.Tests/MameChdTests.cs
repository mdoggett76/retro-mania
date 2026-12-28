using System.Buffers.Binary;
using System.Text;
using RetroMania.App.ViewModels;
using RetroMania.Core.Mame;

namespace RetroMania.Tests;

public sealed class MameChdTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rm-chd-" + Guid.NewGuid().ToString("N"));
    private readonly string _roms;
    private readonly string _source;

    private const string Good = "0123456789abcdef0123456789abcdef01234567";
    private const string Other = "ffffffffffffffffffffffffffffffffffffffff";

    public MameChdTests()
    {
        _roms = Directory.CreateDirectory(Path.Combine(_root, "roms")).FullName;
        _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A file with a CHD header of the given version carrying the given checksum.</summary>
    private static string WriteChd(string path, string sha1, uint version = 5)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[200];
        "MComprHD"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12), version);
        Convert.FromHexString(sha1).CopyTo(bytes, version switch { 5u => 84, 4u => 48, _ => 80 });
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static MameMachine Machine(string name, string disk, string? sha1 = Good, string? cloneOf = null, string? merge = null)
    {
        var m = new MameMachine { Name = name, Description = name + " (game)", CloneOf = cloneOf };
        m.Disks.Add(new MameDisk(disk, sha1, merge, false));
        return m;
    }

    private List<MissingChd> Missing(params MameMachine[] machines) =>
        MameChds.Missing(machines, new MameSetChecker([_roms], machines.ToDictionary(m => m.Name)));

    [Fact]
    public void Lists_the_folder_and_file_mame_expects_and_leaves_out_what_is_there()
    {
        WriteChd(Path.Combine(_roms, "have", "have.chd"), Good);
        var nodump = new MameMachine { Name = "nd", Description = "nd" };
        nodump.Disks.Add(new MameDisk("nd", null, null, true));
        var missing = Missing(Machine("kinst", "kinst"), Machine("have", "have"), nodump,
            Machine("area51", "area51"), Machine("area51a", "area51", cloneOf: "area51", merge: "area51"));

        Assert.Equal(["area51\\area51.chd", "kinst\\kinst.chd"], missing.Select(c => c.RelativePath));
        Assert.Equal("area51\\area51.chd\tarea51 (game)" + Environment.NewLine + "kinst\\kinst.chd\tkinst (game)", MameChds.ListText(missing));
    }

    [Theory]
    [InlineData(5u)]
    [InlineData(4u)]
    [InlineData(3u)]
    public void Reads_the_checksum_from_each_chd_version(uint version)
    {
        Assert.Equal(Good, MameChds.HeaderSha1(WriteChd(Path.Combine(_source, "v.chd"), Good, version)));
    }

    [Fact]
    public void A_file_that_is_not_a_chd_has_no_checksum()
    {
        var path = Path.Combine(_source, "fake.chd");
        File.WriteAllText(path, new string('x', 300));
        Assert.Null(MameChds.HeaderSha1(path));
        Assert.Null(MameChds.HeaderSha1(Path.Combine(_source, "absent.chd")));
    }

    [Fact]
    public void Adds_only_the_missing_chds_of_the_right_version()
    {
        // Two games have a disk of the same name; each must get the one from its own folder.
        var missing = Missing(Machine("gamea", "disk", Good), Machine("gameb", "disk", Other), Machine("old", "old"),
            Machine("fake", "fake"), Machine("absent", "absent"));
        WriteChd(Path.Combine(_source, "deep", "gameb", "disk.chd"), Other);
        WriteChd(Path.Combine(_source, "deep", "gamea", "disk.chd"), Good);
        WriteChd(Path.Combine(_source, "old.chd"), Other);
        File.WriteAllText(Path.Combine(_source, "fake.chd"), new string('x', 300));
        WriteChd(Path.Combine(_source, "unwanted", "unwanted.chd"), Good);

        var results = MameChds.AddFrom(_source, missing, _roms, null, CancellationToken.None).ToDictionary(r => r.Chd.Set, r => r.State);

        Assert.Equal(ChdAddState.Added, results["gamea"]);
        Assert.Equal(ChdAddState.Added, results["gameb"]);
        Assert.Equal(ChdAddState.WrongVersion, results["old"]);
        Assert.Equal(ChdAddState.Failed, results["fake"]);
        Assert.Equal(ChdAddState.NotFound, results["absent"]);
        Assert.Equal(Good, MameChds.HeaderSha1(Path.Combine(_roms, "gamea", "disk.chd")));
        Assert.Equal(Other, MameChds.HeaderSha1(Path.Combine(_roms, "gameb", "disk.chd")));
        Assert.Equal(2, Directory.GetFiles(_roms, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(5, Directory.GetFiles(_source, "*", SearchOption.AllDirectories).Length);
        Assert.Empty(Missing(Machine("gamea", "disk", Good), Machine("gameb", "disk", Other)));
    }

    [Fact]
    public void A_chd_goes_beside_the_sets_zip()
    {
        var second = Directory.CreateDirectory(Path.Combine(_root, "roms2")).FullName;
        File.WriteAllBytes(Path.Combine(second, "kinst.zip"), []);
        var machine = Machine("kinst", "kinst");
        var missing = MameChds.Missing([machine], new MameSetChecker([_roms, second], new Dictionary<string, MameMachine> { ["kinst"] = machine }));
        WriteChd(Path.Combine(_source, "kinst.chd"), Good);

        MameChds.AddFrom(_source, missing, _roms, null, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(second, "kinst", "kinst.chd")));
    }

    [Fact]
    public void A_game_that_loads_a_chd_is_marked_so_the_list_can_show_only_those()
    {
        Assert.Equal(MameLibrary.NeedsChd, MameLibrary.ToGame(Machine("kinst", "kinst")).Chipset);
        Assert.Null(MameLibrary.ToGame(new MameMachine { Name = "pacman", Description = "Pac-Man" }).Chipset);
        var undumped = new MameMachine { Name = "nd", Description = "nd" };
        undumped.Disks.Add(new MameDisk("nd", null, null, true));
        Assert.Null(MameLibrary.ToGame(undumped).Chipset);
    }

    [Fact]
    public void The_list_summary_counts_other_versions_apart()
    {
        Assert.Equal("1 CHD file is missing for games that would be added to your library. 45 CHD files more are for other versions of games you already have: tick the box to list them too.",
            ArcadeSettingsViewModel.ChdListSummary(1, 45, false));
        Assert.Equal("No CHDs are missing for games that would be added to your library. 1 CHD file more is for other versions of games you already have, and listed too.",
            ArcadeSettingsViewModel.ChdListSummary(0, 1, true));
        Assert.Equal("3 CHD files are missing for games that would be added to your library.", ArcadeSettingsViewModel.ChdListSummary(3, 0, false));
    }

    [Fact]
    public void The_summary_says_what_was_added_and_what_was_left_out()
    {
        var chd = new MissingChd("old", "Old", "old", "old", Good, null);
        Assert.Equal("None of the missing CHDs were in that folder.", ArcadeSettingsViewModel.ChdSummary(0, [], 4));
        Assert.Equal("2 CHDs added; 1 left out because they are a different version from the one this MAME needs (old\\old.chd); 3 still missing.",
            ArcadeSettingsViewModel.ChdSummary(2, [new ChdAddResult(chd, ChdAddState.WrongVersion)], 3));
    }
}

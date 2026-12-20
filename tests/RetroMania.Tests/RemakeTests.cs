using System.IO.Compression;
using System.Text;
using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Remakes;

namespace RetroMania.Tests;

public class RemakeTests
{
    private static MemoryStream Zip(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                w.Write(text);
            }
        ms.Position = 0;
        return ms;
    }

    private const string Games = """
        - name: OpenTTD
          originals:
          - Transport Tycoon
          type: remake
          repo: https://github.com/OpenTTD/OpenTTD
          url: https://www.openttd.org
          status: playable
          content: swappable
          licenses:
          - GPL2
          platforms:
          - Windows
          - Linux
          images:
          - https://example.org/openttd.png

        - name: fheroes2
          originals:
          - Heroes of Might and Magic II
          type: remake
          repo: https://github.com/ihhub/fheroes2.git
          status: playable
          content: commercial
          licenses:
          - GPL2
          platforms:
          - Windows

        - name: Oblast
          originals:
          - Blasto
          type: clone
          repo: 'https://github.com/classilla/oblast'
          status: playable
          licenses:
          - Custom
          platforms:
          - C64

        - name: Half Done
          originals:
          - Elite
          type: remake
          repo: javascript:alert(1)
          status: semi-playable
          licenses:
          - MIT
          platforms:
          - Windows
        """;

    private const string OpenTtdRecipe = """
        { "version": "15.3", "homepage": "https://www.openttd.org/",
          "notes": ["This install does not come with graphics."],
          "architecture": { "64bit": { "url": "https://cdn.openttd.org/openttd-15.3-windows-win64.zip",
            "hash": "61c0a6a43d81008c7ff4330fb56351bbf66a980cdad041f1d0e08b51f2eeb34c", "extract_dir": "openttd-15.3-windows-win64" } },
          "bin": "openttd.exe", "shortcuts": [["openttd.exe", "OpenTTD"]] }
        """;

    // A recipe that runs a script to install: Retro Mania never follows those.
    private const string InstallerRecipe = """
        { "version": "1.0", "homepage": "https://github.com/ihhub/fheroes2",
          "url": "https://github.com/ihhub/fheroes2/releases/download/1.0/setup.exe", "hash": "34cda1c1c21bcd668d13460943a4bf8eb94df7396f7f20806f807800b4de71e2",
          "installer": { "script": "Start-Process setup.exe" }, "bin": "fheroes2.exe" }
        """;

    private static IReadOnlyList<RemakeEntry> Catalogue() => RemakeCatalog.Build(
        Zip(("osgameclones-master/games/o.yaml", Games), ("osgameclones-master/README.md", "x")),
        Zip(("scoop-games-master/bucket/openttd.json", OpenTtdRecipe), ("scoop-games-master/bucket/fheroes2.json", InstallerRecipe)));

    [Fact]
    public void Catalogue_lists_playable_Windows_remakes_with_their_recipes()
    {
        var entries = Catalogue();

        Assert.Equal(["openttd", "fheroes2"], entries.Select(e => e.Id));
        var ttd = entries[0];
        Assert.Equal(["Transport Tycoon"], ttd.Originals);
        Assert.Equal("https://cdn.openttd.org/openttd-15.3-windows-win64.zip", ttd.Recipe!.Url);
        Assert.Equal("openttd.exe", ttd.Recipe.Program);
        Assert.Equal("openttd-15.3-windows-win64", ttd.Recipe.ExtractDir);
        Assert.Equal("https://example.org/openttd.png", ttd.Image);
        Assert.False(ttd.NeedsOriginal);

        var heroes = entries[1];
        Assert.Null(heroes.Recipe);
        Assert.Equal("ihhub/fheroes2", heroes.GitHub);
        Assert.True(heroes.NeedsOriginal);
    }

    private const string DatedGames = """
        - name: Alpha Racer
          originals:
          - Road Race
          type: remake
          repo: https://github.com/a/alpha
          development: complete
          status: playable
          content: open
          multiplayer:
          - Online
          - Co-op
          licenses:
          - MIT
          platforms:
          - Windows
          added: 2015-03-01
          updated: 2024-06-10

        - name: Beta Blocks
          originals:
          - Block Fall
          type: clone
          development: sporadic
          status: playable
          content: commercial
          licenses:
          - GPL3
          platforms:
          - Windows
          added: 2023-04-22
          updated: 2023-09-03

        - name: Gamma Quest
          originals:
          - Old Quest
          type: official
          repo: https://github.com/g/gamma
          development: halted
          status: playable
          licenses:
          - MIT
          platforms:
          - Windows
          updated: 2019-01-05
        """;

    [Fact]
    public void Remakes_can_be_listed_newest_first_and_narrowed_by_what_the_catalogue_says()
    {
        var entries = RemakeCatalog.Build(Zip(("osgameclones-master/games/a.yaml", DatedGames)), Zip(("scoop-games-master/README.md", "x")));

        Assert.Equal((new DateTime(2015, 3, 1), new DateTime(2024, 6, 10)), (entries[0].Added, entries[0].Updated));
        Assert.Equal(["Online", "Co-op"], entries[0].Multiplayer);
        Assert.Null(entries[2].Added);

        static IEnumerable<string> Names(IEnumerable<RemakeEntry> list) => list.Select(e => e.Name);
        Assert.Equal(["Alpha Racer", "Beta Blocks", "Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name)));
        // Newest by the day it was listed; a game with no such day comes last.
        Assert.Equal(["Beta Blocks", "Alpha Racer", "Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Newest)));
        Assert.Equal(["Alpha Racer", "Beta Blocks", "Gamma Quest"], Names(RemakeCatalog.Arrange(entries, "", RemakeSort.Updated)));
        Assert.Equal(["Beta Blocks"], Names(RemakeCatalog.Arrange(entries, "block", RemakeSort.Newest)));

        Assert.Equal(["Beta Blocks"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Type: "clone"))));
        Assert.Equal(["Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Type: "official"))));
        Assert.Equal(["Beta Blocks"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(NeedsOriginal: true))));
        Assert.Equal(["Alpha Racer", "Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(NeedsOriginal: false))));
        Assert.Equal(["Alpha Racer"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Development: "complete"))));
        Assert.Equal(["Beta Blocks"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Development: "active"))));
        Assert.Equal(["Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Development: "halted"))));
        Assert.Equal(["Alpha Racer"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Multiplayer: true))));
        Assert.Equal(["Beta Blocks", "Gamma Quest"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Multiplayer: false))));
        // Beta Blocks has no source on GitHub and no recipe, so Retro Mania can't install it itself.
        Assert.Equal(["Gamma Quest", "Alpha Racer"], Names(RemakeCatalog.Arrange(entries, null, RemakeSort.Updated, new RemakeFilter(CanInstall: true)).Reverse()));
        Assert.Empty(RemakeCatalog.Arrange(entries, null, RemakeSort.Name, new RemakeFilter(Type: "clone", Multiplayer: true)));
    }

    [Fact]
    public void Search_finds_a_remake_by_the_original_game()
    {
        var entries = Catalogue();

        Assert.Equal(["OpenTTD"], RemakeCatalog.Search(entries, "transport tycoon").Select(e => e.Name));
        Assert.Equal(["fheroes2"], RemakeCatalog.Search(entries, "might magic").Select(e => e.Name));
        Assert.Empty(RemakeCatalog.Search(entries, "lemmings"));
        // With nothing typed, the ones ready to install come first.
        Assert.Equal("OpenTTD", RemakeCatalog.Search(entries, "")[0].Name);
    }

    [Theory]
    [InlineData("lix-0.10.36-linux64.zip|lix-0.10.36-win32.zip|lix-0.10.36-win64.zip", "lix-0.10.36-win64.zip")]
    [InlineData("Game-macOS.zip|Game-Windows.zip|Game-src.zip", "Game-Windows.zip")]
    [InlineData("game-win64-setup.exe|game-linux.tar.gz|game-source.zip", null)]
    [InlineData("game-windows-arm64.zip|game-windows-x64.7z", "game-windows-x64.7z")]
    [InlineData("game-1.0.zip", null)]
    public void Picks_the_Windows_archive_from_a_release(string names, string? expected)
    {
        var files = names.Split('|').Select(n => (n, "https://github.com/a/b/releases/download/1/" + n, (string?)null)).ToList();

        Assert.Equal(expected, RemakeLibrary.PickWindowsFile(files)?.Name);
    }

    [Fact]
    public void A_downloaded_zip_is_added_played_from_its_program_and_removed_again()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var library = new RemakeLibrary(db, new HttpClient(), Path.Combine(tmp.Path, "Remakes"), Path.Combine(tmp.Path, "downloads"));
        var zip = Path.Combine(tmp.Path, "Super Blaster v1.2.zip");
        using (var packed = Zip(("SuperBlaster/readme.txt", "hello"), ("SuperBlaster/tools/setup.exe", "x"), ("SuperBlaster/superblaster.exe", "MZ")))
            File.WriteAllBytes(zip, packed.ToArray());

        var remake = library.AddLocal(zip);

        Assert.Equal("superblaster.exe", remake.Program);
        Assert.True(File.Exists(Path.Combine(tmp.Path, "Remakes", remake.Id, "superblaster.exe")));
        var game = Assert.Single(db.GetGamesBySerial(RemakeLibrary.PlatformId).Values);
        Assert.Equal("Super Blaster v1.2", game.Title);
        Assert.Equal(remake.Id, Assert.Single(library.Installed()).Id);
        var launch = library.Launch(remake.Id, null);
        Assert.True(launch.Installed);
        Assert.EndsWith("superblaster.exe", launch.Target);

        library.Uninstall(remake.Id);

        Assert.False(Directory.Exists(Path.Combine(tmp.Path, "Remakes", remake.Id)));
        Assert.Empty(db.GetGamesBySerial(RemakeLibrary.PlatformId));
        Assert.Empty(library.List());
    }

    [Theory]
    [InlineData("game.exe", true)]
    [InlineData(@"bin\game.exe", true)]
    [InlineData(@"..\other\evil.exe", false)]
    [InlineData(@"C:\Windows\System32\cmd.exe", false)]
    public void A_program_name_must_stay_inside_the_game_folder(string name, bool allowed)
    {
        using var tmp = new TempDir();

        Assert.Equal(allowed, RemakeLibrary.Inside(tmp.Path, name) is not null);
    }

    [Fact]
    public void A_zip_with_no_program_is_refused_and_leaves_nothing_behind()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var library = new RemakeLibrary(db, new HttpClient(), Path.Combine(tmp.Path, "Remakes"), Path.Combine(tmp.Path, "downloads"));
        var zip = Path.Combine(tmp.Path, "Source Only.zip");
        using (var packed = Zip(("src/main.c", "int main;")))
            File.WriteAllBytes(zip, packed.ToArray());

        Assert.Throws<RemakeException>(() => library.AddLocal(zip));

        Assert.Empty(library.List());
        Assert.Empty(Directory.GetDirectories(Path.Combine(tmp.Path, "Remakes")));
    }

    [Fact]
    public void A_program_the_user_points_at_is_kept_when_it_is_removed_from_the_library()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var library = new RemakeLibrary(db, new HttpClient(), Path.Combine(tmp.Path, "Remakes"), Path.Combine(tmp.Path, "downloads"));
        var folder = Directory.CreateDirectory(Path.Combine(tmp.Path, "Elsewhere", "Jet Set Remake")).FullName;
        var exe = Path.Combine(folder, "jetset.exe");
        File.WriteAllText(exe, "MZ");

        var remake = library.AddLocal(exe);
        library.Uninstall(remake.Id);

        Assert.True(File.Exists(exe));
        Assert.Empty(library.List());
    }
}

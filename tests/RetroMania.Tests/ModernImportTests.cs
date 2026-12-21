using System.IO.Compression;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class ModernImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rm-modern-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly LibraryDatabase _db;

    public ModernImportTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "downloads"));
        _db = new LibraryDatabase(Path.Combine(_dir, "library.db"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private ModernImport Import() => new(_db, Path.Combine(_dir, "roms"), Path.Combine(_dir, "temp"), null);

    private string Download(string name, int seed, int size = 4096)
    {
        var path = Path.Combine(_dir, "downloads", name);
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task ADownloadedGameIsFiledUnderItsMachineAndMarkedModern()
    {
        var file = Download("Sam's Journey.d64", 1);

        var result = await Import().AddAsync([file]);

        var added = Assert.Single(result.Added);
        Assert.Equal("Commodore 64", added.Platform);
        Assert.True(File.Exists(file));
        var game = Assert.Single(_db.QueryGames(new GameQuery(PlatformId: "c64", Modern: true)));
        Assert.True(game.IsModern);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_dir, "temp")));
    }

    [Fact]
    public async Task TheModernFilterLeavesOutOrdinaryGames()
    {
        var old = Download("Old Game.d64", 2);
        var scanner = new RomScanner(_db, new ScanOptions());
        var found = await scanner.ScanAsync([Path.GetDirectoryName(old)!]);
        await new LibraryImporter(_db, Path.Combine(_dir, "roms")).ImportAsync(found, ImportMode.LeaveInPlace);
        Assert.Single(_db.QueryGames(new GameQuery(PlatformId: "c64")));
        Assert.Empty(_db.QueryGames(new GameQuery(PlatformId: "c64", Modern: true)));

        // Importing the same file as a modern game adds nothing, and marks the one already there.
        var again = await Import().AddAsync([old]);

        Assert.Empty(again.Added);
        Assert.Single(again.AlreadyThere);
        Assert.Single(_db.QueryGames(new GameQuery(PlatformId: "c64", Modern: true)));
    }

    [Fact]
    public async Task AFileWithNoMachineIsLeftOutUnlessOneIsNamed()
    {
        var file = Download("Mystery.bin", 3, 5000);

        var result = await Import().AddAsync([file]);
        Assert.Empty(result.Added);
        Assert.Equal(["Mystery.bin"], result.Unknown);

        var named = await Import().AddAsync([file], PlatformCatalog.Get("megadrive"));
        Assert.Equal("Mega Drive", Assert.Single(named.Added).Platform);
    }

    [Fact]
    public async Task AZipHoldingTheGameAndItsNotesIsOpened()
    {
        var rom = Download("Micro Mages.nes", 4);
        var zip = Path.Combine(_dir, "downloads", "micro-mages.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(rom, "Micro Mages.nes");
            archive.CreateEntry("readme.txt");
        }
        File.Delete(rom);

        var result = await Import().AddAsync([zip]);

        Assert.Single(result.Added);
        Assert.Single(_db.QueryGames(new GameQuery(Modern: true)));
    }

    [Fact]
    public void WindowsGamesSitUnderMicrosoft()
    {
        var windows = PlatformCatalog.Get("remakes");
        Assert.Equal("Windows", windows.Name);
        Assert.Equal("Microsoft", windows.Maker);
    }
}

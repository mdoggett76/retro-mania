using System.IO.Compression;
using RetroMania.Core.Collections;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using SkiaSharp;

namespace RetroMania.Tests;

public class ExoDosTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(32, 32);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
        return memory.ToArray();
    }

    private static byte[] Text(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    private const string List = """
        <?xml version="1.0" standalone="yes"?>
        <LaunchBox>
          <Game>
            <ApplicationPath>eXo\eXoDOS\!dos\doom\Doom (1993).bat</ApplicationPath>
            <Developer>id Software</Developer>
            <Publisher>id Software</Publisher>
            <ReleaseDate>1993-12-10T00:00:00-06:00</ReleaseDate>
            <Genre>Shooter</Genre>
            <Notes>Demons on Mars.</Notes>
            <MaxPlayers>4</MaxPlayers>
            <Title>Doom</Title>
          </Game>
          <Game>
            <ApplicationPath>eXo\eXoDOS\!dos\Ket\Mountains of Ket (1984).bat</ApplicationPath>
            <ReleaseDate>1984-01-01T00:00:00-06:00</ReleaseDate>
            <Title>Mountains of Ket</Title>
          </Game>
          <Game>
            <ApplicationPath>eXo\util\version.bat</ApplicationPath>
            <Title>Current eXoDOS Version</Title>
          </Game>
        </LaunchBox>
        """;

    /// <summary>A small download laid out as the eXoDOS torrent arrives.</summary>
    private static string MakeDownload(TempDir tmp)
    {
        var png = Png();
        tmp.Write(@"dl\eXo\util\util.zip", Zip(
            ("launch.bat", Text("rem launcher")),
            ("EXTDOS.zip", Zip(("emulators/dosbox/x/dosbox.exe", [1, 2]))),
            ("OPTDOS.zip", Zip(("GBC/readme.txt", Text("extra")))),
            ("deprotect.zip", [1])));
        tmp.Write(@"dl\eXo\eXoDOS\Doom (1993).zip", Zip(("doom/DOOM.EXE", [9, 9]), ("doom/dosbox.conf", Text("[cpu]"))));
        tmp.Write(@"dl\eXo\eXoDOS\Mountains of Ket (1984).zip", Zip(("Ket/KET.EXE", [7])));
        tmp.Write(@"dl\Content\!DOSmetadata.zip", Zip(
            ("eXo/eXoDOS/!dos/doom/Doom (1993).bat", Text("@echo off")),
            ("eXo/eXoDOS/!dos/doom/dosbox.conf", Text("[sdl]")),
            ("eXo/eXoDOS/!dos/Ket/Mountains of Ket (1984).bat", Text("@echo off"))));
        tmp.Write(@"dl\Content\XODOSMetadata.zip", Zip(
            ("xml/all/MS-DOS.xml", Text(List)),
            ("Images/MS-DOS/Box - Front/Doom-01.png", png),
            ("Images/MS-DOS/Screenshot - Gameplay/United States/Doom-01.png", png),
            ("Images/MS-DOS/Box - 3D/Doom-01.png", png),
            ("Images/MS-DOS/Box - Front/Doom II-01.png", png)));
        tmp.Write(@"dl\Content\GameData\eXoDOS\Doom (1993).zip", Zip(
            ("Videos/MS-DOS/Doom (1993).mp4", [0, 0, 0, 24]),
            ("Manuals/MS-DOS/Doom (1993).pdf", [1])));
        tmp.Write(@"dl\Content\LaunchBox.zip", [1]);
        return Path.Combine(tmp.Path, "dl");
    }

    [Fact]
    public async Task The_download_is_set_up_in_the_library_and_its_games_added()
    {
        using var tmp = new TempDir();
        var download = MakeDownload(tmp);
        var source = ExoDos.Find(download)!;
        Assert.Equal(download, source.Folder);
        Assert.Null(ExoDos.Find(tmp.Path + @"\nowhere"));

        var library = Path.Combine(tmp.Path, @"Library\Collections\eXoDOS");
        var progress = new Progress<CollectionProgress>();
        await ExoDos.InstallAsync(source, library, ExoDosGames.Copy, progress, default);

        Assert.True(File.Exists(Path.Combine(library, @"eXo\util\launch.bat")));
        Assert.True(File.Exists(Path.Combine(library, @"eXo\util\FULL.SEL")));
        Assert.True(File.Exists(Path.Combine(library, @"eXo\util\GBC\readme.txt")));
        Assert.True(File.Exists(Path.Combine(library, @"eXo\emulators\dosbox\x\dosbox.exe")));
        Assert.False(File.Exists(Path.Combine(library, @"eXo\util\EXTDOS.zip")));
        Assert.True(File.Exists(Path.Combine(library, @"eXo\eXoDOS\!dos\doom\Doom (1993).bat")));
        Assert.True(File.Exists(Path.Combine(library, @"eXo\eXoDOS\Doom (1993).zip")));
        Assert.True(File.Exists(Path.Combine(download, @"eXo\eXoDOS\Doom (1993).zip"))); // copied, not moved
        Assert.True(File.Exists(Path.Combine(library, @"Videos\MS-DOS\Doom (1993).mp4")));
        Assert.False(Directory.Exists(Path.Combine(library, "Manuals")));
        Assert.False(Directory.Exists(Path.Combine(library, @"Artwork\MS-DOS\Box - 3D")));

        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var images = new ImageStore(new AppPaths(Path.Combine(tmp.Path, "Library")));
        var result = ExoDos.Import(db, images, library, MediaType.All, progress, default);
        Assert.Equal((2, 1), (result.Added, result.WithArtwork));
        Assert.Empty(result.Problems);

        var games = db.QueryGames(new GameQuery()).ToDictionary(g => g.Title);
        var doom = db.GetGame(games["Doom"].Id)!;
        Assert.Equal(("dos", 1993, "id Software", 4), (doom.PlatformId, doom.Year, doom.Publisher, doom.Players));
        Assert.Equal(nameof(RetroMania.Core.Platforms.EmulatorKind.ExoDos), doom.Emulator);
        Assert.Equal(@"eXo\eXoDOS\!dos\doom\Doom (1993).bat", Assert.Single(db.GetFiles(doom.Id)).RelativePath);
        var media = db.GetMedia(doom.Id);
        Assert.Equal(["boxfront", "snap", "video"], media.Select(m => m.Type).Order());
        Assert.Equal(@"Collections\eXoDOS\Videos\MS-DOS\Doom (1993).mp4", media.Single(m => m.Type == "video").File);
        Assert.Contains(db.GetGameCategories(doom.Id), c => c.Name == "eXoDOS");

        var again = ExoDos.Import(db, images, library, MediaType.All, progress, default);
        Assert.Equal((0, 2), (again.Added, again.AlreadyInLibrary));

        // Played for the first time: unzipped beside the zip, then started from its launch file with the console shown.
        var launcher = new GameLauncher(db, new RootResolver(db), () => null);
        Assert.Equal("eXoDOS · DOSBox", launcher.Describe(doom));
        var script = Path.Combine(library, @"eXo\eXoDOS\!dos\doom\Doom (1993).bat");
        await ExoDos.EnsureInstalledAsync(script, default);
        Assert.True(File.Exists(Path.Combine(library, @"eXo\eXoDOS\doom\DOOM.EXE")));
        var plan = launcher.Plan(doom);
        Assert.Equal(["/c", @".\Doom (1993).bat"], plan.StartInfo.ArgumentList);
        Assert.Equal(Path.GetDirectoryName(script), plan.StartInfo.WorkingDirectory);
        Assert.False(plan.StartInfo.CreateNoWindow);
        Assert.Equal(Path.Combine(library, "eXo"), plan.HelpersFolder);
    }

    [Fact]
    public async Task Moving_empties_the_download_and_leaving_sets_it_up_in_place()
    {
        using var tmp = new TempDir();
        var download = MakeDownload(tmp);
        var library = Path.Combine(tmp.Path, @"Library\Collections\eXoDOS");
        await ExoDos.InstallAsync(ExoDos.Find(download)!, library, ExoDosGames.Move, new Progress<CollectionProgress>(), default);
        Assert.True(File.Exists(Path.Combine(library, @"eXo\eXoDOS\Mountains of Ket (1984).zip")));
        Assert.Empty(Directory.GetFiles(Path.Combine(download, @"eXo\eXoDOS"), "*.zip"));

        using var tmp2 = new TempDir();
        var download2 = MakeDownload(tmp2);
        await ExoDos.InstallAsync(ExoDos.Find(download2)!, Path.Combine(tmp2.Path, "unused"), ExoDosGames.Leave, new Progress<CollectionProgress>(), default);
        Assert.False(Directory.Exists(Path.Combine(tmp2.Path, "unused")));
        Assert.True(File.Exists(Path.Combine(download2, @"eXo\eXoDOS\!dos\Ket\Mountains of Ket (1984).bat")));
        Assert.True(File.Exists(Path.Combine(download2, "MS-DOS.xml")));
    }
}

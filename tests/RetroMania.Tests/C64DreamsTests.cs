using RetroMania.Core.Collections;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Library;
using RetroMania.Core.Metadata;
using SkiaSharp;

namespace RetroMania.Tests;

public class C64DreamsTests
{
    private const string Vbs = "Set WshShell = CreateObject(\"WScript.Shell\" )\r\nWshShell.Run chr(34) & \"{0}\" & Chr(34), 0\r\n";

    private static string Game(string title, string folder, string vbs) => $"""
          <Game>
            <ApplicationPath>C64 Dreams\Games\{folder}\{vbs}</ApplicationPath>
            <Developer>Steve Evans</Developer>
            <Publisher>Alligata Software Ltd.</Publisher>
            <ReleaseDate>1984-01-01T00:00:00-05:00</ReleaseDate>
            <Genre>Shooter; Action</Genre>
            <Notes>A Defender clone.</Notes>
            <MaxPlayers>2</MaxPlayers>
            <Title>{System.Security.SecurityElement.Escape(title)}</Title>
          </Game>
        """;

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(32, 32);
        bitmap.Erase(SKColors.Purple);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static string MakeCollection(TempDir tmp)
    {
        var c = Path.Combine(tmp.Path, "Collections", "C64 Dreams");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(c).FullName, "Games.xml"), $"""
            <?xml version="1.0" standalone="yes"?>
            <LaunchBox>
            {Game("Guardian (Alligata Software)", "Guardian", "Guardian.vbs")}
            {Game("Mountains of Ket", @"Ket Trilogy, The", "Mountains of Ket.vbs")}
            {Game("Turrican II: The Final Fight", "Turrican II", "Turrican II.vbs")}
            {Game("Missing Game", "Missing", "Missing.vbs")}
              <AdditionalApplication><ApplicationPath>C64 Dreams\Games\Guardian\Zzap Review\Guardian Review (Local).vbs</ApplicationPath></AdditionalApplication>
            </LaunchBox>
            """);
        tmp.Write(@"Collections\C64 Dreams\Games\Guardian\Game.bat", "Retroarch.exe");
        tmp.Write(@"Collections\C64 Dreams\Games\Guardian\Guardian.vbs", string.Format(Vbs, "Game.bat"));
        tmp.Write(@"Collections\C64 Dreams\Games\Ket Trilogy, The\Mountains of Ket.bat", "Retroarch.exe");
        tmp.Write(@"Collections\C64 Dreams\Games\Ket Trilogy, The\Mountains of Ket.vbs", string.Format(Vbs, "Mountains of Ket.bat"));
        tmp.Write(@"Collections\C64 Dreams\Games\Turrican II\Game.bat", "Retroarch.exe");
        var png = Png();
        tmp.Write(@"Collections\C64 Dreams\Artwork\C64 Dreams\Box - Front\Guardian (Alligata Software)-01.png", png);
        tmp.Write(@"Collections\C64 Dreams\Artwork\C64 Dreams\Screenshot - Gameplay\Guardian (Alligata Software)-01.png", png);
        tmp.Write(@"Collections\C64 Dreams\Artwork\C64 Dreams\Box - Front\Guardian-01.png", png); // another game: not used for Guardian's logo
        tmp.Write(@"Collections\C64 Dreams\Artwork\C64 Dreams\Clear Logo\Guardian-01.png", png);
        tmp.Write(@"Collections\C64 Dreams\Artwork\C64 Dreams\Box - Front\World\Turrican II_ The Final Fight-01.png", png);
        return c;
    }

    [Fact]
    public void The_download_is_recognised_as_archives_or_unpacked()
    {
        using var tmp = new TempDir();
        tmp.Write(@"dl\C64 Dreams v0.60.7z", [1, 2, 3]);
        tmp.Write(@"dl\C64 Dreams - Magazine Module v0.60.7z", [1]);
        tmp.Write(@"dl\C64 Dreams v0.60 Hotfix 6-5-2023.7z", [1]);
        var source = C64Dreams.Find(Path.Combine(tmp.Path, "dl"))!;
        Assert.Equal("C64 Dreams v0.60.7z", Path.GetFileName(source.Archive));
        Assert.Equal("C64 Dreams v0.60 Hotfix 6-5-2023.7z", Path.GetFileName(Assert.Single(source.Hotfixes)));

        tmp.Write(@"unpacked\C64 Dreams\Data\Platforms\Games.xml", "<LaunchBox />");
        Directory.CreateDirectory(Path.Combine(tmp.Path, @"unpacked\C64 Dreams\C64 Dreams\Games"));
        Assert.Equal(Path.Combine(tmp.Path, @"unpacked\C64 Dreams"), C64Dreams.Find(Path.Combine(tmp.Path, "unpacked"))!.UnpackedBase);
        Assert.Null(C64Dreams.Find(tmp.Path));
    }

    [Fact]
    public void Games_are_added_with_their_info_artwork_and_script_once()
    {
        using var tmp = new TempDir();
        var collection = MakeCollection(tmp);
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var images = new ImageStore(new AppPaths(tmp.Path));
        var progress = new Progress<CollectionProgress>();

        var result = C64Dreams.Import(db, images, collection, MediaType.All, progress, default);
        Assert.Equal(3, result.Added);
        Assert.Equal(2, result.WithArtwork);
        Assert.Contains("Missing Game", Assert.Single(result.Problems));

        var games = db.QueryGames(new GameQuery()).ToDictionary(g => g.Title);
        var guardian = db.GetGame(games["Guardian (Alligata Software)"].Id)!;
        Assert.Equal(("c64", 1984, "Alligata Software Ltd.", "Steve Evans", 2), (guardian.PlatformId, guardian.Year, guardian.Publisher, guardian.Developer, guardian.Players));
        Assert.Equal(nameof(RetroMania.Core.Platforms.EmulatorKind.C64Dreams), guardian.Emulator);
        Assert.Equal(MetadataState.Done, guardian.MetaState);
        Assert.Equal(@"Games\Guardian\Game.bat", Assert.Single(db.GetFiles(guardian.Id)).RelativePath);
        Assert.Equal(["boxfront", "snap"], db.GetMedia(guardian.Id).Select(m => m.Type).Order());
        Assert.Contains(db.GetGameCategories(guardian.Id), c => c.Name == "C64 Dreams");
        Assert.Equal(@"Games\Ket Trilogy, The\Mountains of Ket.bat", Assert.Single(db.GetFiles(games["Mountains of Ket"].Id)).RelativePath);
        Assert.Equal("boxfront", Assert.Single(db.GetMedia(games["Turrican II: The Final Fight"].Id)).Type);

        var again = C64Dreams.Import(db, images, collection, MediaType.All, progress, default);
        Assert.Equal((0, 3), (again.Added, again.AlreadyInLibrary));
    }

    [Fact]
    public void A_collection_game_starts_its_own_script_from_its_folder()
    {
        using var tmp = new TempDir();
        var collection = MakeCollection(tmp);
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        C64Dreams.Import(db, new ImageStore(new AppPaths(tmp.Path)), collection, MediaType.All, new Progress<CollectionProgress>(), default);
        var game = db.QueryGames(new GameQuery()).Single(g => g.Title == "Mountains of Ket");

        var launcher = new GameLauncher(db, new RootResolver(db), () => null);
        Assert.Equal("C64 Dreams · RetroArch VICE", launcher.Describe(game));
        var plan = launcher.Plan(game);
        Assert.Equal("cmd.exe", plan.StartInfo.FileName);
        Assert.Equal(["/c", @".\Mountains of Ket.bat"], plan.StartInfo.ArgumentList);
        Assert.Equal(Path.Combine(collection, "Games", "Ket Trilogy, The"), plan.StartInfo.WorkingDirectory);
        Assert.Equal(collection, plan.HelpersFolder);
    }
}

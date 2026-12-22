using System.Net;
using RetroMania.Core.Companion;
using RetroMania.Core.Data;

namespace RetroMania.Tests;

public class ManualLibraryTests
{
    private const string Listing = """
        <table><tr><th>file<th><th>as jpg<th>timestamp<th>size</tr>
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/1942%20%28ja%29.pdf">1942 (ja).pdf</a><td><td>2023-06-24 17:24<td id="size">383604
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/1942%20%28en%29.pdf">1942 (en).pdf</a><td><td>2022-02-01 21:03<td id="size">816843
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/Addams%20Family%2C%20The%20%28en%29.pdf">Addams Family, The (en).pdf</a><td><td>2022-02-01 21:03<td id="size">9
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/Action%2052%20%28en-gb%2Cde%2Cfr%29.pdf">Action 52 (en-gb,de,fr).pdf</a><td><td>2022-02-01 21:03<td id="size">12
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/Tom%20&amp;%20Jerry%20%28en%29.pdf">Tom &amp; Jerry (en).pdf</a><td><td>2022-02-01 21:03<td id="size">12
        <tr><td><a href="//archive.org/download/retrokit-manuals/nes/nes-compressed.zip/notes.txt">notes.txt</a><td><td>2022-02-01 21:03<td id="size">12
        </table>
        """;

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request));
        }
    }

    private static GameRecord Game(string title, string platform = "nes") => new() { PlatformId = platform, Title = title, SortTitle = title };

    [Fact]
    public void The_listing_is_read_and_the_english_manual_is_chosen()
    {
        var entries = ManualLibrary.Parse(Listing);

        Assert.Equal(5, entries.Count);
        Assert.Equal("1942 (en).pdf", ManualLibrary.Pick(entries, Game("1942"))!.File);
        Assert.Equal("Addams Family, The (en).pdf", ManualLibrary.Pick(entries, Game("The Addams Family"))!.File);
        Assert.Equal(["en-gb", "de", "fr"], ManualLibrary.Pick(entries, Game("Action 52 (USA) (Rev A)"))!.Languages);
        Assert.Equal("Tom & Jerry", ManualLibrary.Pick(entries, Game("Tom & Jerry"))!.Title);
        Assert.Null(ManualLibrary.Pick(entries, Game("Contra")));
        Assert.True(ManualLibrary.Covers("megadrive"));
        Assert.False(ManualLibrary.Covers("ps2"));
    }

    [Fact]
    public async Task One_manual_is_downloaded_into_the_library_and_the_listing_is_asked_for_once()
    {
        using var tmp = new TempDir();
        var handler = new Handler(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = r.RequestUri!.AbsoluteUri.EndsWith(".zip/", StringComparison.Ordinal)
                ? new StringContent(Listing)
                : new ByteArrayContent("%PDF-1.4 pages"u8.ToArray()),
        });
        var library = new ManualLibrary(new HttpClient(handler), Path.Combine(tmp.Path, "cache"), Path.Combine(tmp.Path, "Manuals"));

        var entry = await library.FindAsync(Game("1942"));
        var path = await library.DownloadAsync("nes", entry!);
        await library.FindAsync(Game("Action 52"));
        await library.DownloadAsync("nes", entry!);

        Assert.Equal(Path.Combine(tmp.Path, "Manuals", "nes", "1942 (en).pdf"), path);
        Assert.StartsWith("%PDF-", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(
            ["https://archive.org/download/retrokit-manuals/nes/nes-compressed.zip/",
             "https://archive.org/download/retrokit-manuals/nes/nes-compressed.zip/1942%20%28en%29.pdf"], handler.Asked);
        Assert.Null(await library.FindAsync(Game("Halo", "ps2")));
    }

    [Fact]
    public async Task A_file_that_is_not_a_pdf_is_not_kept()
    {
        using var tmp = new TempDir();
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Sorry</html>") });
        var library = new ManualLibrary(new HttpClient(handler), Path.Combine(tmp.Path, "cache"), Path.Combine(tmp.Path, "Manuals"));

        await Assert.ThrowsAsync<ManualException>(() => library.DownloadAsync("nes", new ManualEntry("1942 (en).pdf", "1942", ["en"], 10)));

        Assert.Empty(Directory.GetFiles(Path.Combine(tmp.Path, "Manuals", "nes")));
    }
}

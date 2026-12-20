using System.Globalization;
using System.Text.Json;

namespace RetroMania.Core.Stores;

/// <summary>A game in PC Game Pass, as Microsoft's catalogue describes it.</summary>
/// <param name="ProductId">The Microsoft Store's id for the game, such as 9P8LR42PTRGJ.</param>
/// <param name="PackageFamilyName">Windows' name for the installed game, which is how an installed copy is recognised.</param>
public sealed record GamePassGame(string ProductId, string Title, string? PackageFamilyName, string? Developer, string? Publisher,
    string? Genre, string? Description, int? Year, string? Poster, string? Hero);

/// <summary>The catalogue with the time it was downloaded.</summary>
public sealed record GamePassFile(DateTime Downloaded, string Market, IReadOnlyList<GamePassGame> Games);

/// <summary>
/// The list of games in PC Game Pass, from the two public addresses Microsoft's own Game Pass pages use:
/// one names the games in the list, the other describes them. Nobody signs in and nothing about the user is
/// sent beyond the country, which decides the list. Kept on disk and renewed daily, as games come and go.
/// </summary>
public sealed class GamePassCatalog(HttpClient http, string folder)
{
    /// <summary>Microsoft's id for the list "All PC Games" in Game Pass.</summary>
    public const string PcList = "fdd9e2a7-0fee-49f6-ad69-4354098401ff";

    /// <summary>The setting that switches the Game Pass games on: "1" when the user is a subscriber and wants them listed.</summary>
    public const string Setting = "stores.xbox.gamepass";

    /// <summary>What a Game Pass game not yet on this PC has as its id, before the Store's id for it.</summary>
    public const string Prefix = "gp:";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private GamePassFile? _loaded;

    private string CacheFile => Path.Combine(folder, "catalogue.json");

    /// <summary>The catalogue: from memory, from disk when it is under a day old, else downloaded afresh. Null when it can't be had.</summary>
    public async Task<IReadOnlyList<GamePassGame>?> GetAsync(CancellationToken ct, bool refresh = false)
    {
        var market = Market();
        if (!refresh && _loaded is { } loaded && loaded.Market == market && DateTime.UtcNow - loaded.Downloaded < TimeSpan.FromDays(1))
            return loaded.Games;
        GamePassFile? cached = null;
        try
        {
            if (File.Exists(CacheFile))
                cached = JsonSerializer.Deserialize<GamePassFile>(await File.ReadAllTextAsync(CacheFile, ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
        }
        if (cached is not null && cached.Market != market)
            cached = null;
        if (!refresh && cached is not null && DateTime.UtcNow - cached.Downloaded < TimeSpan.FromDays(1))
            return (_loaded = cached).Games;
        try
        {
            var ids = ParseList(await TextAsync($"https://catalog.gamepass.com/sigls/v2?id={PcList}&language=en-us&market={market}", ct).ConfigureAwait(false));
            var games = new List<GamePassGame>();
            // The catalogue describes twenty games at a time.
            foreach (var chunk in ids.Chunk(20))
            {
                var url = "https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=" + string.Join(',', chunk)
                    + $"&market={market}&languages=en-us&MS-CV=DGU1mcuYo0WMMp+F.1";
                games.AddRange(ParseProducts(await TextAsync(url, ct).ConfigureAwait(false)));
            }
            if (games.Count == 0)
                return cached?.Games;
            var fresh = new GamePassFile(DateTime.UtcNow, market, games);
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(fresh, Json), ct).ConfigureAwait(false);
            return (_loaded = fresh).Games;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // Offline, or the answer wasn't what was expected: carry on with the copy on disk.
            return cached?.Games;
        }
    }

    /// <summary>The game with this Store id, when the catalogue is loaded.</summary>
    public GamePassGame? Find(string productId)
    {
        // Asked before the stores were read this session: the copy on disk will do.
        if (_loaded is null)
        {
            try
            {
                if (File.Exists(CacheFile))
                    _loaded = JsonSerializer.Deserialize<GamePassFile>(File.ReadAllText(CacheFile));
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
            }
        }
        return _loaded?.Games.FirstOrDefault(g => string.Equals(g.ProductId, productId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string> TextAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The country Windows is set to, which decides what is in Game Pass there.</summary>
    private static string Market()
    {
        try
        {
            var region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            return region.Length == 2 && region.All(char.IsAsciiLetter) ? region.ToUpperInvariant() : "US";
        }
        catch (ArgumentException)
        {
            return "US";
        }
    }

    /// <summary>The Store ids in a Game Pass list: every entry after the first, which describes the list itself.</summary>
    internal static IReadOnlyList<string> ParseList(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var ids = new List<string>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return ids;
        foreach (var item in doc.RootElement.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } text
                && text.All(char.IsAsciiLetterOrDigit))
                ids.Add(text.ToUpperInvariant());
        return ids.Distinct(StringComparer.Ordinal).ToList();
    }

    internal static IReadOnlyList<GamePassGame> ParseProducts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var games = new List<GamePassGame>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Products", out var products)
            || products.ValueKind != JsonValueKind.Array)
            return games;
        static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
        static JsonElement First(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0] : default;
        foreach (var p in products.EnumerateArray())
        {
            var words = First(p, "LocalizedProperties");
            if (Text(p, "ProductId") is not { } id || Text(words, "ProductTitle") is not { } title)
                continue;
            var properties = p.TryGetProperty("Properties", out var pr) ? pr : default;
            string? Image(params string[] purposes)
            {
                if (!words.TryGetProperty("Images", out var images) || images.ValueKind != JsonValueKind.Array)
                    return null;
                foreach (var purpose in purposes)
                    foreach (var image in images.EnumerateArray())
                        if (Text(image, "ImagePurpose") == purpose && Text(image, "Uri") is { } uri)
                            return uri.StartsWith("//", StringComparison.Ordinal) ? "https:" + uri : uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? uri : null;
                return null;
            }
            int? year = Text(First(p, "MarketProperties"), "OriginalReleaseDate") is { } released
                && DateTime.TryParse(released, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when) && when.Year is > 1970 and < 2200
                ? when.Year : null;
            games.Add(new GamePassGame(id.ToUpperInvariant(), title, Text(properties, "PackageFamilyName"), Text(words, "DeveloperName"),
                Text(words, "PublisherName"), Text(properties, "Category"), Text(words, "ShortDescription") ?? Text(words, "ProductDescription"),
                year, Image("Poster", "BoxArt"), Image("SuperHeroArt", "TitledHeroArt", "Screenshot")));
        }
        return games;
    }
}

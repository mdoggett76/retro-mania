using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RetroMania.Core.Data;

namespace RetroMania.Core.Metadata;

public sealed class IgdbUnavailableException(string message) : Exception(message);

/// <summary>
/// IGDB API v4, through the user's own Twitch developer app (client ID and secret). Gives
/// descriptions, genres, series, ratings and companies. Limited to four requests a second.
/// </summary>
public sealed class IgdbClient(HttpClient http)
{
    public const string SourceName = "IGDB";

    private readonly RateGate _gate = new(4, TimeSpan.FromMilliseconds(260));
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _token;
    private string? _tokenFor;
    private DateTime _tokenExpires;

    public async Task<FoundInfo?> LookUpAsync(LookupRequest request, MetadataSettings settings, CancellationToken ct)
    {
        if (SourcePlatformIds.Igdb(request.Platform.Id) is not { } platformId)
            return null;
        var title = request.Game.Title.Replace("\"", "", StringComparison.Ordinal);
        var body = $$"""
            search "{{title}}";
            fields name,summary,first_release_date,total_rating,aggregated_rating,genres.name,franchises.name,collections.name,
                   game_modes.name,multiplayer_modes.offlinemax,involved_companies.company.name,involved_companies.publisher,
                   involved_companies.developer,cover.image_id,screenshots.image_id,artworks.image_id;
            where platforms = ({{platformId.ToString(CultureInfo.InvariantCulture)}});
            limit 10;
            """;

        using var doc = await PostAsync("games", body, settings, ct).ConfigureAwait(false);
        if (doc is null)
            return null;

        var wanted = TitleMatch.Key(request.Game.Title);
        var games = doc.RootElement.EnumerateArray().ToList();
        if (games.Count == 0)
            return null;
        var match = games.FirstOrDefault(g => g.TryGetProperty("name", out var n) && TitleMatch.Key(n.GetString() ?? "") == wanted);
        if (match.ValueKind != JsonValueKind.Object)
        {
            // Accept a near match only when IGDB's top hit starts with our title ("Sonic" vs "Sonic the Hedgehog" is not enough).
            var top = games[0];
            var topKey = TitleMatch.Key(top.TryGetProperty("name", out var tn) ? tn.GetString() ?? "" : "");
            if (wanted.Length < 6 || !(topKey.StartsWith(wanted, StringComparison.Ordinal) || wanted.StartsWith(topKey, StringComparison.Ordinal)) ||
                Math.Abs(topKey.Length - wanted.Length) > 6)
                return null;
            match = top;
        }
        return Parse(match);
    }

    /// <summary>Checks the client ID and secret by asking Twitch for a token.</summary>
    public async Task<string?> TestAsync(MetadataSettings settings, CancellationToken ct)
    {
        try
        {
            _token = null;
            await GetTokenAsync(settings, ct).ConfigureAwait(false);
            return null;
        }
        catch (IgdbUnavailableException ex)
        {
            return ex.Message;
        }
        catch (HttpRequestException ex)
        {
            return "Couldn't reach Twitch: " + ex.Message;
        }
    }


    private static string ImageUrl(string size, string imageId) => $"https://images.igdb.com/igdb/image/upload/{size}/{imageId}.jpg";

    private static string? FirstImage(JsonElement g, string name) =>
        g.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(i => i.TryGetProperty("image_id", out var id) ? id.GetString() : null).FirstOrDefault(i => i is not null)
            : null;

    private static FoundInfo Parse(JsonElement g)
    {
        var info = new FoundInfo();
        if (g.TryGetProperty("id", out var id))
            info.SourceId = id.GetInt64();
        if (g.TryGetProperty("summary", out var summary))
            info.Description = summary.GetString()?.Trim();
        if (g.TryGetProperty("first_release_date", out var date))
            info.Year = DateTimeOffset.FromUnixTimeSeconds(date.GetInt64()).Year;
        var rating = g.TryGetProperty("aggregated_rating", out var r1) ? r1.GetDouble()
                   : g.TryGetProperty("total_rating", out var r2) ? r2.GetDouble() : (double?)null;
        if (rating is { } value)
            info.Rating = (int)Math.Round(Math.Clamp(value, 0, 100));
        foreach (var name in Names(g, "genres"))
            info.Genres.Add(CleanGenre(name));
        info.Series = Names(g, "collections").FirstOrDefault() ?? Names(g, "franchises").FirstOrDefault();

        var modes = Names(g, "game_modes").ToList();
        var offline = g.TryGetProperty("multiplayer_modes", out var mm) && mm.ValueKind == JsonValueKind.Array
            ? mm.EnumerateArray().Select(m => m.TryGetProperty("offlinemax", out var o) ? o.GetInt32() : 0).DefaultIfEmpty(0).Max()
            : 0;
        if (offline > 1)
            info.Players = offline;
        else if (modes.Count == 1 && modes[0] == "Single player")
            info.Players = 1;

        // Pictures, used for store games (retro games get theirs from ScreenScraper and libretro).
        if (g.TryGetProperty("cover", out var cover) && cover.TryGetProperty("image_id", out var coverId))
            info.Media.Add(new MediaCandidate(MediaType.BoxFront, ImageUrl("t_cover_big_2x", coverId.GetString()!), SourceName));
        if (FirstImage(g, "screenshots") is { } shot)
            info.Media.Add(new MediaCandidate(MediaType.Snap, ImageUrl("t_screenshot_big", shot), SourceName));
        if (FirstImage(g, "artworks") is { } art)
            info.Media.Add(new MediaCandidate(MediaType.Fanart, ImageUrl("t_1080p", art), SourceName));

        if (g.TryGetProperty("involved_companies", out var companies) && companies.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in companies.EnumerateArray())
            {
                var name = c.TryGetProperty("company", out var co) && co.TryGetProperty("name", out var cn) ? cn.GetString() : null;
                if (name is null)
                    continue;
                if (info.Publisher is null && c.TryGetProperty("publisher", out var p) && p.GetBoolean())
                    info.Publisher = name;
                if (info.Developer is null && c.TryGetProperty("developer", out var d) && d.GetBoolean())
                    info.Developer = name;
            }
        }
        return info;
    }

    /// <summary>IGDB names some genres in a long form, such as "Role-playing (RPG)" and "Hack and slash/Beat 'em up".</summary>
    private static string CleanGenre(string name) => name switch
    {
        "Role-playing (RPG)" => "Role-playing",
        "Real Time Strategy (RTS)" => "Strategy",
        "Turn-based strategy (TBS)" => "Strategy",
        "Hack and slash/Beat 'em up" => "Beat 'em up",
        "Point-and-click" => "Adventure",
        _ => name,
    };

    private static IEnumerable<string> Names(JsonElement g, string property)
    {
        if (!g.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } s)
                yield return s;
        }
    }

    private async Task<JsonDocument?> PostAsync(string endpoint, string body, MetadataSettings settings, CancellationToken ct)
    {
        var token = await GetTokenAsync(settings, ct).ConfigureAwait(false);
        return await _gate.RunAsync(async t =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/" + endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/plain"),
            };
            request.Headers.Add("Client-ID", settings.IgdbClientId);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, t).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _token = null;
                throw new IgdbUnavailableException("IGDB refused the Twitch client ID or secret. Check them in Settings.");
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new HttpRequestException("IGDB is busy (too many requests).", null, response.StatusCode);
            response.EnsureSuccessStatusCode();
            var stream = await response.Content.ReadAsStreamAsync(t).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: t).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private async Task<string> GetTokenAsync(MetadataSettings settings, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var key = settings.IgdbClientId + "|" + settings.IgdbClientSecret;
            if (_token is not null && _tokenFor == key && DateTime.UtcNow < _tokenExpires)
                return _token;

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = settings.IgdbClientId ?? "",
                ["client_secret"] = settings.IgdbClientSecret ?? "",
                ["grant_type"] = "client_credentials",
            });
            using var response = await http.PostAsync("https://id.twitch.tv/oauth2/token", form, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new IgdbUnavailableException("Twitch refused the IGDB client ID or secret. Check them in Settings.");
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            _token = doc.RootElement.GetProperty("access_token").GetString();
            _tokenExpires = DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32() - 300);
            _tokenFor = key;
            return _token!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }
}

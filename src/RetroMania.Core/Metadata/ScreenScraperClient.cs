using System.Globalization;
using System.Net;
using System.Text.Json;
using RetroMania.Core.Data;

namespace RetroMania.Core.Metadata;

/// <summary>Why ScreenScraper stopped answering, so the scraper can stop asking.</summary>
public sealed class ScreenScraperUnavailableException(string message, bool untilTomorrow) : Exception(message)
{
    /// <summary>The daily quota is used up, rather than the login being wrong.</summary>
    public bool UntilTomorrow { get; } = untilTomorrow;
}

/// <summary>
/// ScreenScraper API v2 (jeuInfos). Matches by CRC, file name and size, and returns names, descriptions,
/// genres and artwork. Needs a developer ID (one per app) and works best with the user's own login,
/// which raises their thread count and daily quota.
/// </summary>
public sealed class ScreenScraperClient(HttpClient http)
{
    public const string SourceName = "ScreenScraper";
    private const string SoftName = "RetroMania";

    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.Ordinal)
    {
        ["box-2D"] = MediaType.BoxFront,
        ["box-2D-back"] = MediaType.BoxBack,
        ["sstitle"] = MediaType.Title,
        ["ss"] = MediaType.Snap,
        ["wheel"] = MediaType.Logo,
        ["fanart"] = MediaType.Fanart,
        // The normalised video is smaller and has even sound levels; the plain capture is the fallback.
        ["video-normalized"] = MediaType.Video,
        ["video"] = MediaType.Video,
    };

    private RateGate _gate = new(1, TimeSpan.FromMilliseconds(1200));
    private int _threads = 1;

    /// <summary>Daily requests used and allowed, from the last answer.</summary>
    public (int Today, int Max)? Quota { get; private set; }

    /// <summary>
    /// Checks the user's login with ScreenScraper. Returns what ScreenScraper says about the account on success,
    /// or why it failed. The password is sent only to ScreenScraper.
    /// </summary>
    public async Task<(bool Ok, string Message)> TestAsync(MetadataSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(settings.ScreenScraperDevId))
            return (false, "This copy of Retro Mania doesn't include ScreenScraper's developer access, so the login can't be checked.");
        if (string.IsNullOrWhiteSpace(settings.ScreenScraperUser) || string.IsNullOrEmpty(settings.ScreenScraperPassword))
            return (false, "Enter your ScreenScraper username and password first.");
        var query = new List<(string, string?)>
        {
            ("devid", settings.ScreenScraperDevId),
            ("devpassword", settings.ScreenScraperDevPassword),
            ("softname", SoftName),
            ("output", "json"),
            ("ssid", settings.ScreenScraperUser.Trim()),
            ("sspassword", settings.ScreenScraperPassword),
        };
        var url = "https://api.screenscraper.fr/api2/ssuserInfos.php?" + string.Join('&',
            query.Where(q => !string.IsNullOrEmpty(q.Item2)).Select(q => q.Item1 + "=" + Uri.EscapeDataString(q.Item2!)));
        try
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if ((int)response.StatusCode is 401 or 403)
                return (false, "ScreenScraper refused the username or password.");
            if ((int)response.StatusCode >= 500)
                return (false, $"ScreenScraper isn't answering at the moment ({(int)response.StatusCode}). Try again later.");
            try
            {
                using var doc = JsonDocument.Parse(body);
                var user = doc.RootElement.GetProperty("response").GetProperty("ssuser");
                string Field(string name) => user.TryGetProperty(name, out var v) ? v.ToString() : "?";
                return (true, $"Signed in as {Field("id")}. Up to {Field("maxthreads")} downloads at once, {Field("requeststoday")} of {Field("maxrequestsperday")} look-ups used today.");
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return body.Contains("identifiants", StringComparison.OrdinalIgnoreCase) || body.Contains("login", StringComparison.OrdinalIgnoreCase)
                    ? (false, "ScreenScraper refused the username or password.")
                    : (false, "ScreenScraper's answer wasn't understood: " + (body.Length > 120 ? body[..120] : body).Trim());
            }
        }
        catch (HttpRequestException e)
        {
            return (false, "Couldn't reach ScreenScraper: " + e.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, "ScreenScraper took too long to answer. Try again later.");
        }
    }

    public async Task<FoundInfo?> LookUpAsync(LookupRequest request, MetadataSettings settings, CancellationToken ct)
    {
        if (SourcePlatformIds.ScreenScraper(request.Platform.Id) is not { } systemId)
            return null;

        var query = new List<(string, string?)>
        {
            ("devid", settings.ScreenScraperDevId),
            ("devpassword", settings.ScreenScraperDevPassword),
            ("softname", SoftName),
            ("output", "json"),
            ("ssid", settings.ScreenScraperUser),
            ("sspassword", settings.ScreenScraperPassword),
            ("systemeid", systemId.ToString(CultureInfo.InvariantCulture)),
            ("romtype", "rom"),
            ("crc", request.Crc32),
            ("romnom", request.FileName),
            ("romtaille", request.FileSize?.ToString(CultureInfo.InvariantCulture)),
        };
        var url = "https://api.screenscraper.fr/api2/jeuInfos.php?" + string.Join('&',
            query.Where(q => !string.IsNullOrEmpty(q.Item2)).Select(q => q.Item1 + "=" + Uri.EscapeDataString(q.Item2!)));

        return await _gate.RunAsync(async token =>
        {
            using var response = await http.GetAsync(url, token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            switch ((int)response.StatusCode)
            {
                case 404:
                    return null; // no match for this file
                case 401 or 403:
                    throw new ScreenScraperUnavailableException("ScreenScraper refused the login details. Check them in Settings.", false);
                case 429 or 430 or 431:
                    throw new ScreenScraperUnavailableException("ScreenScraper's daily limit is used up. It carries on tomorrow.", true);
                case >= 500:
                    throw new HttpRequestException($"ScreenScraper is unavailable ({(int)response.StatusCode}).", null, response.StatusCode);
            }
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            try
            {
                using var doc = JsonDocument.Parse(body);
                return Parse(doc.RootElement.GetProperty("response"), settings);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // ScreenScraper answers some errors as plain text with status 200.
                if (body.Contains("identifiants", StringComparison.OrdinalIgnoreCase) || body.Contains("login", StringComparison.OrdinalIgnoreCase))
                    throw new ScreenScraperUnavailableException("ScreenScraper refused the login details. Check them in Settings.", false);
                if (body.Contains("quota", StringComparison.OrdinalIgnoreCase) || body.Contains("maximum", StringComparison.OrdinalIgnoreCase))
                    throw new ScreenScraperUnavailableException("ScreenScraper's daily limit is used up. It carries on tomorrow.", true);
                return null;
            }
        }, ct).ConfigureAwait(false);
    }

    public Task<byte[]?> DownloadAsync(string url, CancellationToken ct) => _gate.RunAsync(async token =>
    {
        using var response = await http.GetAsync(url, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;
        var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        return bytes.Length < 64 ? null : bytes; // "NOMEDIA" and similar text replies
    }, ct);

    private FoundInfo? Parse(JsonElement response, MetadataSettings settings)
    {
        if (response.TryGetProperty("ssuser", out var user))
        {
            var threads = Int(user, "maxthreads") ?? 1;
            if (threads != _threads && threads is >= 1 and <= 8)
            {
                _threads = threads;
                _gate = new RateGate(threads, TimeSpan.FromMilliseconds(1200 / threads));
            }
            if (Int(user, "requeststoday") is { } today && Int(user, "maxrequestsperday") is { } max)
                Quota = (today, max);
        }
        if (!response.TryGetProperty("jeu", out var game) || game.ValueKind != JsonValueKind.Object)
            return null;

        var regions = RegionCodes(settings.Region);
        var info = new FoundInfo { SourceId = Long(game, "id") };
        info.Description = PickLanguage(game, "synopsis", settings.Language)?.Trim();
        info.Publisher = Text(game, "editeur");
        info.Developer = Text(game, "developpeur");
        if (Text(game, "joueurs") is { } players)
            info.Players = players.Split('-', '+').Select(p => int.TryParse(p.Trim(), out var n) ? n : 0).DefaultIfEmpty(0).Max() is > 0 and var n2 ? n2 : null;
        if (Text(game, "note") is { } note && int.TryParse(note, out var outOf20))
            info.Rating = Math.Clamp(outOf20 * 5, 0, 100);
        if (PickRegion(game, "dates", regions) is { Length: >= 4 } date && int.TryParse(date[..4], out var year))
            info.Year = year;

        if (game.TryGetProperty("genres", out var genres) && genres.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in genres.EnumerateArray())
            {
                // Keep top-level genres ("Platform"), not sub-genres ("Shoot'em Up / Vertical").
                if (Text(g, "parentid") is { } parent && parent != "0")
                    continue;
                if (PickLanguage(g, "noms", settings.Language) is { Length: > 0 } name)
                    info.Genres.Add(name.Trim());
            }
        }
        if (game.TryGetProperty("familles", out var families) && families.ValueKind == JsonValueKind.Array)
        {
            info.Series = families.EnumerateArray().Select(f => PickLanguage(f, "noms", settings.Language)).FirstOrDefault(n => n is { Length: > 0 });
        }

        if (game.TryGetProperty("medias", out var medias) && medias.ValueKind == JsonValueKind.Array)
        {
            var all = medias.EnumerateArray().ToList();
            foreach (var (ssType, ourType) in MediaTypes)
            {
                if (info.Media.Any(m => m.Type == ourType))
                    continue;
                var pick = all.Where(m => Text(m, "type") == ssType)
                              .OrderBy(m => RegionRank(Text(m, "region"), regions))
                              .FirstOrDefault();
                if (pick.ValueKind == JsonValueKind.Object && Text(pick, "url") is { } mediaUrl)
                    info.Media.Add(new MediaCandidate(ourType, mediaUrl, SourceName));
            }
        }
        return info;
    }

    private static string[] RegionCodes(string preferred) => preferred switch
    {
        "USA" => ["us", "wor", "eu", "uk", "ss", "jp"],
        "Japan" => ["jp", "wor", "us", "eu", "ss"],
        "World" => ["wor", "eu", "uk", "us", "ss", "jp"],
        _ => ["uk", "eu", "wor", "us", "ss", "jp"],
    };

    private static int RegionRank(string? region, string[] order)
    {
        var i = region is null ? -1 : Array.IndexOf(order, region);
        return i < 0 ? order.Length : i;
    }

    private static string? PickRegion(JsonElement parent, string property, string[] order)
    {
        if (!parent.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        return list.EnumerateArray().OrderBy(e => RegionRank(Text(e, "region"), order)).Select(e => Text(e, "text")).FirstOrDefault();
    }

    private static string? PickLanguage(JsonElement parent, string property, string language)
    {
        if (!parent.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        var items = list.EnumerateArray().ToList();
        return items.Where(e => Text(e, "langue") == language).Select(e => Text(e, "text")).FirstOrDefault()
            ?? items.Where(e => Text(e, "langue") == "en").Select(e => Text(e, "text")).FirstOrDefault();
    }

    private static string? Text(JsonElement e, string property)
    {
        if (!e.TryGetProperty(property, out var v))
            return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.Object when v.TryGetProperty("text", out var t) => t.ValueKind == JsonValueKind.String ? t.GetString() : t.GetRawText(),
            _ => null,
        };
    }

    private static int? Int(JsonElement e, string property) =>
        int.TryParse(Text(e, property), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static long? Long(JsonElement e, string property) =>
        long.TryParse(Text(e, property), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}

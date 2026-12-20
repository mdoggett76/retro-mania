using RetroMania.Core.Platforms;
using RetroMania.Core.Remakes;

namespace RetroMania.Core.Library;

/// <summary>One kind of thing a search of the library can look for.</summary>
public sealed record SearchKind(string Key, string Name, bool OnByDefault);

/// <summary>
/// The kinds of thing a library search looks for. Games are looked for unless they are turned off; the extras
/// that come with collections (things to read, listen to and watch) are looked for once they are turned on.
/// </summary>
public static class SearchKinds
{
    /// <summary>The setting that holds the kinds turned on, as keys joined with "|". Unset means the defaults.</summary>
    public const string SettingKey = "search.kinds";

    public const string Roms = "roms";
    public const string Stores = "stores";
    public const string Remakes = "remakes";

    public static readonly IReadOnlyList<SearchKind> All =
    [
        new(Roms, "Retro ROMs", true),
        new(Stores, "Storefront Games", true),
        new(Remakes, "Retro Remakes", true),
        new("magazines", "Magazines", false),
        new("books", "Books", false),
        new("soundtracks", "Soundtracks", false),
        new("catalogs", "Catalogs", false),
        new("videos", "Videos", false),
    ];

    /// <summary>The kinds a setting's value turns on: the defaults when it was never saved.</summary>
    public static IReadOnlySet<string> Parse(string? setting) =>
        setting is null
            ? All.Where(k => k.OnByDefault).Select(k => k.Key).ToHashSet()
            : setting.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(k => All.Any(a => a.Key == k)).ToHashSet();

    public static string Format(IEnumerable<string> kinds) => string.Join("|", All.Select(k => k.Key).Where(kinds.Contains));

    /// <summary>The kind a platform's games belong to.</summary>
    public static string KindOf(PlatformInfo platform) =>
        platform.Id == RemakeLibrary.PlatformId ? Remakes
        : platform.IsStore ? Stores
        : platform.IsReading ? platform.Id
        : Roms;

    /// <summary>The platforms a search looks in, or null when every kind is on and nothing is left out.</summary>
    public static IReadOnlyList<string>? Platforms(IReadOnlySet<string> kinds) =>
        All.All(k => kinds.Contains(k.Key))
            ? null
            : PlatformCatalog.All.Where(p => kinds.Contains(KindOf(p))).Select(p => p.Id).ToList();
}

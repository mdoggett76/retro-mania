namespace RetroMania.Core.Stores;

/// <summary>A game a store knows about: installed on this PC, or owned on the account.</summary>
/// <param name="Store">The platform id of the store: steam, xbox, epic, gog, ea or ubisoft.</param>
/// <param name="Id">The store's own id for the game, kept as the game's serial.</param>
/// <param name="InstallFolder">Where it is installed, or null when it is only owned.</param>
/// <param name="PlaySeconds">Play time the store has recorded, when it says.</param>
public sealed record StoreGame(string Store, string Id, string Title, string? InstallFolder,
    long? PlaySeconds = null, DateTime? LastPlayed = null)
{
    // What the store itself says about the game, kept when the game is first added.
    public string? Developer { get; init; }
    public string? Publisher { get; init; }
    public string? Genre { get; init; }
    public string? Description { get; init; }
    public int? Year { get; init; }

    public bool Installed => InstallFolder is not null;
}

/// <summary>How to start (or install) a store game: a target for the Windows shell and its arguments.</summary>
public sealed record StoreLaunch(string StoreName, string Target, string? Arguments, string? InstallFolder)
{
    public bool Installed => InstallFolder is not null;
}

/// <summary>
/// Something the store's own app can do for a game, started by a link the app registers with Windows: install
/// it, remove it, check its files, show its store page. Retro Mania hands over; the store's app does the work.
/// </summary>
/// <param name="Label">What the menu says, such as "Install" or "Store page".</param>
/// <param name="Target">The link or program to open.</param>
/// <param name="Hint">A line saying what will happen, shown on hover.</param>
/// <param name="Changes">True when it changes what is on this PC (install, update, uninstall), so the library is read again afterwards.</param>
public sealed record StoreAction(string Label, string Target, string? Arguments = null, string? Hint = null, bool Changes = false);

/// <summary>What a store's files on this PC say about one game.</summary>
/// <param name="UpdateNeeded">The store has an update waiting for it.</param>
/// <param name="Busy">The store is downloading or installing it now.</param>
/// <param name="Progress">How far that download has got, from 0 to 1, when the store says.</param>
/// <param name="SizeBytes">The space it takes on disk.</param>
/// <param name="Updated">When the store last updated it.</param>
/// <param name="Build">The store's own number for the installed version.</param>
public sealed record StoreInstallState(bool Installed, bool UpdateNeeded = false, bool Busy = false, double? Progress = null,
    long? SizeBytes = null, DateTime? Updated = null, string? Build = null)
{
    /// <summary>One line for the game info box, such as "Installed · 11.6 GB · updated 3 Dec 2026".</summary>
    public string Describe(IFormatProvider? culture = null)
    {
        if (Busy)
            return Progress is { } p ? string.Format(culture, "Downloading {0:0}%", Math.Clamp(p, 0, 1) * 100) : "Downloading";
        if (!Installed)
            return StoreLibrary.NotInstalled;
        var parts = new List<string> { UpdateNeeded ? "Update available" : "Installed" };
        if (SizeBytes is > 0)
            parts.Add(Size(SizeBytes.Value, culture));
        if (Updated is { } when)
            parts.Add("updated " + when.ToLocalTime().ToString("d MMM yyyy", culture));
        return string.Join(" · ", parts);
    }

    internal static string Size(long bytes, IFormatProvider? culture) =>
        bytes >= 1L << 30 ? string.Format(culture, "{0:0.#} GB", bytes / (double)(1L << 30))
        : string.Format(culture, "{0:0} MB", Math.Max(1, bytes / (double)(1L << 20)));
}

/// <summary>One store: what is installed, and how to start a game through the store's own app.</summary>
public interface IGameStore
{
    /// <summary>The platform id: steam, xbox, epic, gog, ea or ubisoft.</summary>
    string Id { get; }

    string Name { get; }

    /// <summary>True when the store's app is on this PC.</summary>
    bool IsPresent { get; }

    /// <summary>The store's own page for downloading its app.</summary>
    string DownloadUrl { get; }

    /// <summary>Games installed on this PC, read from the files the store's app keeps.</summary>
    IReadOnlyList<StoreGame> Installed();

    /// <summary>How to start an installed game, or open the store to install one that isn't.</summary>
    StoreLaunch Launch(string id, string? installFolder);

    /// <summary>
    /// Games in the account's library that the store's app has noted on this PC, installed or not. Empty when
    /// the store keeps no such list; nothing is asked of the store's servers here.
    /// </summary>
    IReadOnlyList<StoreGame> Owned() => [];

    /// <summary>What else the store's app can do for a game, beyond starting it.</summary>
    IReadOnlyList<StoreAction> Actions(string id, string title, bool installed) => [];

    /// <summary>What the store's files say about a game now: update waiting, download under way, size. Null when the store doesn't say.</summary>
    StoreInstallState? State(string id) => null;
}

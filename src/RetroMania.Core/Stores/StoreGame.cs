namespace RetroMania.Core.Stores;

/// <summary>A game a store knows about: installed on this PC, or owned on the account.</summary>
/// <param name="Store">The platform id of the store: steam, xbox, epic, ea or ubisoft.</param>
/// <param name="Id">The store's own id for the game, kept as the game's serial.</param>
/// <param name="InstallFolder">Where it is installed, or null when it is only owned.</param>
/// <param name="PlaySeconds">Play time the store has recorded, when it says.</param>
public sealed record StoreGame(string Store, string Id, string Title, string? InstallFolder,
    long? PlaySeconds = null, DateTime? LastPlayed = null)
{
    public bool Installed => InstallFolder is not null;
}

/// <summary>How to start (or install) a store game: a target for the Windows shell and its arguments.</summary>
public sealed record StoreLaunch(string StoreName, string Target, string? Arguments, string? InstallFolder)
{
    public bool Installed => InstallFolder is not null;
}

/// <summary>One store: what is installed, and how to start a game through the store's own app.</summary>
public interface IGameStore
{
    /// <summary>The platform id: steam, xbox, epic, ea or ubisoft.</summary>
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
}

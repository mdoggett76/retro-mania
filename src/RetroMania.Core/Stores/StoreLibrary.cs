using System.Globalization;
using RetroMania.Core.Data;
using RetroMania.Core.Import;

namespace RetroMania.Core.Stores;

/// <summary>What a look at the stores changed in the library.</summary>
public sealed record StoreSyncResult(int Added, int Changed, IReadOnlyList<string> Notes);

/// <summary>
/// Keeps the library in step with the PC game stores: adds games that are installed (and, for Steam with a Web
/// API key, every game owned), marks which are installed, and says how to start each through its store's app.
/// A store game has no files in the library; its store id is its serial and "Not installed" its tag.
/// </summary>
public sealed class StoreLibrary(LibraryDatabase db, IReadOnlyList<IGameStore> stores)
{
    public const string NotInstalled = "Not installed";

    public IReadOnlyList<IGameStore> Stores => stores;

    public SteamStore? Steam => stores.OfType<SteamStore>().FirstOrDefault();

    /// <summary>The stores with an app of their own, which Settings lists. Modern Retro Games has its own section instead.</summary>
    public IReadOnlyList<IGameStore> Apps => stores.Where(s => s.Id != Remakes.RemakeLibrary.PlatformId).ToList();

    public IGameStore? Find(string platformId) => stores.FirstOrDefault(s => s.Id == platformId);

    /// <summary>The stores on this PC, as they are by default.</summary>
    public static IReadOnlyList<IGameStore> Default() => [new SteamStore(), new XboxStore(), new EpicStore(), new GogStore(), new EaStore(), new UbisoftStore()];

    /// <summary>How to start a store game now, looking again at whether it is installed.</summary>
    public StoreLaunch? Launch(GameRecord game)
    {
        if (Find(game.PlatformId) is not { } store || game.Serial is not { } id)
            return null;
        var installed = store.Installed().FirstOrDefault(g => g.Id == id);
        return store.Launch(id, installed?.InstallFolder);
    }

    /// <summary>What the store's app can do for a game, such as install it or show its store page.</summary>
    public IReadOnlyList<StoreAction> Actions(GameRecord game)
    {
        if (Find(game.PlatformId) is not { } store || game.Serial is not { } id || store.Id == Remakes.RemakeLibrary.PlatformId)
            return [];
        return store.Actions(id, game.Title, game.Tags != NotInstalled);
    }

    /// <summary>What the store's files say about a game now. Null when the store doesn't say.</summary>
    public StoreInstallState? State(GameRecord game) =>
        Find(game.PlatformId) is { } store && game.Serial is { } id ? store.State(id) : null;

    /// <summary>Windows' own list of installed apps, where a game from a store with no uninstall link is removed.</summary>
    internal static StoreAction WindowsUninstall(string storeName) =>
        new("Uninstall…", "ms-settings:appsfeatures", null, $"Opens Windows' list of installed apps, where the game can be removed. {storeName} has no link for this.", true);

    /// <summary>
    /// Reads every store and updates the library. Steam's owned games are asked for when a key and account id
    /// are given; a failure there is reported in the notes and the installed games are still read.
    /// </summary>
    /// <param name="gamePass">The PC Game Pass catalogue, when the user wants its games listed under Xbox; null when they don't.</param>
    public async Task<StoreSyncResult> SyncAsync(HttpClient? http, string? steamKey, string? steamId, CancellationToken ct, Func<string, bool>? enabled = null,
        Func<CancellationToken, Task<IReadOnlyList<GamePassGame>?>>? gamePass = null)
    {
        var notes = new List<string>();
        int added = 0, changed = 0;
        foreach (var store in stores)
        {
            ct.ThrowIfCancellationRequested();
            // A store the user has switched off is left alone: its games stay in the library but aren't updated.
            if (enabled is not null && !enabled(store.Id))
                continue;
            var installed = await Task.Run(store.Installed, ct).ConfigureAwait(false);
            // What the store's app has noted about the account's library on this PC, where it keeps such a list.
            IReadOnlyList<StoreGame> owned = await Task.Run(store.Owned, ct).ConfigureAwait(false);
            var ownedKnown = owned.Count > 0;
            if (store is SteamStore steam && http is not null && !string.IsNullOrWhiteSpace(steamKey))
            {
                var account = string.IsNullOrWhiteSpace(steamId) ? steam.SignedInAccount() : steamId.Trim();
                if (account is null)
                {
                    notes.Add("Steam: sign in to Steam on this PC once, so Retro Mania knows which account's games to list.");
                }
                else
                {
                    try
                    {
                        owned = await SteamStore.OwnedAsync(http, steamKey.Trim(), account, ct).ConfigureAwait(false);
                        ownedKnown = true;
                        if (owned.Count == 0)
                            notes.Add("Steam listed no games for your account. In Steam, set Profile > Edit Profile > Privacy Settings > Game details to Public, then refresh.");
                    }
                    catch (HttpRequestException e)
                    {
                        notes.Add("Steam's list of games you own could not be read: " + e.Message);
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        notes.Add("Steam's list of games you own could not be read: the answer wasn't understood.");
                    }
                }
            }
            if (store is XboxStore)
            {
                var pass = gamePass is null ? [] : await gamePass(ct).ConfigureAwait(false);
                // Null is a catalogue that couldn't be had: leave what is listed alone.
                if (pass is not null)
                {
                    owned = GamePassGames(pass, installed);
                    ownedKnown = owned.Count > 0;
                    changed += RemoveGamePassLeavers(owned);
                }
            }
            var (a, c) = Apply(store.Id, installed, owned, ownedKnown);
            added += a;
            changed += c;
        }
        return new StoreSyncResult(added, changed, notes);
    }

    /// <summary>The Game Pass games to list as ready to install: the catalogue, less the ones already on this PC.</summary>
    internal static IReadOnlyList<StoreGame> GamePassGames(IReadOnlyList<GamePassGame> catalogue, IReadOnlyList<StoreGame> installed)
    {
        // An installed Xbox game's id is its package family, "!", and its app.
        var here = installed.Select(g => g.Id.Split('!')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var titles = installed.Select(g => GameName.MakeSortTitle(g.Title)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return catalogue
            .Where(g => (g.PackageFamilyName is null || !here.Contains(g.PackageFamilyName)) && !titles.Contains(GameName.MakeSortTitle(g.Title)))
            .Select(g => new StoreGame(XboxStore.StoreId, GamePassCatalog.Prefix + g.ProductId, g.Title, null)
            {
                Developer = g.Developer,
                Publisher = g.Publisher,
                Genre = g.Genre,
                Description = g.Description,
                Year = g.Year,
            })
            .GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    /// <summary>
    /// Takes away Game Pass entries that no longer belong: games that left Game Pass, games now installed
    /// (which are listed as installed games instead), and all of them when the user switches Game Pass off.
    /// </summary>
    private int RemoveGamePassLeavers(IReadOnlyList<StoreGame> listed)
    {
        var keep = listed.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var gone = db.GetGamesBySerial(XboxStore.StoreId)
            .Where(g => g.Key.StartsWith(GamePassCatalog.Prefix, StringComparison.Ordinal) && !keep.Contains(g.Key))
            .Select(g => g.Value.Id).ToList();
        return db.DeleteGames(gone);
    }

    /// <summary>Adds new games and updates known ones for one store. Games are never removed here.</summary>
    internal (int Added, int Changed) Apply(string storeId, IReadOnlyList<StoreGame> installed, IReadOnlyList<StoreGame> owned, bool ownedKnown)
    {
        var byId = new Dictionary<string, StoreGame>(StringComparer.Ordinal);
        foreach (var g in owned)
            byId[g.Id] = g;
        foreach (var g in installed)
            byId[g.Id] = byId.TryGetValue(g.Id, out var o)
                ? g with { PlaySeconds = o.PlaySeconds ?? g.PlaySeconds, LastPlayed = o.LastPlayed ?? g.LastPlayed }
                : g;

        var known = db.GetGamesBySerial(storeId);
        var fresh = new List<(GameRecord, IReadOnlyList<GameFileRecord>)>();
        var updates = new List<GameRecord>();
        foreach (var g in byId.Values)
        {
            var tags = g.Installed ? null : NotInstalled;
            var lastPlayed = g.LastPlayed?.ToString("o", CultureInfo.InvariantCulture);
            if (!known.TryGetValue(g.Id, out var have))
            {
                fresh.Add((new GameRecord
                {
                    PlatformId = storeId,
                    Title = g.Title,
                    SortTitle = GameName.MakeSortTitle(g.Title),
                    Serial = g.Id,
                    Tags = tags,
                    Developer = g.Developer,
                    Publisher = g.Publisher,
                    Genre = g.Genre,
                    Description = g.Description,
                    Year = g.Year,
                }, []));
                if (g.PlaySeconds is > 0 || lastPlayed is not null)
                    updates.Add(new GameRecord { Title = g.Title, SortTitle = GameName.MakeSortTitle(g.Title), Tags = tags, PlaySeconds = g.PlaySeconds ?? 0, LastPlayed = lastPlayed, Serial = g.Id });
                continue;
            }
            var later = lastPlayed is not null && (have.LastPlayed is null || string.CompareOrdinal(have.LastPlayed, lastPlayed) < 0);
            if (have.Title != g.Title || have.Tags != tags || (g.PlaySeconds ?? 0) > have.PlaySeconds || later)
                updates.Add(new GameRecord { Id = have.Id, Title = g.Title, SortTitle = GameName.MakeSortTitle(g.Title), Tags = tags, PlaySeconds = g.PlaySeconds ?? 0, LastPlayed = lastPlayed });
        }
        // A game that was installed and no longer is: still in the library, marked as not installed.
        foreach (var (id, have) in known)
            if (!byId.ContainsKey(id) && have.Tags != NotInstalled)
                updates.Add(new GameRecord { Id = have.Id, Title = have.Title, SortTitle = GameName.MakeSortTitle(have.Title), Tags = NotInstalled, PlaySeconds = 0 });

        var changed = updates.Count(u => u.Id != 0);
        if (fresh.Count > 0)
        {
            db.AddGames(fresh);
            // New games get their ids on insert; give the store's play time to those that have some.
            var ids = fresh.ToDictionary(f => f.Item1.Serial!, f => f.Item1.Id, StringComparer.Ordinal);
            foreach (var u in updates.Where(u => u.Id == 0))
                u.Id = ids[u.Serial!];
        }
        db.UpdateStoreGames(updates);
        return (fresh.Count, changed);
    }
}

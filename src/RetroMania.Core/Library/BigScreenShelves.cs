using RetroMania.Core.Data;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;
using RetroMania.Core.Stores;

namespace RetroMania.Core.Library;

/// <summary>A tab along the top of Big Screen: a name, and what it shows (null for Home).</summary>
public sealed record BigTab(string Name, string? Id);

/// <summary>
/// A row of games in Big Screen. Each game is its versions joined, as in the desktop view: the first is the one
/// on show. <paramref name="Note"/> is a line about the row, such as how far through a journey the user is.
/// </summary>
public sealed record BigShelf(string Title, IReadOnlyList<IReadOnlyList<GameRecord>> Games, string? Note = null);

/// <summary>
/// What Big Screen shows: its tabs and the shelves of each. It follows the desktop view's rules: a store game
/// that is not on this PC is left out, and a game on several machines (or twice on one) is one tile.
/// </summary>
public static class BigScreenShelves
{
    public const int ShelfSize = 40;
    public const string Favourites = "*favourites", Lists = "*lists", Journeys = "*journeys", Publishers = "*publishers";

    /// <summary>Home, Favourites, Game Lists, Journeys when there are any, Publishers, then each machine and store with a game to play.</summary>
    public static IReadOnlyList<BigTab> Tabs(LibraryDatabase db)
    {
        var tabs = new List<BigTab> { new("Home", null), new("Favourites", Favourites) };
        var counts = db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
        foreach (var waiting in db.GetNotInstalledCounts())
            counts[waiting.PlatformId] = counts.GetValueOrDefault(waiting.PlatformId) - waiting.Games;
        if (counts.Values.Any(n => n > 0))
            tabs.Add(new BigTab("Game Lists", Lists));
        if (db.GetJourneys().Count > 0)
            tabs.Add(new BigTab("Journeys", Journeys));
        if (counts.Values.Any(n => n > 0))
            tabs.Add(new BigTab("Publishers", Publishers));
        tabs.AddRange(PlatformCatalog.All.Where(p => counts.GetValueOrDefault(p.Id) > 0).Select(p => new BigTab(p.Name, p.Id)));
        return tabs;
    }

    private static bool OnThisPc(GameRecord g) => g.Tags != StoreLibrary.NotInstalled;

    /// <summary>The shelves of a tab, empty ones left out.</summary>
    public static IReadOnlyList<BigShelf> Build(LibraryDatabase db, string? tab)
    {
        var shelves = new List<BigShelf>();
        void Add(string title, GameQuery q, string? note = null)
        {
            // More than is wanted is read, since joining versions makes the row shorter.
            var games = db.QueryGames(q.Limit < 1000 ? q with { Limit = q.Limit * 3, Installed = true } : q with { Installed = true });
            var joined = GameVersions.Group(games).Take(q.Limit).ToList();
            if (joined.Count > 0)
                shelves.Add(new BigShelf(title, joined, note));
        }

        switch (tab)
        {
            case Favourites:
                Add("Favourites", new GameQuery(Section: LibrarySection.Favourites, Limit: 2000));
                return shelves;

            case Lists:
                var (ideas, basis) = db.GetGamingIdeas(ShelfSize);
                var picks = ideas.Where(OnThisPc).ToList();
                if (picks.Count > 0)
                    shelves.Add(new BigShelf("Gaming Ideas", GameVersions.Group(picks), basis));
                foreach (var list in db.GetGameLists())
                {
                    if (list.ParsedRules is { } rules)
                        Add(list.Name, new GameQuery(Rules: rules, Sort: GameSort.Rating, Limit: ShelfSize));
                }
                return shelves;

            case Journeys:
                foreach (var journey in db.GetJourneys())
                {
                    // A journey keeps its order, and each stop is its own tile: the tour is the point.
                    var stops = db.GetJourneyStops(journey.Id).Where(s => OnThisPc(s.Game)).ToList();
                    if (stops.Count == 0)
                        continue;
                    var visited = stops.Count(s => s.Visited);
                    shelves.Add(new BigShelf(journey.Name, stops.Select(s => (IReadOnlyList<GameRecord>)[s.Game]).ToList(),
                        visited == stops.Count ? "Journey complete" : $"{visited} of {stops.Count} stops visited"));
                }
                return shelves;

            case Publishers:
                // Publisher Spotlight: a shelf for each famous publisher, holding its best-known games that can be played.
                var playable = RetroMania.Core.Publishers.PublisherLibrary.Playable(db).Where(OnThisPc).ToList();
                var byTitle = RetroMania.Core.Publishers.PublisherLibrary.ByTitle(playable);
                foreach (var publisher in RetroMania.Core.Publishers.PublisherCatalog.All)
                {
                    var spot = RetroMania.Core.Publishers.PublisherLibrary.For(publisher, byTitle, []);
                    var owned = spot.Games.Where(g => g.InLibrary).Select(g => g.Copies).ToList();
                    if (owned.Count > 0)
                        shelves.Add(new BigShelf(publisher.Name, owned,
                            $"Founded {publisher.Founded}, {publisher.Country}. {owned.Count} of {spot.Games.Count} best-known games in your library"));
                }
                return shelves;
        }

        var platform = tab;
        Add("Continue playing", new GameQuery(PlatformId: platform, Section: LibrarySection.RecentlyPlayed, Limit: 20));
        Add("Favourites", new GameQuery(PlatformId: platform, Section: LibrarySection.Favourites, Limit: ShelfSize));
        Add("Best rated", new GameQuery(PlatformId: platform, Sort: GameSort.Rating, Limit: ShelfSize));
        if (platform is null)
        {
            Add("Recently added", new GameQuery(Sort: GameSort.RecentlyAdded, Limit: ShelfSize));
            // One shelf per machine, best rated first.
            foreach (var p in Tabs(db).Where(t => t.Id is not null && !t.Id.StartsWith('*')))
                Add(p.Name, new GameQuery(PlatformId: p.Id, Sort: GameSort.Rating, Limit: ShelfSize));
        }
        else
        {
            // The machine's biggest genres, then everything A to Z.
            foreach (var genre in db.GetCategories("genre", platform).OrderByDescending(c => c.Games).Take(8))
                Add(genre.Name, new GameQuery(PlatformId: platform, Sort: GameSort.Rating, Limit: ShelfSize, CategoryIds: [genre.Id]));
            Add("All games A to Z", new GameQuery(PlatformId: platform, Limit: 200_000));
        }
        return shelves;
    }
}

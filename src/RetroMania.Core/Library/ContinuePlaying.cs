using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Platforms;

namespace RetroMania.Core.Library;

/// <summary>The game to carry on with, and the save to carry on from when it has one.</summary>
public sealed record ContinueOffer(GameRecord Game, SaveState? State)
{
    public string Label => "Continue " + Game.Title;

    /// <summary>Where it carries on from, in words.</summary>
    public string Detail => State is null
        ? $"Start {Game.Title} again. It has no save state to carry on from."
        : $"Carry on with {Game.Title} from its {(State.IsAuto ? "automatic save" : "save in slot " + State.Slot)} of {State.SavedAt:d MMM, HH:mm}.";
}

/// <summary>
/// "Continue where I left off": the game played last, from its newest save state. Things that are read,
/// listened to or watched don't count, nor a store game that is no longer on this PC.
/// </summary>
public static class ContinuePlaying
{
    public static ContinueOffer? Find(LibraryDatabase db, Func<GameRecord, IReadOnlyList<SaveState>> states)
    {
        var recent = db.QueryGames(new GameQuery(Section: LibrarySection.RecentlyPlayed, Limit: 10, Installed: true));
        var game = recent.Where(g => g.LastPlayed is not null && PlatformCatalog.Find(g.PlatformId) is { IsReading: false })
            .OrderByDescending(g => g.LastPlayed, StringComparer.Ordinal).FirstOrDefault();
        if (game is null)
            return null;
        return new ContinueOffer(game, states(game).OrderByDescending(s => s.SavedAt).FirstOrDefault());
    }
}

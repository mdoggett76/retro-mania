using System.Globalization;
using RetroMania.Core.Data;
using RetroMania.Core.Metadata;

namespace RetroMania.Core.Achievements;

/// <summary>What the matcher found for a game.</summary>
public sealed record RaMatchResult(int GameId, bool ByFile);

/// <summary>
/// Finds a library game on RetroAchievements: by the file's fingerprint where the machine allows it, otherwise
/// (or when the fingerprint isn't known) by name. The answer is kept with the game, and a "none" is looked at
/// again when RetroAchievements' list for the machine is next downloaded.
/// </summary>
public sealed class RaMatcher(LibraryDatabase db, RaClient client)
{
    public async Task<RaMatchResult?> MatchAsync(GameRecord game, IReadOnlyList<string> files, string key, CancellationToken ct)
    {
        if (RaConsoles.Id(game.PlatformId) is not { } consoleId)
            return null;
        var list = await client.GameListAsync(consoleId, key, ct).ConfigureAwait(false);
        var listStamp = "none:" + (client.ListDate(consoleId) ?? DateTime.UtcNow).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        if (game.RaGameId is > 0 and var known)
            return new RaMatchResult((int)known, game.RaMatch == "file");
        if (game.RaGameId == 0 && game.RaMatch == listStamp)
            return null;

        var found = Find(game, files, list);
        db.SetRaMatch(game.Id, found?.GameId ?? 0, found is null ? listStamp : found.ByFile ? "file" : "name");
        return found;
    }

    /// <summary>Matches against a system's list: the file's fingerprint first, then the title.</summary>
    internal static RaMatchResult? Find(GameRecord game, IReadOnlyList<string> files, IReadOnlyList<RaListedGame> list)
    {
        if (files.Count > 0 && RaHash.Compute(game.PlatformId, files[0]) is { } hash)
        {
            var byHash = list.FirstOrDefault(g => g.Hashes.Contains(hash, StringComparer.Ordinal));
            if (byHash is not null)
                return new RaMatchResult(byHash.Id, true);
        }
        // Hacks, homebrew and test kits have their own entries marked with tildes; only real games match by name.
        var wanted = TitleMatch.Key(game.Title);
        if (wanted.Length == 0)
            return null;
        var named = list.Where(g => !g.Title.StartsWith('~') && TitleMatch.Key(g.Title) == wanted).ToList();
        return named.Count == 1 ? new RaMatchResult(named[0].Id, false) : null;
    }
}

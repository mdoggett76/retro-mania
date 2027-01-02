using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mania.Common.Ai;
using Mania.Common.Ai.Pages;
using Mania.Common.Ai.Skills;
using Mania.Common.Suite;
using RetroMania.Core.Ai;
using RetroMania.Core.Companion;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;
using RetroMania.Core.Themes;

namespace RetroMania.App.ViewModels;

/// <summary>What the AI Skills page, which the Mania programs share, needs from Retro Mania.</summary>
public partial class SettingsViewModel
{
    public SkillsHost SkillsHost() => new(AiSetup.Program, SharedFolder.Default, new SkillsLook("label", "hint", "card", "primary", "outline", "link"),
        new Dictionary<string, string> { [AiSetup.Program] = "Retro Mania", ["theme-mania"] = "Theme Mania", ["system-mania"] = "System Mania" })
    {
        Choices = skill => skill.Id is SkillLibrary.RetroSupport or SkillLibrary.GameCompanion
            ? [.. PlatformCatalog.All.Where(p => !p.IsReading && !p.IsStore).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new SkillChoice(GameDoctor.MachineChoice(p.Id), p.Name + " games"))]
            : [],
        TryHint = TryHint,
        Settings = skill => skill.Id == SkillLibrary.RetroSupport ? SettingsSources() : [],
        Try = TrySkillAsync,
    };

    /// <summary>The emulators on this PC to which a setting can be added.</summary>
    private IReadOnlyList<SettingsSource> SettingsSources()
    {
        static SettingsSource Source(string part, string name, Func<IReadOnlyList<EmulatorSetting>> find, Func<SkillSetting, string?>? check = null) => new(part, name,
            () => Said(() => (IReadOnlyList<FoundSetting>)[.. find().Select(s => new FoundSetting(s.Key, s.Now, s.File, s.Section, s.Meaning))]),
            setting => Said(() => SettingFinder.Problem(setting, find(), name) ?? check?.Invoke(setting)));
        static T Said<T>(Func<T> work)
        {
            try
            {
                return work();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SettingsException(e.Message, e);
            }
        }
        var sources = new List<SettingsSource>();
        if (_services.RetroArch is { } ra)
            sources.Add(Source("retroarch-settings", "RetroArch", () => SettingFinder.InRetroArch(ra)));
        if (_services.Mame is { IsInstalled: true } mame)
            sources.Add(Source("mame-settings", "MAME", () => SettingFinder.InMame(mame), setting => SettingFinder.MameProblem(mame, setting)));
        foreach (var emulator in EmulatorSettings.All)
        {
            if (_services.Launcher.InstallFolderOf(emulator.Kind) is { } folder)
                sources.Add(Source(emulator.SkillPart + "-settings", emulator.Name, () => SettingFinder.In(emulator, folder)));
        }
        return sources;
    }

    private string TryHint(AiSkill skill) => (skill.Id, skill.WorkToTry) switch
    {
        (SkillLibrary.RetroSupport, _) => LastPlayed() is { } game
            ? $"A problem, such as \"the picture is blurry\". It is tried on {game.Title}, the game you played last." : PlayFirst,
        (SkillLibrary.GameCompanion, _) => LastSaved() is { } saved
            ? $"A question, such as \"where do I go now?\". It is tried on the picture from your newest save of {saved.Game.Title}." : SaveFirst,
        (SkillLibrary.LibraryAssistant, "work-list") => "A list to make, such as \"wild west games\". It isn't saved.",
        (SkillLibrary.LibraryAssistant, "work-check") => $"A list, such as \"wild west games\". It is made, and its first {TryGames} games are checked. It isn't saved.",
        (SkillLibrary.LibraryAssistant, "work-journey") => "A journey to plan, such as \"how platform games grew up\". It isn't saved.",
        (SkillLibrary.LibraryAssistant, _) => "A question, such as \"which racing games haven't I played?\"",
        (SkillLibrary.GameDetails, "work-cover") => "The name of a game in your library. You see what the picture service would be asked for; no picture is made.",
        (SkillLibrary.GameDetails, "work-research") => "The name of a game in your library, to look up on the web.",
        (SkillLibrary.GameDetails, _) => "The name of a game in your library that has a description. It is written again from that.",
        _ => "A look, such as \"a calm forest theme\". It is tried on the theme in use.",
    };

    private const int TryGames = 40;
    private const string PlayFirst = "Play a game first: a problem is tried on the last one played.";
    private const string SaveFirst = "Save a state while you play a game first: a question is tried on the picture saved with it.";

    /// <summary>The newest save that has a picture, of the games played lately.</summary>
    private (GameRecord Game, string Picture)? LastSaved()
    {
        foreach (var game in _services.Db.GetRecentlyPlayed(20))
        {
            if (_services.Launcher.GetSaveStates(game).Where(s => s.ScreenshotPath is not null).MaxBy(s => s.SavedAt) is { } newest)
                return (game, newest.ScreenshotPath!);
        }
        return null;
    }

    private GameRecord? LastPlayed() => _services.Db.GetRecentlyPlayed(20).FirstOrDefault(g => PlatformCatalog.Find(g.PlatformId) is { IsReading: false, IsStore: false });

    private async Task<string> TrySkillAsync(AiSkill skill, string request, CancellationToken ct)
    {
        var ai = _services.AiJson();
        if (skill.Id == SkillLibrary.ThemeDesigner)
        {
            AiUsage.Begin(AiUsage.Themes);
            var theme = RetroMania.App.Services.ThemeService.Current;
            var json = await Task.Run(() => ai.AskAsync(ThemeDesignPrompt.System(theme, false, [], skill), request, "theme_design", ThemeDesignPrompt.Schema, ct), ct);
            try
            {
                return ThemeDesignPrompt.InWords(ThemeDesignPrompt.Parse(json));
            }
            catch (ThemeDesignException e)
            {
                throw new AiChatException(e.Message, e);
            }
        }
        if (skill.Id == SkillLibrary.LibraryAssistant)
            return await TryLibraryAsync(ai, skill, request, ct);
        if (skill.Id == SkillLibrary.GameDetails)
            return await TryDetailsAsync(ai, skill, request, ct);
        if (skill.Id == SkillLibrary.GameCompanion)
        {
            if (LastSaved() is not { } saved)
                throw new AiChatException(SaveFirst);
            var png = await Task.Run(() => ScreenHelp.Prepare(saved.Picture), ct) ?? throw new AiChatException("The picture of your newest save couldn't be read.");
            return await Task.Run(() => ScreenHelp.AskAsync(ai, saved.Game.Title, PlatformCatalog.Get(saved.Game.PlatformId).Name, request, png, ct,
                saved.Game.PlatformId, skill), ct);
        }
        if (LastPlayed() is not { } game)
            throw new AiChatException(PlayFirst);
        AiUsage.Begin(AiUsage.Assistant);
        var target = _services.Launcher.Target(game);
        var missing = _services.Launcher.MissingBios?.Invoke(target.Platform.Id) ?? [];
        var plan = await Task.Run(async () => await GameDoctor.AskAsync(ai, target, target.IsRetroArch ? _services.RetroArch : null, _services.Tweaks,
            PcInfo.Now(), missing, request, [], ct, skill), ct);
        return string.Join("\n", [plan.Reply, .. plan.Changes.Select(c => "Would change: " + c.Text), .. plan.Steps.Select(s => "For you to do: " + s)]);
    }

    /// <summary>Tries the Library Assistant on the work the addition is for. Nothing is saved.</summary>
    private async Task<string> TryLibraryAsync(IAiJson ai, AiSkill skill, string request, CancellationToken ct)
    {
        static string Names(IEnumerable<GameRecord> games) => string.Concat(games.Take(12).Select(g => $"\n- {g.Title} ({PlatformCatalog.Find(g.PlatformId)?.Name ?? g.PlatformId})"));
        var db = _services.Db;
        var context = _services.ListContext() with { Skill = skill };
        try
        {
            if (skill.WorkToTry == "work-journey")
            {
                AiUsage.Begin(AiUsage.Journeys);
                var draft = await Task.Run(() => JourneyPlanner.PlanAsync(ai, db, request, context, null, ct), ct);
                return string.Join("\n", [draft.Name, draft.Intro, .. draft.Stops.Select((s, i) => $"{i + 1}. {s.Game.Title}: {s.Note}")]);
            }
            if (skill.WorkToTry is "work-list" or "work-check")
            {
                AiUsage.Begin(AiUsage.Lists);
                var rules = await Task.Run(() => _services.ListWriter().WriteAsync(request, context, ct), ct);
                if (skill.WorkToTry == "work-check")
                {
                    var result = await Task.Run(() => ListReview.RunAsync(ai, db, request, rules, null, ct, skill, TryGames), ct);
                    return $"Games checked: {result.Looked}\n" + (result.TakenOut == 0 ? "None would be taken out."
                        : "Would be taken out:" + string.Concat(result.Rules.Dropped.Select(t => "\n- " + t)));
                }
                var query = new GameQuery(Rules: rules, Limit: 12);
                var (count, games) = await Task.Run(() => (db.CountGames(query), db.QueryGames(query)), ct);
                return $"{rules.Name}: {rules.Summary}\nGames found: {count:N0}{Names(games)}";
            }
            AiUsage.Begin(AiUsage.Assistant);
            var answer = await Task.Run(() => LibraryAsk.AskAsync(ai, db, request, context, [], ct), ct);
            return answer.Problem is null ? answer.Text + Names(answer.Games) : "This would be passed to Retro Support, as a problem with a game.";
        }
        catch (ListWriterException e)
        {
            throw new AiChatException(e.Message, e);
        }
    }

    /// <summary>Tries Game Details on a game in the library. Nothing is saved, and no picture is made.</summary>
    private async Task<string> TryDetailsAsync(IAiJson ai, AiSkill skill, string request, CancellationToken ct)
    {
        var found = await Task.Run(() => LibraryAsk.FindNamed(_services.Db, request), ct);
        if (found.Count == 0)
            throw new AiChatException("No game of that name is in your library.");
        var game = found.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g.Description)) ?? found[0];
        var machine = PlatformCatalog.Find(game.PlatformId)?.Name ?? game.PlatformId;
        if (skill.WorkToTry == "work-cover")
            return OpenAiAssist.CoverPrompt(game.Title, machine, game.Year, game.Genre, game.Description, skill);
        if (skill.WorkToTry == "work-research")
        {
            AiUsage.Begin(AiUsage.WebSearch);
            var web = _services.Researcher(skill) ?? throw new AiChatException("The AI chosen for game info can't search the web. Claude and OpenAI can.");
            return await Task.Run(() => web.ResearchAsync(game.Title, machine, game.Year, ct), ct) ?? "It found nothing it could be sure was about this game.";
        }
        if (string.IsNullOrWhiteSpace(game.Description))
            throw new AiChatException($"{game.Title} has no description to write again. Try another game.");
        AiUsage.Begin(AiUsage.Descriptions);
        return await Task.Run(() => new SplitAssist(ai, null, skill: skill).TidyAsync(game.Title, machine, game.Description, ct), ct)
            ?? "It wrote nothing: it found too little about this game in the text.";
    }
}

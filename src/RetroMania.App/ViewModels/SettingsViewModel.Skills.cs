using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mania.Common.Ai;
using Mania.Common.Ai.Pages;
using Mania.Common.Ai.Skills;
using Mania.Common.Suite;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Platforms;
using RetroMania.Core.Themes;

namespace RetroMania.App.ViewModels;

/// <summary>What the AI Skills page, which the Mania programs share, needs from Retro Mania.</summary>
public partial class SettingsViewModel
{
    public SkillsHost SkillsHost() => new(AiSetup.Program, SharedFolder.Default, new SkillsLook("label", "hint", "card", "primary", "outline", "link"),
        new Dictionary<string, string> { [AiSetup.Program] = "Retro Mania", ["theme-mania"] = "Theme Mania", ["system-mania"] = "System Mania" })
    {
        Choices = skill => skill.Id == SkillLibrary.RetroSupport
            ? [.. PlatformCatalog.All.Where(p => !p.IsReading && !p.IsStore).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => new SkillChoice(GameDoctor.MachineChoice(p.Id), p.Name + " games"))]
            : [],
        TryHint = skill => skill.Id == SkillLibrary.RetroSupport
            ? LastPlayed() is { } game ? $"A problem, such as \"the picture is blurry\". It is tried on {game.Title}, the game you played last." : "Play a game first: a problem is tried on the last one played."
            : "A look, such as \"a calm forest theme\". It is tried on the theme in use.",
        Try = TrySkillAsync,
    };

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
        if (LastPlayed() is not { } game)
            throw new AiChatException("Play a game first: a problem is tried on the last one played.");
        AiUsage.Begin(AiUsage.Assistant);
        var target = _services.Launcher.Target(game);
        var missing = _services.Launcher.MissingBios?.Invoke(target.Platform.Id) ?? [];
        var plan = await Task.Run(async () => await GameDoctor.AskAsync(ai, target, target.IsRetroArch ? _services.RetroArch : null, _services.Tweaks,
            PcInfo.Now(), missing, request, [], ct, skill), ct);
        return string.Join("\n", [plan.Reply, .. plan.Changes.Select(c => "Would change: " + c.Text), .. plan.Steps.Select(s => "For you to do: " + s)]);
    }
}

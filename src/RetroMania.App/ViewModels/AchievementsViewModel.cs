using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.Core.Achievements;

namespace RetroMania.App.ViewModels;

/// <summary>A fact about the game from RetroAchievements, such as its developer.</summary>
public sealed record RaFact(string Label, string Value);

/// <summary>One achievement in the list.</summary>
public sealed partial class AchievementRowViewModel : ObservableObject
{
    public AchievementRowViewModel(RaAchievement a, int players)
    {
        Achievement = a;
        IsEarned = a.Earned is not null || a.EarnedHardcore is not null;
        var when = a.EarnedHardcore ?? a.Earned;
        EarnedText = when is { } d
            ? "Earned " + d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) + (a.EarnedHardcore is not null ? " in hardcore" : "")
            : "Not earned yet";
        PointsText = a.Points == 1 ? "1 point" : $"{a.Points} points";
        RarityText = players > 0
            ? string.Format(CultureInfo.CurrentCulture, "{0:0.#}% of players have it", 100.0 * a.NumAwarded / players)
            : "";
        Type = a.Type switch
        {
            "progression" => "Progress",
            "win_condition" => "Beats the game",
            "missable" => "Missable",
            _ => "",
        };
    }

    public RaAchievement Achievement { get; }
    public string Title => Achievement.Title;
    public string Description => Achievement.Description;
    public bool IsEarned { get; }

    /// <summary>Achievements still to earn are dimmed.</summary>
    public double Fade => IsEarned ? 1 : 0.6;
    public string EarnedText { get; }
    public string PointsText { get; }
    public string RarityText { get; }
    public string Type { get; }
    public bool HasType => Type.Length > 0;
    public string BadgeUrl => RaClient.BadgeUrl(Achievement.BadgeName, IsEarned);

    [ObservableProperty]
    public partial Bitmap? Badge { get; set; }
}

/// <summary>The RetroAchievements box for the selected game: its extra details, the set, and the user's progress.</summary>
public sealed partial class AchievementsViewModel : ObservableObject
{
    private readonly RaClient _client;

    public AchievementsViewModel(RaGameInfo info, bool matchedByFile, bool fileHashed, RaClient client)
    {
        _client = client;
        Info = info;
        SetLine = string.Format(CultureInfo.CurrentCulture, "{0:N0} achievements · {1:N0} points", info.Achievements.Count, info.TotalPoints);
        var facts = new List<RaFact>();
        if (info.Players > 0)
            facts.Add(new RaFact("PLAYERS", info.Players.ToString("N0", CultureInfo.CurrentCulture)));
        if (info.Released is { } released)
            facts.Add(new RaFact("RELEASED", ReleasedText(released)));
        if (info.Developer is { } dev)
            facts.Add(new RaFact("DEVELOPER", dev));
        if (info.Publisher is { } pub)
            facts.Add(new RaFact("PUBLISHER", pub));
        if (info.Genre is { } genre)
            facts.Add(new RaFact("GENRE", genre));
        Facts = facts;

        var earned = info.Achievements.Count(a => a.Earned is not null || a.EarnedHardcore is not null);
        Earned = earned;
        Percent = info.Achievements.Count == 0 ? 0 : 100.0 * earned / info.Achievements.Count;
        ProgressText = earned == 0
            ? "You haven't earned any of these yet."
            : string.Format(CultureInfo.CurrentCulture, "You have {0:N0} of {1:N0} ({2:0}%), {3:N0} of {4:N0} points.",
                earned, info.Achievements.Count, Percent, info.EarnedPoints, info.TotalPoints);
        AwardText = info.HighestAwardKind switch
        {
            "mastered" => "Mastered",
            "completed" => "Completed",
            "beaten-hardcore" => "Beaten in hardcore",
            "beaten-softcore" => "Beaten",
            _ => "",
        };
        MatchNote = matchedByFile
            ? "Your copy of the game is one RetroAchievements supports."
            : fileHashed
                ? "Found by name. Your copy isn't one of the versions RetroAchievements lists, so achievements may not unlock with it."
                : "Found by name. RetroArch checks the disc itself when the game starts.";
        Rows = new ObservableCollection<AchievementRowViewModel>(info.Achievements.Select(a => new AchievementRowViewModel(a, info.Players)));
    }

    public RaGameInfo Info { get; }
    public string Title => Info.Title;
    public string SetLine { get; }
    public IReadOnlyList<RaFact> Facts { get; }
    public int Earned { get; }
    public double Percent { get; }
    public string ProgressText { get; }
    public string AwardText { get; }
    public bool HasAward => AwardText.Length > 0;
    public string MatchNote { get; }
    public ObservableCollection<AchievementRowViewModel> Rows { get; }
    public bool HasAchievements => Rows.Count > 0;

    [ObservableProperty]
    public partial Bitmap? Icon { get; set; }

    [RelayCommand]
    private void OpenPage() => Process.Start(new ProcessStartInfo(Info.PageUrl) { UseShellExecute = true });

    /// <summary>Fetches the game's icon and the badges, a few at a time, keeping each on disk.</summary>
    public async Task LoadPicturesAsync(CancellationToken ct)
    {
        if (Info.ImageIcon is { } icon && await _client.CachedImageAsync(RaClient.ImageUrl(icon), ct) is { } iconFile)
            Dispatcher.UIThread.Post(() => Icon = Open(iconFile, 96));
        using var slots = new SemaphoreSlim(4);
        await Task.WhenAll(Rows.Select(async row =>
        {
            await slots.WaitAsync(ct);
            try
            {
                if (await _client.CachedImageAsync(row.BadgeUrl, ct) is { } file)
                    Dispatcher.UIThread.Post(() => row.Badge = Open(file, 64));
            }
            finally
            {
                slots.Release();
            }
        }));
    }

    private static Bitmap? Open(string file, int width)
    {
        try
        {
            using var fs = File.OpenRead(file);
            return Bitmap.DecodeToWidth(fs, width);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"1992-06-23 00:00:00" or "1992-06-23" as a date the user reads; anything else as it is.</summary>
    internal static string ReleasedText(string released) =>
        DateTime.TryParse(released, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)
            : released;

    /// <summary>The year in a release date, if there is one.</summary>
    internal static int? Year(string? released) =>
        released is not null && System.Text.RegularExpressions.Regex.Match(released, @"\b(19[5-9]\d|20\d\d)\b") is { Success: true } m
            ? int.Parse(m.Value, CultureInfo.InvariantCulture)
            : null;
}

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
        Title = a.Title;
        Description = a.Description;
        IsEarned = a.Earned is not null || a.EarnedHardcore is not null;
        BadgeUrl = RaClient.BadgeUrl(a.BadgeName, IsEarned);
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

    /// <summary>One of a Steam game's achievements. Steam has no points; a hidden one keeps its secret until earned.</summary>
    public AchievementRowViewModel(RetroMania.Core.Stores.SteamAchievement a)
    {
        IsEarned = a.Earned;
        Title = a.Title;
        Description = a.Description.Length > 0 ? a.Description : a.Hidden && !a.Earned ? "Hidden until you earn it." : "";
        EarnedText = !a.Earned ? "Not earned yet"
            : a.EarnedOn is { } d ? "Earned " + d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "Earned";
        PointsText = "";
        RarityText = a.Percent is { } p ? string.Format(CultureInfo.CurrentCulture, "{0:0.#}% of players have it", p) : "";
        Type = "";
        BadgeUrl = (a.Earned ? a.Icon : a.IconGray ?? a.Icon) ?? "";
    }

    public string Title { get; }
    public string Description { get; }
    public bool IsEarned { get; }

    /// <summary>Achievements still to earn are dimmed.</summary>
    public double Fade => IsEarned ? 1 : 0.6;
    public string EarnedText { get; }
    public string PointsText { get; }
    public string RarityText { get; }
    public string Type { get; }
    public bool HasType => Type.Length > 0;
    public string BadgeUrl { get; }

    [ObservableProperty]
    public partial Bitmap? Badge { get; set; }
}

/// <summary>A news item for the game: its title, when it was posted, and a link to read it.</summary>
public sealed partial class NewsRowViewModel(RetroMania.Core.Stores.SteamNews news)
{
    public string Title => news.Title;

    public string When => string.Join(" · ", new[] { news.Date?.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture), news.Feed }
        .Where(s => !string.IsNullOrWhiteSpace(s)));

    [RelayCommand]
    private void Open() => Process.Start(new ProcessStartInfo(news.Url) { UseShellExecute = true })?.Dispose();
}

/// <summary>The RetroAchievements box for the selected game: its extra details, the set, and the user's progress.</summary>
public sealed partial class AchievementsViewModel : ObservableObject
{
    private readonly RaClient _client;
    private readonly string? _iconUrl;

    public AchievementsViewModel(RaGameInfo info, bool matchedByFile, bool fileHashed, RaClient client)
    {
        _client = client;
        Info = info;
        Title = info.Title;
        PageUrl = info.PageUrl;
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

    /// <summary>
    /// The same box for a Steam game: its achievements with what the account has earned, and Steam's latest
    /// news for it. Either part may be missing: a game with no achievements, or no Web API key to ask with.
    /// </summary>
    public AchievementsViewModel(string title, string appId, RetroMania.Core.Stores.SteamAchievements? set,
        IReadOnlyList<RetroMania.Core.Stores.SteamNews> news, string? note, RaClient pictures)
    {
        _client = pictures;
        Title = title;
        Source = "STEAM";
        PageUrl = $"https://steamcommunity.com/stats/{Uri.EscapeDataString(appId)}/achievements";
        OpenPageText = "Open on Steam";
        _iconUrl = RetroMania.Core.Stores.SteamStore.ArtworkUrls(appId)["boxfront"];
        Facts = [];
        var all = set?.Achievements ?? [];
        var earned = all.Count(a => a.Earned);
        Earned = earned;
        Percent = all.Count == 0 ? 0 : 100.0 * earned / all.Count;
        SetLine = all.Count == 0 ? "" : string.Format(CultureInfo.CurrentCulture, all.Count == 1 ? "{0:N0} achievement" : "{0:N0} achievements", all.Count);
        ProgressText = set is { ProgressKnown: false }
            ? "Steam wouldn't say what you have earned. In Steam, set Profile > Edit Profile > Privacy Settings > Game details to Public."
            : earned == 0 ? "You haven't earned any of these yet."
            : string.Format(CultureInfo.CurrentCulture, "You have {0:N0} of {1:N0} ({2:0}%).", earned, all.Count, Percent);
        AwardText = all.Count > 0 && earned == all.Count ? "Completed" : "";
        MatchNote = note ?? "From your Steam account.";
        EmptyText = note is not null ? "" : "This game has no achievements.";
        // Earned first, then the ones most players have.
        Rows = new ObservableCollection<AchievementRowViewModel>(all
            .OrderByDescending(a => a.Earned).ThenByDescending(a => a.Percent ?? 0).Select(a => new AchievementRowViewModel(a)));
        News = news.Select(n => new NewsRowViewModel(n)).ToList();
    }

    /// <summary>The game's page on RetroAchievements; null for a Steam game.</summary>
    public RaGameInfo? Info { get; }
    public string Title { get; }

    /// <summary>Where the achievements are from, as the small heading over the game's name.</summary>
    public string Source { get; } = "RETROACHIEVEMENTS";
    public string PageUrl { get; }
    public string OpenPageText { get; } = "Open on RetroAchievements";

    /// <summary>What to say when there are no achievements to list.</summary>
    public string EmptyText { get; } = "This game has no achievements yet.";
    public bool ShowEmptyText => !HasAchievements && EmptyText.Length > 0;
    public bool HasSetLine => SetLine.Length > 0;

    /// <summary>Steam's latest news for the game.</summary>
    public IReadOnlyList<NewsRowViewModel> News { get; } = [];
    public bool HasNews => News.Count > 0;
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
    private void OpenPage() => Process.Start(new ProcessStartInfo(PageUrl) { UseShellExecute = true })?.Dispose();

    /// <summary>Fetches the game's icon and the badges, a few at a time, keeping each on disk.</summary>
    public async Task LoadPicturesAsync(CancellationToken ct)
    {
        var iconUrl = Info?.ImageIcon is { } icon ? RaClient.ImageUrl(icon) : _iconUrl;
        if (iconUrl is not null && await _client.CachedImageAsync(iconUrl, ct) is { } iconFile)
            Dispatcher.UIThread.Post(() => Icon = Open(iconFile, 96));
        using var slots = new SemaphoreSlim(4);
        await Task.WhenAll(Rows.Select(async row =>
        {
            await slots.WaitAsync(ct);
            try
            {
                if (row.BadgeUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && await _client.CachedImageAsync(row.BadgeUrl, ct) is { } file)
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

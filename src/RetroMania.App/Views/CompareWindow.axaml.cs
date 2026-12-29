using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.App.Views;

/// <summary>
/// Version Compare: every version of one game in the library, side by side, one column for each machine, with its
/// box, a screenshot, its facts and how much it has been played. A column's button goes to that version.
/// </summary>
public partial class CompareWindow : Window
{
    /// <summary>The version the user chose to go to, if any.</summary>
    public GameRecord? Chosen { get; private set; }

    public CompareWindow()
    {
        InitializeComponent();
    }

    public CompareWindow(AppServices services, GameRecord game, IReadOnlyList<GameRecord> others) : this()
    {
        var versions = new[] { game }.Concat(others).ToList();
        Heading.Text = game.Title;
        Intro.Text = $"You have this game on {versions.Count} machines. Rows where the versions differ are shaded, and what differs from the version showing now is in colour.";

        Table.ColumnDefinitions.Add(new ColumnDefinition(150, GridUnitType.Pixel));
        foreach (var _ in versions)
            Table.ColumnDefinitions.Add(new ColumnDefinition(250, GridUnitType.Pixel));

        var row = 0;
        // Machine names across the top.
        AddRow(row++, null, versions.Select(v => (Control)new TextBlock
        {
            Text = PlatformCatalog.Find(v.PlatformId)?.Name ?? v.PlatformId,
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            [!TextBlock.ForegroundProperty] = this.GetResourceObservable(v.Id == game.Id ? "MagentaBrush" : "CyanBrush").ToBinding(),
        }).ToList());

        var media = versions.Select(v => services.Db.GetMedia(v.Id)).ToList();
        AddRow(row++, "Box", media.Select(m => Picture(services, m, 210, MediaType.BoxFront)).ToList());
        AddRow(row++, "In play", media.Select(m => Picture(services, m, 150, MediaType.Snap, MediaType.Title)).ToList());

        Facts(ref row, "Machine released", versions.Select(v => v.PlatformId != "arcade" && PlatformCatalog.Find(v.PlatformId)?.Year is > 0 and var y ? y.ToString(CultureInfo.InvariantCulture) : null));
        Facts(ref row, "Game released", versions.Select(v => v.Year?.ToString(CultureInfo.InvariantCulture)));
        Facts(ref row, "Publisher", versions.Select(v => v.Publisher));
        Facts(ref row, "Developer", versions.Select(v => v.Developer));
        Facts(ref row, "Genre", versions.Select(v => v.Genre));
        Facts(ref row, "Players", versions.Select(v => v.Players is > 0 and var p ? p == 1 ? "1" : $"1 to {p}" : null));
        Facts(ref row, "Rating", versions.Select(v => v.Rating is > 0 and var r ? $"{r} out of 100" : null));
        Facts(ref row, "Region", versions.Select(v => v.Region));
        Facts(ref row, "Chipset", versions.Select(v => v.Chipset));
        Facts(ref row, "Files", versions.Select(v => FilesText(services.Db.GetFiles(v.Id))));
        Facts(ref row, "You played", versions.Select(v => v.PlaySeconds > 0 ? AppServices.FormatPlayTime(v.PlaySeconds) : "Not yet"));
        Facts(ref row, "Last played", versions.Select(v =>
            DateTime.TryParse(v.LastPlayed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
                ? when.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : null));
        Facts(ref row, "Favourite", versions.Select(v => v.IsFavourite ? "Yes" : null));

        AddRow(row, null, versions.Select(v =>
        {
            var go = new Button
            {
                Content = v.Id == game.Id ? "Showing now" : "Go to this version",
                IsEnabled = v.Id != game.Id,
                Classes = { v.Id == game.Id ? "outline" : "primary" },
            };
            Avalonia.Automation.AutomationProperties.SetName(go, "Go to the " + (PlatformCatalog.Find(v.PlatformId)?.Name ?? v.PlatformId) + " version");
            go.Click += (_, _) =>
            {
                Chosen = v;
                Close();
            };
            return (Control)go;
        }).ToList());
    }

    private static string? FilesText(IReadOnlyList<GameFileRecord> files)
    {
        if (files.Count == 0)
            return null;
        var size = files.Sum(f => f.Size);
        var text = size >= 1L << 30 ? $"{size / (double)(1L << 30):0.#} GB" : size >= 1 << 20 ? $"{size / (double)(1 << 20):0.#} MB" : $"{Math.Max(1, size / 1024)} KB";
        return files.Count == 1 ? text : $"{files.Count} disks, {text}";
    }

    /// <summary>Adds a row of facts, left out when no version has one; coloured where the versions disagree.</summary>
    private void Facts(ref int row, string label, IEnumerable<string?> values)
    {
        var list = values.Select(v => string.IsNullOrWhiteSpace(v) ? null : v).ToList();
        if (list.All(v => v is null))
            return;
        var differs = list.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        // The first version is the one showing now: the others are marked where they say something else.
        var shown = list[0];
        AddRow(row++, label, list.Select(v =>
        {
            var other = differs && v is not null && !string.Equals(v, shown, StringComparison.OrdinalIgnoreCase);
            var text = new TextBlock { Text = v ?? "Not known", FontSize = 14, TextWrapping = TextWrapping.Wrap, FontWeight = other ? FontWeight.SemiBold : FontWeight.Normal };
            text[!TextBlock.ForegroundProperty] = this.GetResourceObservable(v is null ? "TextMutedBrush" : other ? "MagentaSoftBrush" : "TextPrimaryBrush").ToBinding();
            return (Control)text;
        }).ToList(), differs);
    }

    private void AddRow(int row, string? label, IReadOnlyList<Control> cells, bool differs = false)
    {
        Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if (differs)
        {
            // A band of the accent colour behind a row whose versions differ.
            var band = new Border { Opacity = 0.13, CornerRadius = new CornerRadius(4) };
            band[!Border.BackgroundProperty] = this.GetResourceObservable("MagentaBrush").ToBinding();
            Grid.SetRow(band, row);
            Grid.SetColumnSpan(band, cells.Count + 1);
            Table.Children.Add(band);
        }
        if (row > 0)
        {
            // A faint line above every row but the first.
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
            line[!Border.BackgroundProperty] = this.GetResourceObservable("PanelBorderBrush").ToBinding();
            Grid.SetRow(line, row);
            Grid.SetColumnSpan(line, cells.Count + 1);
            Table.Children.Add(line);
        }
        if (label is not null)
        {
            var name = new TextBlock { Text = label.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.4, Margin = new Thickness(8, 12, 12, 10) };
            name[!TextBlock.ForegroundProperty] = this.GetResourceObservable(differs ? "MagentaSoftBrush" : "TextLabelBrush").ToBinding();
            Grid.SetRow(name, row);
            Table.Children.Add(name);
        }
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = new Border { Child = cells[i], Padding = new Thickness(0, 10, 18, 10) };
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, i + 1);
            Table.Children.Add(cell);
        }
    }

    /// <summary>A version's picture of one of these kinds, or a line saying there is none.</summary>
    private Control Picture(AppServices services, IReadOnlyList<MediaRecord> media, int height, params string[] types)
    {
        foreach (var type in types)
        {
            if (media.FirstOrDefault(m => m.Type == type) is not { } found)
                continue;
            var path = Path.Combine(services.Paths.DataFolder, found.File);
            try
            {
                if (File.Exists(path))
                {
                    using var stream = File.OpenRead(path);
                    return new Image
                    {
                        Source = Bitmap.DecodeToHeight(stream, height * 2),
                        Height = height,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Left,
                    };
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                // A picture that can't be read is treated as missing.
            }
        }
        var none = new TextBlock { Text = "No picture", FontSize = 13 };
        none[!TextBlock.ForegroundProperty] = this.GetResourceObservable("TextMutedBrush").ToBinding();
        return none;
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

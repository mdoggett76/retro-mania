using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Themes;

namespace RetroMania.App.ViewModels;

/// <summary>One theme in the Themes list: its name, where it came from, and its five colours as a strip.</summary>
public partial class ThemeRowViewModel : ViewModelBase
{
    public ThemeRowViewModel(Theme theme, bool inUse)
    {
        Theme = theme;
        InUse = inUse;
        Refresh();
    }

    public Theme Theme { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<IBrush> Swatches { get; set; } = [];

    [ObservableProperty]
    public partial bool InUse { get; set; }

    public void Replace(Theme theme)
    {
        Theme = theme;
        Refresh();
    }

    private void Refresh()
    {
        Name = Theme.Name;
        Subtitle = Theme.BuiltIn ? "Built in" : string.IsNullOrWhiteSpace(Theme.Author) ? "Your theme" : $"By {Theme.Author}";
        var c = Theme.Colours;
        Swatches = new[] { c.Background, c.Panel, c.Text, c.Accent, c.Accent2 }
            .Select(hex => (IBrush)new SolidColorBrush(Color.Parse(hex)).ToImmutable()).ToList();
    }
}

/// <summary>One of a theme's five colours while it is being edited: picked from the colour picker or typed as a code.</summary>
public partial class ThemeColourField(string label, string hint) : ViewModelBase
{
    private bool _syncing;

    public string Label { get; } = label;
    public string Hint { get; } = hint;

    /// <summary>Raised when the colour has changed to another valid colour.</summary>
    public event Action? Changed;

    [ObservableProperty]
    public partial Color Colour { get; set; }

    /// <summary>The colour as typed, such as #1A2B3C. Ignored until it is a whole colour code.</summary>
    [ObservableProperty]
    public partial string Hex { get; set; } = "";

    public string Value => $"#{Colour.R:X2}{Colour.G:X2}{Colour.B:X2}";

    public void Set(string hex)
    {
        _syncing = true;
        Colour = Color.Parse(hex);
        Hex = Value;
        _syncing = false;
    }

    partial void OnColourChanged(Color value)
    {
        if (_syncing)
            return;
        _syncing = true;
        // Themes have no see-through colours.
        if (value.A != 255)
            Colour = new Color(255, value.R, value.G, value.B);
        Hex = Value;
        _syncing = false;
        Changed?.Invoke();
    }

    partial void OnHexChanged(string value)
    {
        if (_syncing || ThemePalette.Valid(value.Trim()) is not { } valid)
            return;
        _syncing = true;
        Colour = Color.Parse(valid);
        _syncing = false;
        Changed?.Invoke();
    }
}

/// <summary>A font a theme may use, shown in its own lettering.</summary>
public sealed record ThemeFontChoice(string Name, FontFamily Family)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Themes tab in Settings: the themes on this PC, which one is in use, making a new one from another,
/// and changing a theme's name, five colours and two fonts. Where the panes sit is changed in the theme editor.
/// </summary>
public partial class ThemesViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private Theme _saved = BuiltInThemes.NeonArcade();
    private Theme _draft = BuiltInThemes.NeonArcade();
    private bool _loading;

    public ThemesViewModel(AppServices services)
    {
        _services = services;
        Colours =
        [
            new ThemeColourField("Background", "Behind everything"),
            new ThemeColourField("Panels", "Boxes, cards and menus"),
            new ThemeColourField("Text", "Lighter and dimmer text is worked out from this"),
            new ThemeColourField("Main accent", "Buttons, the selected item, highlights"),
            new ThemeColourField("Second accent", "Headings in lists, links, the selected game"),
        ];
        foreach (var field in Colours)
            field.Changed += OnEdited;
        Fonts = ThemeFonts.Choices.Select(name => new ThemeFontChoice(name, ThemeService.Font(name))).ToList();
        var inUse = ThemeService.Current.Id;
        foreach (var theme in services.Themes.List())
            Themes.Add(new ThemeRowViewModel(theme, theme.Id == inUse));
        Selected = Themes.FirstOrDefault(t => t.InUse) ?? Themes[0];
        DefaultInUse = inUse == Theme.DefaultId;
    }

    /// <summary>Asks a yes or no question: title, heading, body, the yes button's words. Set by the window.</summary>
    public Func<string, string, string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>Asks where to save a theme file, given a suggested name. Set by the window.</summary>
    public Func<string, Task<string?>>? PickSaveFile { get; set; }

    /// <summary>Asks for a theme file to bring in. Set by the window.</summary>
    public Func<Task<string?>>? PickOpenFile { get; set; }

    public ObservableCollection<ThemeRowViewModel> Themes { get; } = [];

    public IReadOnlyList<ThemeColourField> Colours { get; }

    public IReadOnlyList<ThemeFontChoice> Fonts { get; }

    [ObservableProperty]
    public partial ThemeRowViewModel? Selected { get; set; }

    /// <summary>The selected theme with the changes made so far, for the preview picture.</summary>
    [ObservableProperty]
    public partial Theme? Preview { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Author { get; set; } = "";

    [ObservableProperty]
    public partial ThemeFontChoice? DisplayFont { get; set; }

    [ObservableProperty]
    public partial ThemeFontChoice? BodyFont { get; set; }

    /// <summary>The selected theme's name as it is being typed.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>False for a built-in theme, which can only be copied.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    public partial bool HasChanges { get; set; }

    [ObservableProperty]
    public partial bool CanUse { get; set; }

    [ObservableProperty]
    public partial string UseLabel { get; set; } = "Use this theme";

    [ObservableProperty]
    public partial bool DefaultInUse { get; set; }

    /// <summary>Text that would be hard to read with these colours, or empty.</summary>
    [ObservableProperty]
    public partial string Warning { get; set; } = "";

    /// <summary>Shown when changing a colour will replace the theme's hand-picked shades.</summary>
    [ObservableProperty]
    public partial string ShadesNote { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    partial void OnSelectedChanged(ThemeRowViewModel? oldValue, ThemeRowViewModel? newValue)
    {
        if (oldValue is not null && HasChanges && Themes.Contains(oldValue))
            _ = OfferToSaveAsync(oldValue, _draft.Clone());
        if (newValue is not null)
            Load(newValue.Theme);
    }

    partial void OnNameChanged(string value) => OnEdited();

    partial void OnAuthorChanged(string value) => OnEdited();

    partial void OnDisplayFontChanged(ThemeFontChoice? value) => OnEdited();

    partial void OnBodyFontChanged(ThemeFontChoice? value) => OnEdited();

    private void Load(Theme theme)
    {
        _loading = true;
        _saved = theme.Clone();
        _draft = theme.Clone();
        Name = theme.Name;
        Author = theme.Author;
        var c = theme.Colours;
        string[] values = [c.Background, c.Panel, c.Text, c.Accent, c.Accent2];
        for (var i = 0; i < Colours.Count; i++)
            Colours[i].Set(values[i]);
        DisplayFont = Fonts.FirstOrDefault(f => f.Name == theme.Fonts.Display) ?? Fonts[0];
        BodyFont = Fonts.FirstOrDefault(f => f.Name == theme.Fonts.Body) ?? Fonts[1];
        CanEdit = !theme.BuiltIn;
        _loading = false;
        Status = "";
        ShowDraft();
    }

    /// <summary>Takes the edited values into the draft theme and shows what it now looks like.</summary>
    private void OnEdited()
    {
        if (_loading || !CanEdit)
            return;
        _draft.Name = string.IsNullOrWhiteSpace(Name) ? _saved.Name : Name.Trim();
        _draft.Author = Author.Trim();
        var c = _draft.Colours;
        (c.Background, c.Panel, c.Text, c.Accent, c.Accent2) =
            (Colours[0].Value, Colours[1].Value, Colours[2].Value, Colours[3].Value, Colours[4].Value);
        // Hand-picked shades belong to the colours they were picked for: once one of the five changes,
        // every shade is worked out again from the five.
        c.Overrides = SameColours(c, _saved.Colours) ? new(_saved.Colours.Overrides, StringComparer.OrdinalIgnoreCase) : [];
        _draft.Fonts.Display = DisplayFont?.Name ?? _saved.Fonts.Display;
        _draft.Fonts.Body = BodyFont?.Name ?? _saved.Fonts.Body;
        ShowDraft();
    }

    private static bool SameColours(ThemeColours a, ThemeColours b) =>
        string.Equals(a.Background, b.Background, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Panel, b.Panel, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Text, b.Text, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Accent, b.Accent, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Accent2, b.Accent2, StringComparison.OrdinalIgnoreCase);

    private void ShowDraft()
    {
        HasChanges = CanEdit && (_draft.Name != _saved.Name || _draft.Author != _saved.Author
            || !SameColours(_draft.Colours, _saved.Colours)
            || _draft.Fonts.Display != _saved.Fonts.Display || _draft.Fonts.Body != _saved.Fonts.Body);
        Preview = _draft.Clone();
        Title = _draft.Name;
        var hard = ThemePalette.HardToReadText(_draft.Colours);
        Warning = hard.Count == 0 ? "" : "Hard to read with these colours: " + string.Join(", ", hard) + ".";
        ShadesNote = CanEdit && _saved.Colours.Overrides.Count > 0
            ? "This theme has some hand-picked shades. Changing any of the five colours replaces them with shades worked out from your colours."
            : "";
        var inUse = Selected?.InUse == true;
        CanUse = !inUse || HasChanges;
        UseLabel = inUse && !HasChanges ? "In use" : HasChanges ? "Save and use" : "Use this theme";
    }

    private async Task OfferToSaveAsync(ThemeRowViewModel row, Theme draft)
    {
        if (Confirm is null || !await Confirm("Themes", $"Save your changes to \"{row.Name}\"?",
                "You changed this theme and then picked another one.", "Save the changes"))
            return;
        Store(row, draft);
    }

    /// <summary>Writes a changed theme to disk, refreshes its row, and puts it on screen when it is the one in use.</summary>
    private bool Store(ThemeRowViewModel row, Theme theme)
    {
        try
        {
            var stored = _services.Themes.Save(theme.Clone());
            stored.Id = theme.Id;
            row.Replace(stored);
            if (row.InUse)
                _services.UseTheme(stored);
            return true;
        }
        catch (ThemeException e)
        {
            Status = e.Message;
            return false;
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (Selected is not { } row || !HasChanges || !Store(row, _draft))
            return;
        Load(row.Theme);
        Status = row.InUse ? "Saved. The theme is in use, so the change shows straight away." : "Saved.";
    }

    [RelayCommand]
    private void Undo()
    {
        if (Selected is { } row)
            Load(row.Theme);
    }

    [RelayCommand]
    private async Task Use()
    {
        if (Selected is not { } row)
            return;
        var hard = ThemePalette.HardToReadText(_draft.Colours);
        if (hard.Count > 0 && Confirm is not null && !await Confirm("Themes", "Some text will be hard to read",
                "With this theme's colours these are hard to read: " + string.Join(", ", hard)
                + ".\n\nIf the screen becomes unreadable, start Retro Mania with --default-theme to get the default theme back.",
                "Use it anyway"))
            return;
        if (HasChanges && !Store(row, _draft))
            return;
        _services.UseTheme(row.Theme);
        MarkInUse();
        Load(row.Theme);
        Status = $"\"{row.Name}\" is now in use.";
    }

    [RelayCommand]
    private void Copy()
    {
        if (Selected is not { } row)
            return;
        var name = $"{_draft.Name} copy";
        for (var n = 2; Themes.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{_draft.Name} copy {n}";
        try
        {
            // The copy takes the changes made so far; the theme it came from keeps them unsaved.
            var source = _draft.Clone();
            source.Id = row.Theme.Id;
            source.BuiltIn = row.Theme.BuiltIn;
            var copy = _services.Themes.Copy(source, name);
            var added = new ThemeRowViewModel(copy, false);
            Themes.Add(added);
            HasChanges = false;
            Selected = added;
            Status = $"Made \"{name}\". Give it a name and change its colours and fonts below.";
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Selected is not { } row || row.Theme.BuiltIn || Confirm is null)
            return;
        if (!await Confirm("Delete theme", $"Delete the theme \"{row.Name}\"?",
                "The theme and any pictures in it are deleted from this PC. This cannot be undone."
                + (row.InUse ? "\n\nIt is in use now, so Retro Mania goes back to the default theme." : ""),
                "Yes, delete it"))
            return;
        try
        {
            if (row.InUse)
                _services.UseTheme(BuiltInThemes.NeonArcade());
            _services.Themes.Delete(row.Theme.Id);
            HasChanges = false;
            Themes.Remove(row);
            MarkInUse();
            Selected = Themes.FirstOrDefault(t => t.InUse) ?? Themes[0];
            Status = $"Deleted \"{row.Name}\".";
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private async Task Export()
    {
        if (Selected is not { } row || PickSaveFile is null)
            return;
        if (HasChanges && !Store(row, _draft))
            return;
        if (await PickSaveFile(row.Name + ThemeStore.PackageExtension) is not { } file)
            return;
        try
        {
            _services.Themes.Export(row.Theme, file);
            Load(row.Theme);
            Status = $"Saved to {file}. Anyone with Retro Mania can bring it in with \"Import a theme\".";
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private async Task Import()
    {
        if (PickOpenFile is null || await PickOpenFile() is not { } file)
            return;
        try
        {
            var theme = _services.Themes.Import(file);
            var added = new ThemeRowViewModel(theme, false);
            Themes.Add(added);
            Selected = added;
            Status = $"Brought in \"{theme.Name}\". Press \"Use this theme\" to switch to it.";
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private void BackToDefault()
    {
        _services.UseTheme(BuiltInThemes.NeonArcade());
        MarkInUse();
        var row = Themes.First(t => t.Theme.Id == Theme.DefaultId);
        if (Selected == row)
            Load(row.Theme);
        else
            Selected = row;
        Status = "Back to the default theme.";
    }

    private void MarkInUse()
    {
        var inUse = ThemeService.Current.Id;
        foreach (var row in Themes)
            row.InUse = row.Theme.Id == inUse;
        DefaultInUse = inUse == Theme.DefaultId;
    }
}

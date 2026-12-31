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

    /// <summary>True for a theme that comes with Retro Mania: the list shows a padlock, since it can't be changed.</summary>
    [ObservableProperty]
    public partial bool Locked { get; set; }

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
        Subtitle = Theme.Group == ThemeManiaThemes.Group ? "Built in, from Theme Mania" : Theme.BuiltIn ? "Built in" : string.IsNullOrWhiteSpace(Theme.Author) ? "Your theme" : $"By {Theme.Author}";
        Locked = Theme.BuiltIn;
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
/// The Themes tab in Settings: the themes on this PC, which one is in use, and making, editing, exporting,
/// importing and deleting them. A theme is changed in the theme editor, which this tab opens.
/// </summary>
public partial class ThemesViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ThemesViewModel(AppServices services)
    {
        _services = services;
        var inUse = ThemeService.Current.Id;
        foreach (var theme in services.Themes.List())
            _all.Add(new ThemeRowViewModel(theme, theme.Id == inUse));
        Show(_all.FirstOrDefault(t => t.InUse) ?? _all[0]);
        DefaultInUse = inUse == Theme.DefaultId;
        FollowsSuite = services.FollowsSuiteTheme;
        var counts = services.Db.GetPlatformCounts().ToDictionary(c => c.PlatformId, c => c.Games);
        Machines = RetroMania.Core.Platforms.PlatformCatalog.All.Where(p => counts.GetValueOrDefault(p.Id) > 0)
            .Select(p => new MachineChoice(p.Id, p.Name)).ToList();
        SelectedMachine = Machines.FirstOrDefault();
        RefreshMachineThemes();
    }

    // ---------- A theme of its own for one machine ----------

    /// <summary>A machine or store with games, to give a theme of its own.</summary>
    public sealed record MachineChoice(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    public IReadOnlyList<MachineChoice> Machines { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MachineHasTheme))]
    public partial MachineChoice? SelectedMachine { get; set; }

    /// <summary>Which machines have a theme of their own, in words; empty when none has.</summary>
    [ObservableProperty]
    public partial string MachineThemes { get; set; } = "";

    public bool MachineHasTheme => SelectedMachine is { } m && _services.MachineThemeId(m.Id) is not null;

    private void RefreshMachineThemes()
    {
        var own = Machines.Select(m => (m.Name, Id: _services.MachineThemeId(m.Id))).Where(x => x.Id is not null)
            .Select(x => $"{x.Name}: {_all.FirstOrDefault(t => t.Theme.Id == x.Id)?.Name ?? "a theme that is no longer here"}").ToList();
        MachineThemes = own.Count == 0 ? "" : "Machines with a theme of their own: " + string.Join("; ", own) + ".";
        OnPropertyChanged(nameof(MachineHasTheme));
    }

    /// <summary>The picked machine wears the selected theme whenever its page is open; everything else keeps the main theme.</summary>
    [RelayCommand]
    private void UseForMachine()
    {
        if (Selected is not { } row || SelectedMachine is not { } machine)
            return;
        _services.SetMachineTheme(machine.Id, row.Theme.Id);
        RefreshMachineThemes();
        Status = $"\"{row.Name}\" is now the theme for {machine.Name}. It shows whenever {machine.Name} is open.";
    }

    [RelayCommand]
    private void ClearMachineTheme()
    {
        if (SelectedMachine is not { } machine)
            return;
        _services.SetMachineTheme(machine.Id, null);
        RefreshMachineThemes();
        Status = $"{machine.Name} uses the main theme again.";
    }

    /// <summary>Every theme on this PC, whichever tab it is listed on.</summary>
    private readonly List<ThemeRowViewModel> _all = [];

    /// <summary>True while the Theme Mania tab is showing; the Original tab shows otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OriginalTab))]
    public partial bool ThemeManiaTab { get; set; }

    public bool OriginalTab => !ThemeManiaTab;

    private static bool IsThemeMania(ThemeRowViewModel row) => row.Theme.Group == ThemeManiaThemes.Group;

    /// <summary>Lists one tab's themes and picks one of them: the one given, else the one in use, else the first.</summary>
    private void ShowTab(bool themeMania, ThemeRowViewModel? pick = null)
    {
        ThemeManiaTab = themeMania;
        var rows = _all.Where(r => IsThemeMania(r) == themeMania).ToList();
        if (!Themes.SequenceEqual(rows))
        {
            Themes.Clear();
            foreach (var row in rows)
                Themes.Add(row);
        }
        Selected = pick is not null && rows.Contains(pick) ? pick : rows.FirstOrDefault(t => t.InUse) ?? rows.FirstOrDefault();
    }

    /// <summary>Shows a theme, on whichever tab it is listed.</summary>
    private void Show(ThemeRowViewModel row) => ShowTab(IsThemeMania(row), row);

    [RelayCommand]
    private void ShowOriginal() => ShowTab(false, OriginalTab ? Selected : null);

    [RelayCommand]
    private void ShowThemeMania() => ShowTab(true, ThemeManiaTab ? Selected : null);

    /// <summary>Asks a yes or no question: title, heading, body, the yes button's words. Set by the window.</summary>
    public Func<string, string, string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>Asks where to save a theme file, given a suggested name. Set by the window.</summary>
    public Func<string, Task<string?>>? PickSaveFile { get; set; }

    /// <summary>Asks for a theme file to bring in. Set by the window.</summary>
    public Func<Task<string?>>? PickOpenFile { get; set; }

    /// <summary>
    /// Asks what a new theme is called and which theme it starts from (null for a blank canvas), given the
    /// themes there are and the one to offer first. Null when the user cancelled. Set by the window.
    /// </summary>
    public Func<IReadOnlyList<Theme>, Theme?, Task<(string Name, Theme? Source)?>>? AskNewTheme { get; set; }

    /// <summary>Opens the theme editor on a theme; the flag says it was only just made. Set by the window.</summary>
    public Action<Theme, bool>? OpenEditor { get; set; }

    /// <summary>The themes on the tab that is showing.</summary>
    public ObservableCollection<ThemeRowViewModel> Themes { get; } = [];

    [ObservableProperty]
    public partial ThemeRowViewModel? Selected { get; set; }

    /// <summary>The selected theme, for the preview picture.</summary>
    [ObservableProperty]
    public partial Theme? Preview { get; set; }

    /// <summary>The selected theme's name.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>False for a built-in theme, which can't be changed or deleted.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    public partial bool CanUse { get; set; }

    [ObservableProperty]
    public partial string UseLabel { get; set; } = "Use this theme";

    [ObservableProperty]
    public partial bool DefaultInUse { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    partial void OnSelectedChanged(ThemeRowViewModel? value)
    {
        if (value is not null)
            Load(value.Theme);
    }

    private void Load(Theme theme)
    {
        Preview = theme.Clone();
        Title = theme.Name;
        CanEdit = !theme.BuiltIn;
        var inUse = Selected?.InUse == true;
        CanUse = !inUse;
        UseLabel = inUse ? "In use" : "Use this theme";
        Status = "";
    }

    /// <summary>Picks a theme by its id, after the editor has saved it.</summary>
    public void Select(string id)
    {
        if (_all.FirstOrDefault(t => t.Theme.Id == id) is { } row)
            Show(row);
    }

    [RelayCommand]
    private async Task Use()
    {
        if (Selected is not { } row)
            return;
        var hard = ThemePalette.HardToReadText(row.Theme.Colours);
        if (hard.Count > 0 && Confirm is not null && !await Confirm("Themes", "Some text will be hard to read",
                "With this theme's colours these are hard to read: " + string.Join(", ", hard)
                + ".\n\nIf the screen becomes unreadable, start Retro Mania with --default-theme to get the default theme back.",
                "Use it anyway"))
            return;
        _services.UseTheme(row.Theme);
        MarkInUse();
        Load(row.Theme);
        Status = $"\"{row.Name}\" is now in use.";
    }

    /// <summary>Makes a new theme, from a blank canvas or from a theme that is already here, and opens it in the editor.</summary>
    [RelayCommand]
    private async Task NewTheme()
    {
        if (AskNewTheme is null || OpenEditor is null)
            return;
        if (await AskNewTheme(_all.Select(t => t.Theme).ToList(), Selected?.Theme) is not { } answer)
            return;
        try
        {
            Theme theme;
            if (answer.Source is { } source)
            {
                theme = _services.Themes.Copy(source, answer.Name);
            }
            else
            {
                theme = Theme.Blank(answer.Name);
                theme.Id = _services.Themes.Reserve(answer.Name);
            }
            OpenEditor(theme, true);
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private void Edit()
    {
        if (Selected is { Theme.BuiltIn: false } row)
            OpenEditor?.Invoke(row.Theme, false);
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
            _all.Remove(row);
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
        if (await PickSaveFile(row.Name + ThemeStore.PackageExtension) is not { } file)
            return;
        try
        {
            _services.Themes.Export(row.Theme, file);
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
            _all.Add(added);
            Show(added);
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
        var row = _all.First(t => t.Theme.Id == Theme.DefaultId);
        if (Selected == row)
            Load(row.Theme);
        else
            Show(row);
        Status = "Back to the default theme.";
    }

    private void MarkInUse()
    {
        var inUse = ThemeService.Current.Id;
        foreach (var row in _all)
            row.InUse = row.Theme.Id == inUse;
        DefaultInUse = inUse == Theme.DefaultId;
        FollowsSuite = _services.FollowsSuiteTheme;
    }

    /// <summary>True while Retro Mania wears the theme Theme Mania last applied, whichever that is.</summary>
    [ObservableProperty]
    public partial bool FollowsSuite { get; set; }

    /// <summary>Wears the theme the other Mania programs share, now and whenever it changes.</summary>
    [RelayCommand]
    private void FollowSuite()
    {
        var problem = _services.FollowSuiteTheme();
        MarkInUse();
        if (_all.FirstOrDefault(t => t.InUse) is { } row)
            Show(row);
        Status = problem ?? $"Retro Mania now follows Theme Mania. It is wearing \"{ThemeService.Current.Name}\", and changes with the theme you apply there.";
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.App.Views;
using RetroMania.Core.Themes;

namespace RetroMania.App.ViewModels;

/// <summary>One movable part listed in the editor: a pane of the main window or a part of Big Screen.</summary>
public partial class EditorPartRow(string key, string name, bool required) : ViewModelBase
{
    public string Key { get; } = key;
    public string Name { get; } = name;

    /// <summary>True for a part the theme can't be saved without.</summary>
    public bool Required { get; } = required;

    /// <summary>True while the part is on the canvas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    public partial bool Placed { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Where the part is and how big, in grid cells, or that it is waiting to be placed.</summary>
    [ObservableProperty]
    public partial string Where { get; set; } = "";

    public string ToggleLabel => Placed ? "Remove" : "Add";
}

/// <summary>One of a theme's worked-out shades, which can be set by hand and put back.</summary>
public partial class ThemeShadeField(string key, string label) : ThemeColourField(label, "")
{
    public string Key { get; } = key;

    /// <summary>True while the shade is set by hand, not worked out from the five main colours.</summary>
    [ObservableProperty]
    public partial bool IsSet { get; set; }
}

/// <summary>One request to the AI in the editor and what it answered.</summary>
public sealed record AiTurnRow(string Request, string Answer);

/// <summary>A choice with a value the theme stores and words to show.</summary>
public sealed record EditorChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The theme editor. It works on a draft of one theme, which is on screen in the real main window (and in a
/// Big Screen preview) the whole time, so every change shows at once. Parts are moved and resized by dragging
/// their frames on the canvas; colours, fonts, options and the background picture are set in the editor's
/// own window. The last ten steps can be undone and redone. Nothing is written to the theme until Save.
/// </summary>
public partial class ThemeEditorViewModel : ViewModelBase
{
    public const int UndoSteps = 10;

    private static readonly (string Key, string Label)[] ShadeNames =
    [
        ("Sidebar", "Navigation background"), ("SidebarBorder", "Navigation edge line"), ("PanelBorder", "Panel outlines"),
        ("Input", "Text boxes"), ("InputBorder", "Text box outlines"), ("Hover", "Under the pointer"),
        ("SelectedNav", "Selected place in the navigation"), ("ChipBorder", "Tag outlines"), ("Outline", "Button outlines"),
        ("TextStrong", "Brightest text"), ("TextBright", "Bright text"), ("TextNav", "Navigation text"),
        ("TextSecondary", "Dimmer text"), ("TextMuted", "Faint text"), ("TextLabel", "Labels"),
        ("MagentaSoft", "Soft accent"), ("OnAccent", "Words on buttons"), ("Danger", "Warnings"),
        ("Placeholder", "Behind a missing cover"),
    ];

    private readonly AppServices _services;
    private readonly bool _isNew;
    private readonly bool _wasInUse;
    private readonly List<Theme> _undo = [];
    private readonly List<Theme> _redo = [];
    private string _lastTag = "";
    private DateTime _lastAt;
    private bool _loading;
    private bool _dirty;
    private bool _finished;
    private Theme? _beforeDrag;

    public ThemeEditorViewModel(AppServices services, Theme theme, bool isNew)
    {
        _services = services;
        _isNew = isNew;
        _dirty = isNew;
        _wasInUse = !isNew && ThemeService.Current.Id == theme.Id;
        Draft = theme.Clone();
        Draft.BuiltIn = false;
        Colours =
        [
            new ThemeColourField("Background", "Behind everything"),
            new ThemeColourField("Panels", "Boxes, cards and menus"),
            new ThemeColourField("Text", "Lighter and dimmer text is worked out from this"),
            new ThemeColourField("Main accent", "Buttons, the selected item, highlights"),
            new ThemeColourField("Second accent", "Headings in lists, links, the selected game"),
        ];
        for (var i = 0; i < Colours.Count; i++)
        {
            var index = i;
            Colours[i].Changed += () => Step("colour" + index, () => SetMainColour(index, Colours[index].Value), coalesce: true);
        }
        Shades = ShadeNames.Select(s => new ThemeShadeField(s.Key, s.Label)).ToList();
        foreach (var shade in Shades)
            shade.Changed += () => Step("shade" + shade.Key, () => ColoursToEdit().Overrides[shade.Key] = shade.Value, coalesce: true);
        Fonts = ThemeFonts.Choices.Select(name => new ThemeFontChoice(name, ThemeService.Font(name))).ToList();
        Arrangements = ThemeLayouts.All;
        PictureChoices =
        [
            new("auto", "Screenshot or video, with the box in front"),
            new("screenshot", "Screenshot or video alone"),
            new("box", "Box art alone"),
        ];
        BuildParts();
    }

    /// <summary>The theme as it stands in the editor.</summary>
    public Theme Draft { get; private set; }

    private string Folder => _services.Themes.FolderOf(Draft.Id);

    /// <summary>The size of the main window's canvas, for turning a docked layout into a free one. Set by the window.</summary>
    public Func<Size> CanvasSize { get; set; } = () => new Size(1208, 868);

    /// <summary>Asks a yes or no question: title, heading, body, the yes button's words. Set by the window.</summary>
    public Func<string, string, string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>Asks for a picture file. Set by the window.</summary>
    public Func<Task<string?>>? PickPicture { get; set; }

    /// <summary>The draft changed: the frames on the canvas need drawing again.</summary>
    public event Action? Changed;

    /// <summary>The editor moved between the main window and Big Screen.</summary>
    public event Action? SurfaceChanged;

    /// <summary>The editor is done. True when the theme was saved.</summary>
    public event Action<bool>? Finished;

    public IReadOnlyList<ThemeColourField> Colours { get; }
    public IReadOnlyList<ThemeShadeField> Shades { get; }
    public IReadOnlyList<ThemeFontChoice> Fonts { get; }
    public IReadOnlyList<ThemeLayouts.Arrangement> Arrangements { get; }
    public IReadOnlyList<EditorChoice> PictureChoices { get; }
    public ObservableCollection<EditorPartRow> Parts { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Author { get; set; } = "";

    /// <summary>True while the editor is working on Big Screen; false for the main window.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDesktop))]
    public partial bool IsBigScreen { get; set; }

    public bool IsDesktop => !IsBigScreen;

    [ObservableProperty]
    public partial string? SelectedKey { get; set; }

    [ObservableProperty]
    public partial ThemeFontChoice? DisplayFont { get; set; }

    [ObservableProperty]
    public partial ThemeFontChoice? BodyFont { get; set; }

    [ObservableProperty]
    public partial ThemeLayouts.Arrangement? Arrangement { get; set; }

    [ObservableProperty]
    public partial EditorChoice? Picture { get; set; }

    [ObservableProperty]
    public partial bool ShowSaves { get; set; } = true;

    /// <summary>The background picture's file name, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackground))]
    public partial string Background { get; set; } = "";

    public bool HasBackground => Background.Length > 0;

    /// <summary>Big Screen has colours of its own, apart from the main window's.</summary>
    [ObservableProperty]
    public partial bool OwnColours { get; set; }

    [ObservableProperty]
    public partial bool OwnFonts { get; set; }

    [ObservableProperty]
    public partial bool OwnLayout { get; set; }

    /// <summary>False while Big Screen is following the main window's colours, which are changed there.</summary>
    [ObservableProperty]
    public partial bool CanEditColours { get; set; } = true;

    [ObservableProperty]
    public partial bool CanEditFonts { get; set; } = true;

    [ObservableProperty]
    public partial bool CanUndo { get; set; }

    [ObservableProperty]
    public partial bool CanRedo { get; set; }

    [ObservableProperty]
    public partial string UndoLabel { get; set; } = "Undo";

    [ObservableProperty]
    public partial string RedoLabel { get; set; } = "Redo";

    /// <summary>What stops the theme being saved, or empty.</summary>
    [ObservableProperty]
    public partial string Problems { get; set; } = "";

    /// <summary>Text that would be hard to read with these colours, or empty.</summary>
    [ObservableProperty]
    public partial string Warning { get; set; } = "";

    [ObservableProperty]
    public partial string ShadesNote { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool CanSave { get; set; }

    /// <summary>False when the theme is already the one in use, where Save alone shows it.</summary>
    public bool CanSaveAndUse => !_wasInUse;

    /// <summary>Puts the draft on screen. Called once the editor's frames are in place.</summary>
    public void Start()
    {
        // A docked layout becomes a free one straight away, so the frames sit exactly on the panes.
        if (Draft.Placed is null)
            PlacedToEdit();
        Show();
    }

    // ---------- steps, undo and redo ----------

    /// <summary>
    /// Makes one change to the draft that can be undone. Changes with the same tag that follow each other
    /// quickly, such as a colour being dragged across the picker, count as one step.
    /// </summary>
    private void Step(string tag, Action change, bool coalesce = false)
    {
        if (_loading || _finished)
            return;
        var now = DateTime.UtcNow;
        if (!(coalesce && tag == _lastTag && (now - _lastAt).TotalSeconds < 1.5 && _undo.Count > 0))
            Remember(Draft.Clone());
        _redo.Clear();
        (_lastTag, _lastAt) = (tag, now);
        change();
        _dirty = true;
        Status = "";
        Show();
    }

    private void Remember(Theme before)
    {
        _undo.Add(before);
        if (_undo.Count > UndoSteps)
            _undo.RemoveAt(0);
    }

    [RelayCommand]
    private void Undo()
    {
        if (_undo.Count == 0)
            return;
        _redo.Add(Draft);
        Draft = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastTag = "";
        _dirty = true;
        Show();
    }

    [RelayCommand]
    private void Redo()
    {
        if (_redo.Count == 0)
            return;
        Remember(Draft);
        Draft = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _lastTag = "";
        Show();
    }

    /// <summary>Puts the draft on screen and brings every field in the editor's window into line with it.</summary>
    private void Show()
    {
        ThemeService.Apply(Draft, Folder, draft: true);
        _loading = true;
        Name = Draft.Name;
        Author = Draft.Author;
        var big = Draft.BigScreen;
        OwnColours = big?.Colours is not null;
        OwnFonts = big?.Fonts is not null;
        OwnLayout = big?.Panes is not null;
        CanEditColours = IsDesktop || OwnColours;
        CanEditFonts = IsDesktop || OwnFonts;

        var c = IsBigScreen ? big?.Colours ?? Draft.Colours : Draft.Colours;
        string[] main = [c.Background, c.Panel, c.Text, c.Accent, c.Accent2];
        for (var i = 0; i < Colours.Count; i++)
            Colours[i].Set(main[i]);
        var resolved = ThemePalette.Resolve(c);
        foreach (var shade in Shades)
        {
            shade.Set(resolved[shade.Key]);
            shade.IsSet = c.Overrides.ContainsKey(shade.Key);
        }
        ShadesNote = c.Overrides.Count > 0
            ? "Changing one of the five main colours works every shade out again, replacing the ones set by hand."
            : "";
        var hard = ThemePalette.HardToReadText(c);
        Warning = hard.Count == 0 ? "" : "Hard to read with these colours: " + string.Join(", ", hard) + ".";

        var f = IsBigScreen ? big?.Fonts ?? Draft.Fonts : Draft.Fonts;
        DisplayFont = Fonts.FirstOrDefault(x => x.Name == f.Display) ?? Fonts[0];
        BodyFont = Fonts.FirstOrDefault(x => x.Name == f.Body) ?? Fonts[1];

        Picture = PictureChoices.FirstOrDefault(p => p.Value == Draft.Option(PaneId.Featured, Theme.PictureOption)) ?? PictureChoices[0];
        ShowSaves = Draft.Option(PaneId.Featured, Theme.SavesOption) != "hide";
        Background = Draft.BackgroundImage;
        Arrangement = null;
        ShowParts();

        var problems = Draft.Problems();
        Problems = string.Join(" ", problems);
        CanSave = problems.Count == 0;
        CanUndo = _undo.Count > 0;
        CanRedo = _redo.Count > 0;
        UndoLabel = _undo.Count > 0 ? $"Undo ({_undo.Count})" : "Undo";
        RedoLabel = _redo.Count > 0 ? $"Redo ({_redo.Count})" : "Redo";
        _loading = false;
        Changed?.Invoke();
    }

    // ---------- the parts on the canvas ----------

    private void BuildParts()
    {
        Parts.Clear();
        if (IsBigScreen)
        {
            foreach (var pane in Enum.GetValues<BigPaneId>())
                Parts.Add(new EditorPartRow(pane.ToString(), Theme.NameOf(pane), pane == BigPaneId.Shelves));
        }
        else
        {
            // The game list is always down the left of the window: a theme lays out the rest, the main display.
            foreach (var pane in new[] { PaneId.TitleBar, PaneId.Featured, PaneId.Games, PaneId.Info })
                Parts.Add(new EditorPartRow(pane.ToString(), Theme.NameOf(pane), Theme.IsRequired(pane)));
        }
    }

    /// <summary>The main window's panes as rectangles, whichever kind of layout the draft has.</summary>
    private List<PaneRect> DesktopRects()
    {
        if (Draft.Placed is { } placed)
            return placed;
        var size = CanvasSize();
        return Draft.AsSnapped(size.Width, size.Height);
    }

    private List<BigPaneRect> BigRects() => Draft.BigScreen?.Panes ?? BigScreenTheme.DefaultPanes();

    private void ShowParts()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var row in Parts)
        {
            (bool Shown, double X, double Y, double W, double H) at;
            if (IsBigScreen)
            {
                var r = BigRects().First(x => x.Pane.ToString() == row.Key);
                at = (r.Visible, r.X, r.Y, r.W, r.H);
            }
            else
            {
                var r = DesktopRects().First(x => x.Pane.ToString() == row.Key);
                at = (r.Visible, r.X, r.Y, r.W, r.H);
            }
            row.Placed = at.Shown;
            row.IsSelected = row.Key == SelectedKey;
            row.Where = at.Shown
                ? string.Create(inv, $"{at.W:0.#} × {at.H:0.#} at {at.X:0.#}, {at.Y:0.#}")
                : row.Required ? "Needs placing" : "Not shown";
        }
    }

    /// <summary>The frames to draw over the surface being edited.</summary>
    public IReadOnlyList<EditBox> Boxes()
    {
        if (IsBigScreen)
        {
            return BigRects().Where(r => r.Visible).Select(r =>
            {
                var (w, h) = BigPaneRect.Smallest(r.Pane);
                return new EditBox { Key = r.Pane.ToString(), Name = Theme.NameOf(r.Pane), Cells = new Rect(r.X, r.Y, r.W, r.H), Min = new Size(w, h) };
            }).ToList();
        }
        var rects = DesktopRects();
        var clash = new Theme { Placed = rects }.Overlaps().SelectMany(p => new[] { p.Item1, p.Item2 }).ToHashSet();
        return rects.Where(r => r.Visible).Select(r =>
        {
            var (w, h) = PaneRect.Smallest(r.Pane);
            return new EditBox
            {
                Key = r.Pane.ToString(),
                Name = Theme.NameOf(r.Pane),
                Cells = new Rect(r.X, r.Y, r.W, r.H),
                Min = new Size(w, h),
                Problem = clash.Contains(r.Pane),
            };
        }).ToList();
    }

    /// <summary>Turns a docked layout into a free one the first time a pane is moved, added or removed.</summary>
    private List<PaneRect> PlacedToEdit()
    {
        if (Draft.Placed is null)
        {
            var rects = DesktopRects();
            foreach (var r in rects)
            {
                var (w, h) = PaneRect.Smallest(r.Pane);
                (r.W, r.H) = (Math.Max(r.W, w), Math.Max(r.H, h));
                (r.X, r.Y) = (Math.Min(r.X, PaneRect.Columns - r.W), Math.Min(r.Y, PaneRect.Rows - r.H));
            }
            Draft.Placed = rects;
        }
        return Draft.Placed;
    }

    private BigScreenTheme BigToEdit() => Draft.BigScreen ??= new BigScreenTheme();

    private List<BigPaneRect> BigPanesToEdit() => BigToEdit().Panes ??= BigScreenTheme.DefaultPanes();

    /// <summary>Drops the Big Screen section once nothing in it differs from the main window.</summary>
    private void TidyBig()
    {
        if (Draft.BigScreen is { Colours: null, Fonts: null, Panes: null })
            Draft.BigScreen = null;
    }

    private void Place(string key, Rect cells)
    {
        if (IsBigScreen)
        {
            var r = BigPanesToEdit().First(x => x.Pane.ToString() == key);
            (r.X, r.Y, r.W, r.H) = (cells.X, cells.Y, cells.Width, cells.Height);
        }
        else
        {
            var r = PlacedToEdit().First(x => x.Pane.ToString() == key);
            (r.X, r.Y, r.W, r.H) = (cells.X, cells.Y, cells.Width, cells.Height);
        }
    }

    public void Select(string? key)
    {
        SelectedKey = key;
        foreach (var row in Parts)
            row.IsSelected = row.Key == key;
        Changed?.Invoke();
    }

    /// <summary>A drag has begun on the canvas: the layout is made ready to change, and remembered in case nothing moves.</summary>
    public void BeginDrag()
    {
        _beforeDrag = Draft.Clone();
        if (IsBigScreen)
            BigPanesToEdit();
        else
            PlacedToEdit();
        Changed?.Invoke();
    }

    public void Drag(string key, Rect cells)
    {
        Place(key, cells);
        Show();
    }

    public void EndDrag(bool changed)
    {
        if (_beforeDrag is not { } before)
            return;
        _beforeDrag = null;
        if (changed)
        {
            Remember(before);
            _redo.Clear();
            _lastTag = "";
            _dirty = true;
        }
        else
        {
            // Nothing moved: a docked layout stays docked.
            Draft = before;
        }
        Show();
    }

    /// <summary>Moves the selected part by half cells with the arrow keys.</summary>
    public void Nudge(double dx, double dy)
    {
        if (SelectedKey is not { } key || Boxes().FirstOrDefault(b => b.Key == key) is not { } box)
            return;
        var x = Math.Clamp(box.Cells.X + dx, 0, PaneRect.Columns - box.Cells.Width);
        var y = Math.Clamp(box.Cells.Y + dy, 0, PaneRect.Rows - box.Cells.Height);
        if (x == box.Cells.X && y == box.Cells.Y)
            return;
        Step("nudge" + key, () => Place(key, new Rect(x, y, box.Cells.Width, box.Cells.Height)), coalesce: true);
    }

    [RelayCommand]
    private void TogglePart(EditorPartRow? row)
    {
        if (row is null)
            return;
        Step("part", () =>
        {
            if (IsBigScreen)
            {
                var r = BigPanesToEdit().First(x => x.Pane.ToString() == row.Key);
                r.Visible = !r.Visible;
            }
            else
            {
                var r = PlacedToEdit().First(x => x.Pane.ToString() == row.Key);
                r.Visible = !r.Visible;
            }
        });
        Select(row.Placed ? row.Key : null);
    }

    /// <summary>Removes the selected part from the canvas (the Delete key).</summary>
    public void RemoveSelected()
    {
        if (Parts.FirstOrDefault(p => p.Key == SelectedKey && p.Placed) is { } row)
            TogglePart(row);
    }

    [RelayCommand]
    private void SelectPart(EditorPartRow? row) => Select(row is { Placed: true } ? row.Key : null);

    partial void OnArrangementChanged(ThemeLayouts.Arrangement? value)
    {
        if (value is not null && IsDesktop)
            Step("arrangement", () => Draft.Placed = value.Copy());
    }

    // ---------- colours and fonts ----------

    /// <summary>The colours the editor is changing: the theme's, or Big Screen's own.</summary>
    private ThemeColours ColoursToEdit() => IsBigScreen ? BigToEdit().Colours ??= Draft.Colours.Clone() : Draft.Colours;

    private ThemeFonts FontsToEdit() => IsBigScreen ? BigToEdit().Fonts ??= Draft.Fonts.Clone() : Draft.Fonts;

    private void SetMainColour(int index, string value)
    {
        var c = ColoursToEdit();
        switch (index)
        {
            case 0:
                c.Background = value;
                break;
            case 1:
                c.Panel = value;
                break;
            case 2:
                c.Text = value;
                break;
            case 3:
                c.Accent = value;
                break;
            default:
                c.Accent2 = value;
                break;
        }
        // Hand-picked shades belong to the colours they were picked for.
        c.Overrides.Clear();
    }

    [RelayCommand]
    private void ResetShade(ThemeShadeField? shade)
    {
        if (shade is { IsSet: true })
            Step("shade", () => ColoursToEdit().Overrides.Remove(shade.Key));
    }

    partial void OnDisplayFontChanged(ThemeFontChoice? value)
    {
        if (value is not null)
            Step("font", () => FontsToEdit().Display = value.Name);
    }

    partial void OnBodyFontChanged(ThemeFontChoice? value)
    {
        if (value is not null)
            Step("font", () => FontsToEdit().Body = value.Name);
    }

    partial void OnNameChanged(string value) => Step("name", () => Draft.Name = value, coalesce: true);

    partial void OnAuthorChanged(string value) => Step("author", () => Draft.Author = value, coalesce: true);

    // ---------- Big Screen ----------

    partial void OnIsBigScreenChanged(bool value)
    {
        SelectedKey = null;
        BuildParts();
        SurfaceChanged?.Invoke();
        if (!_finished)
            Show();
    }

    [RelayCommand]
    private void ShowDesktop() => IsBigScreen = false;

    [RelayCommand]
    private void ShowBigScreen() => IsBigScreen = true;

    partial void OnOwnColoursChanged(bool value) => Step("bigcolours", () =>
    {
        BigToEdit().Colours = value ? Draft.Colours.Clone() : null;
        TidyBig();
    });

    partial void OnOwnFontsChanged(bool value) => Step("bigfonts", () =>
    {
        BigToEdit().Fonts = value ? Draft.Fonts.Clone() : null;
        TidyBig();
    });

    partial void OnOwnLayoutChanged(bool value) => Step("biglayout", () =>
    {
        BigToEdit().Panes = value ? BigScreenTheme.DefaultPanes() : null;
        TidyBig();
    });

    // ---------- pane options and the background picture ----------

    private void SetOption(PaneId pane, string name, string? value)
    {
        if (value is null)
        {
            if (Draft.Panes.TryGetValue(pane, out var options) && options.Remove(name) && options.Count == 0)
                Draft.Panes.Remove(pane);
            return;
        }
        if (!Draft.Panes.TryGetValue(pane, out var all))
            Draft.Panes[pane] = all = [];
        all[name] = value;
    }

    partial void OnPictureChanged(EditorChoice? value)
    {
        if (value is not null)
            Step("picture", () => SetOption(PaneId.Featured, Theme.PictureOption, value.Value == "auto" ? null : value.Value));
    }

    partial void OnShowSavesChanged(bool value) => Step("saves", () => SetOption(PaneId.Featured, Theme.SavesOption, value ? null : "hide"));

    [RelayCommand]
    private async Task ChoosePicture()
    {
        if (PickPicture is null || await PickPicture() is not { } file)
            return;
        try
        {
            var name = _services.Themes.AddPicture(Draft.Id, file);
            Step("background", () => Draft.BackgroundImage = name);
        }
        catch (ThemeException e)
        {
            Status = e.Message;
        }
    }

    [RelayCommand]
    private void ClearPicture()
    {
        if (Draft.BackgroundImage.Length > 0)
            Step("background", () => Draft.BackgroundImage = "");
    }

    // ---------- describing a design to the AI ----------

    private readonly List<DesignTurn> _aiHistory = [];
    private System.Threading.CancellationTokenSource? _aiCancel;

    /// <summary>What has been asked of the AI in this session, newest last.</summary>
    public ObservableCollection<AiTurnRow> AiTurns { get; } = [];

    /// <summary>Which AI answers, as chosen in Settings.</summary>
    public string AiName => _services.ThemeDesigner().Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAskAi))]
    public partial string AiRequest { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAskAi))]
    public partial bool AiBusy { get; set; }

    [ObservableProperty]
    public partial string AiStatus { get; set; } = "";

    public bool CanAskAi => !AiBusy && !string.IsNullOrWhiteSpace(AiRequest);

    /// <summary>
    /// Sends the description to the AI and puts what it answers into the draft: colours, fonts, layout and
    /// pane options, each checked first. The whole answer is one step to undo. Later requests are told what
    /// came before, so "a bit darker" means darker than the last answer.
    /// </summary>
    [RelayCommand]
    private async Task AskAi()
    {
        var request = AiRequest.Trim();
        if (AiBusy || _finished || request.Length == 0)
            return;
        var designer = _services.ThemeDesigner();
        RetroMania.Core.Ai.AiUsage.Begin(RetroMania.Core.Ai.AiUsage.Themes);
        AiBusy = true;
        AiStatus = $"Asking {designer.Name}…";
        _aiCancel = new System.Threading.CancellationTokenSource();
        try
        {
            var bigScreen = IsBigScreen;
            var design = await designer.DesignAsync(request, Draft.Clone(), bigScreen, _aiHistory.ToList(), _aiCancel.Token);
            if (_finished)
                return;
            // The user may have moved between the main window and Big Screen while waiting.
            if (bigScreen != IsBigScreen)
            {
                AiStatus = "The answer was for the other screen, so nothing was changed. Ask again here.";
                return;
            }
            var before = Draft.Clone();
            var (changed, notes) = ThemeDesignPrompt.Apply(design, Draft, ColoursToEdit(), FontsToEdit(), IsDesktop);
            if (changed)
            {
                Remember(before);
                _redo.Clear();
                _lastTag = "";
                _dirty = true;
            }
            else
            {
                Draft = before;
            }
            Show();
            var answer = design.Summary.Length > 0 ? design.Summary : changed ? "Done." : "";
            if (!changed)
                answer = (answer + " Nothing in the theme was changed.").Trim();
            if (notes.Count > 0)
                answer += " " + string.Join(" ", notes);
            if (changed && Warning.Length > 0)
                answer += " " + Warning;
            _aiHistory.Add(new DesignTurn(request, design.Summary));
            AiTurns.Add(new AiTurnRow(request, answer));
            while (AiTurns.Count > 8)
                AiTurns.RemoveAt(0);
            AiRequest = "";
            AiStatus = changed ? "Changed. Undo takes it back; ask again to adjust it." : "";
        }
        catch (ThemeDesignException e)
        {
            AiStatus = e.Message;
        }
        catch (OperationCanceledException)
        {
            AiStatus = "";
        }
        finally
        {
            AiBusy = false;
        }
    }

    // ---------- saving and closing ----------

    private bool Store(out Theme stored)
    {
        stored = Draft;
        var problems = Draft.Problems();
        if (problems.Count > 0)
        {
            Status = "The theme can't be saved yet. " + string.Join(" ", problems);
            return false;
        }
        try
        {
            var copy = Draft.Clone();
            if (string.IsNullOrWhiteSpace(copy.Name))
                copy.Name = "My theme";
            stored = _services.Themes.Save(copy);
            _services.Themes.TidyPictures(stored);
            return true;
        }
        catch (ThemeException e)
        {
            Status = e.Message;
            return false;
        }
    }

    private void Finish(bool saved)
    {
        _finished = true;
        _aiCancel?.Cancel();
        Finished?.Invoke(saved);
    }

    [RelayCommand]
    private void Save()
    {
        if (!Store(out _))
            return;
        // Back to the theme in use, which is this one, as saved, when it was in use already.
        _services.ApplySavedTheme();
        Finish(true);
    }

    [RelayCommand]
    private async Task SaveAndUse()
    {
        var hard = ThemePalette.HardToReadText(Draft.Colours);
        if (hard.Count > 0 && Confirm is not null && !await Confirm("Theme editor", "Some text will be hard to read",
                "With this theme's colours these are hard to read: " + string.Join(", ", hard)
                + ".\n\nIf the screen becomes unreadable, start Retro Mania with --default-theme to get the default theme back.",
                "Use it anyway"))
            return;
        if (!Store(out var stored))
            return;
        _services.UseTheme(stored);
        Finish(true);
    }

    /// <summary>Closes the editor, asking first when there are changes that would be lost.</summary>
    [RelayCommand]
    private async Task Close()
    {
        if (_finished)
            return;
        if (_dirty && Confirm is not null && !await Confirm("Theme editor",
                _isNew ? "Close without keeping this new theme?" : "Close without saving your changes?",
                _isNew ? "The theme hasn't been saved, so it will be thrown away." : "The theme stays as it was when you opened the editor.",
                _isNew ? "Throw it away" : "Close without saving"))
            return;
        Discard();
    }

    /// <summary>Ends the editor without saving: a theme that was only just made is removed again.</summary>
    public void Discard()
    {
        if (_finished)
            return;
        if (_isNew)
        {
            try
            {
                _services.Themes.Delete(Draft.Id);
            }
            catch (ThemeException)
            {
            }
        }
        _services.ApplySavedTheme();
        Finish(false);
    }
}

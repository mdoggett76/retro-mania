using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using RetroMania.App.Services;
using RetroMania.Core.Companion;
using RetroMania.Core.Data;
using RetroMania.Core.Platforms;

namespace RetroMania.App.Views;

/// <summary>
/// The Game Companion: a game's controls, how it starts, the user's own notes and its manual. Opened from the
/// game card to read and edit, and over a running game, where it sits at the screen's right edge without taking
/// the keyboard from the game.
/// </summary>
public partial class CompanionWindow : Window
{
    private readonly AppServices? _services;
    private readonly GameRecord? _game;
    private readonly bool _inGame;
    private readonly TextBox _notes = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 84,
        MaxHeight = 180,
        PlaceholderText = "Anything worth remembering about this game: how to start it, a cheat, a password, where you got to.",
    };
    private string? _manual;
    private string? _manualNote;
    private StackPanel? _manualSection;

    public CompanionWindow()
    {
        InitializeComponent();
    }

    public CompanionWindow(AppServices services, GameRecord game, bool inGame) : this()
    {
        _services = services;
        _game = game;
        _inGame = inGame;
        var platform = PlatformCatalog.Get(game.PlatformId);
        Heading.Text = game.Title;
        Machine.Text = platform.Name;
        var (notes, manual) = services.Db.GetGameNote(game.Id);
        _manual = manual;
        _notes.Text = notes;
        Avalonia.Automation.AutomationProperties.SetName(_notes, "Your notes");

        var guide = CompanionGuide.For(platform);
        if (inGame && !string.IsNullOrWhiteSpace(notes))
            Add("YOUR NOTES", Text(notes));
        if (guide.Starting.Count > 0)
            Add("HOW TO START", Bullets(guide.Starting));
        if (guide.Controls.Count > 0 || guide.ControlsNote is not null)
            Add("CONTROLS ON AN XBOX-STYLE PAD", ControlsTable(guide));
        Add("WHILE YOU PLAY", Bullets(guide.Shortcuts));
        if (!inGame)
            Add("YOUR NOTES", _notes);
        if (!inGame)
            Add("STUCK? SHOW THE AI YOUR SCREEN", ScreenHelpPanel());
        _manualSection = Add("MANUAL", new Panel());
        ShowManual();

        if (inGame)
        {
            // Over the game: at the right edge, on top, and never taking the keyboard or pad focus from it.
            Buttons.IsVisible = false;
            Footer.IsVisible = true;
            Footer.Text = $"{CompanionGuide.PadShortcut} or {CompanionGuide.KeyShortcut} closes this panel. Notes and the manual are edited from the game's card.";
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            WindowDecorations = WindowDecorations.None;
            Frame.BorderThickness = new Thickness(1, 0, 0, 0);
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.Manual;
            Opacity = 0.96;
            Opened += (_, _) => DockRight();
        }
    }

    private void DockRight()
    {
        if (Screens.Primary is not { } screen)
            return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        Height = area.Height / scale;
        MaxHeight = Height;
        Position = new PixelPoint(area.X + area.Width - (int)Math.Ceiling(Width * scale), area.Y);
    }

    private StackPanel Add(string title, Control content)
    {
        var section = new StackPanel { Spacing = 8 };
        section.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 1.6,
            [!TextBlock.ForegroundProperty] = this.GetResourceObservable("TextLabelBrush").ToBinding(),
        });
        section.Children.Add(content);
        Sections.Children.Add(section);
        return section;
    }

    private static TextBlock Text(string text) => new() { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };

    private static StackPanel Bullets(System.Collections.Generic.IReadOnlyList<string> lines)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var line in lines)
        {
            var row = new DockPanel();
            var dot = new TextBlock { Text = "•", FontSize = 14, Width = 16 };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(Text(line));
            panel.Children.Add(row);
        }
        return panel;
    }

    private StackPanel ControlsTable(CompanionGuide guide)
    {
        var panel = new StackPanel { Spacing = 8 };
        if (guide.Controls.Count > 0)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), RowSpacing = 5 };
            for (var i = 0; i < guide.Controls.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var pad = new TextBlock
                {
                    Text = guide.Controls[i].Pad,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    [!TextBlock.ForegroundProperty] = this.GetResourceObservable("CyanBrush").ToBinding(),
                };
                var does = Text(guide.Controls[i].Does);
                Grid.SetRow(pad, i);
                Grid.SetRow(does, i);
                Grid.SetColumn(does, 1);
                grid.Children.Add(pad);
                grid.Children.Add(does);
            }
            panel.Children.Add(grid);
        }
        if (guide.ControlsNote is { } note)
        {
            var hint = Text(note);
            hint.FontSize = 12;
            hint.LineHeight = 17;
            hint[!TextBlock.ForegroundProperty] = this.GetResourceObservable("TextSecondaryBrush").ToBinding();
            panel.Children.Add(hint);
        }
        return panel;
    }

    private void ShowManual()
    {
        if (_manualSection is null)
            return;
        var has = _manual is not null && File.Exists(_manual);
        Control content;
        if (has)
        {
            var open = new Button { Content = "Open " + Path.GetFileName(_manual), Classes = { "outline" } };
            open.Click += (_, _) => OpenManual();
            content = _inGame ? Text($"{Path.GetFileName(_manual)} is attached. Open it from the game's card.") : open;
        }
        else
        {
            content = Text(_manual is not null ? $"The manual you attached, {Path.GetFileName(_manual)}, is no longer where it was."
                : _inGame ? "No manual is attached." : "No manual is attached. Look for it online, or attach one you have, with the buttons below.");
        }
        if (_manualNote is { } note)
        {
            var line = Text(note);
            line.FontSize = 12;
            line[!TextBlock.ForegroundProperty] = this.GetResourceObservable("TextSecondaryBrush").ToBinding();
            content = new StackPanel { Spacing = 8, Children = { content, line } };
        }
        _manualSection.Children.RemoveAt(1);
        _manualSection.Children.Add(content);
        RemoveButton.IsVisible = _manual is not null;
        FindButton.IsVisible = !_inGame && !has && _game is not null && ManualLibrary.Covers(_game.PlatformId);
    }

    private void OpenManual()
    {
        try
        {
            if (_manual is not null && File.Exists(_manual))
                Process.Start(new ProcessStartInfo(_manual) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    // ---------- Stuck? Show the AI your screen ----------

    private string? _screen;
    private readonly TextBlock _screenNote = Text("");
    private readonly Image _screenPicture = new() { MaxHeight = 150, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
    private readonly TextBox _screenQuestion = new() { PlaceholderText = ScreenHelp.DefaultQuestion, AcceptsReturn = false };
    private readonly SelectableTextBlock _screenAnswer = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
    private readonly Button _screenAsk = new() { Content = "Ask the AI", Classes = { "primary" } };
    private System.Threading.CancellationTokenSource? _screenCts;

    /// <summary>The picture of the game to ask about (the newest save state's, or one the user picks), a question and the answer.</summary>
    private StackPanel ScreenHelpPanel()
    {
        var newest = _services!.Launcher.GetSaveStates(_game!).Where(s => s.ScreenshotPath is not null).OrderByDescending(s => s.SavedAt).FirstOrDefault();
        ShowScreen(newest?.ScreenshotPath, newest is null ? null : $"The picture from your {(newest.IsAuto ? "automatic save" : "save in slot " + newest.Slot)} of {newest.SavedAt:d MMM, HH:mm}.");
        var choose = new Button { Content = "Choose a picture…", Classes = { "outline" } };
        choose.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a screenshot of the game",
                FileTypeFilter = [FilePickerFileTypes.ImageAll],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
                ShowScreen(path, Path.GetFileName(path));
        };
        _screenAsk.Click += async (_, _) => await AskAboutScreenAsync();
        _screenQuestion.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                await AskAboutScreenAsync();
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(_screenQuestion, "Question about the screen");
        Closed += (_, _) => _screenCts?.Cancel();
        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                _screenPicture,
                _screenNote,
                _screenQuestion,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _screenAsk, choose } },
                _screenAnswer,
            },
        };
    }

    private void ShowScreen(string? path, string? note)
    {
        _screen = path;
        _screenAsk.IsEnabled = path is not null;
        _screenNote.Text = path is null
            ? "Save a state while you play and its picture appears here, or choose any screenshot of the game. The picture and your question are sent to the AI chosen in Settings."
            : note + " It and your question are sent to the AI chosen in Settings.";
        _screenPicture.IsVisible = false;
        if (path is null)
            return;
        try
        {
            using var file = File.OpenRead(path);
            _screenPicture.Source = Avalonia.Media.Imaging.Bitmap.DecodeToHeight(file, 300);
            _screenPicture.IsVisible = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
        }
    }

    private async System.Threading.Tasks.Task AskAboutScreenAsync()
    {
        if (_services is null || _game is null || _screen is not { } path || !_screenAsk.IsEnabled)
            return;
        _screenAsk.IsEnabled = false;
        _screenCts?.Cancel();
        var cts = _screenCts = new System.Threading.CancellationTokenSource();
        try
        {
            var ai = _services.AiJson();
            _screenAnswer.Text = $"{ai.Name} is looking at the picture…";
            var png = await System.Threading.Tasks.Task.Run(() => ScreenHelp.Prepare(path), cts.Token);
            if (png is null)
            {
                _screenAnswer.Text = "That file couldn't be read as a picture.";
                return;
            }
            var title = _game.Title;
            var machine = PlatformCatalog.Get(_game.PlatformId).Name;
            var platform = _game.PlatformId;
            var question = _screenQuestion.Text ?? "";
            _screenAnswer.Text = await System.Threading.Tasks.Task.Run(() => ScreenHelp.AskAsync(ai, title, machine, question, png, cts.Token, platform), cts.Token)
                + "\n\nThis is the AI's own reading of the picture and can be wrong.";
        }
        catch (Mania.Common.Ai.AiChatException e)
        {
            _screenAnswer.Text = e.Message;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _screenAsk.IsEnabled = true;
        }
    }

    private async void Attach_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose the game's manual" });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            _manual = path;
            ShowManual();
        }
    }

    /// <summary>Looks for the game's manual online, downloads it into the library and attaches it.</summary>
    private async void Find_Click(object? sender, RoutedEventArgs e)
    {
        if (_services is null || _game is null)
            return;
        FindButton.IsEnabled = false;
        try
        {
            _manualNote = "Looking in " + ManualLibrary.SourceName + "…";
            ShowManual();
            var entry = await _services.Manuals.FindAsync(_game);
            if (entry is null)
            {
                _manualNote = $"There is no manual for this game in {ManualLibrary.SourceName}. If you have one, attach it below.";
                ShowManual();
                return;
            }
            var size = entry.Size / 1024.0 / 1024.0;
            var progress = new Progress<double>(p =>
            {
                _manualNote = $"Downloading {entry.File} ({size:0.#} MB): {p:P0}";
                ShowManual();
            });
            var path = await _services.Manuals.DownloadAsync(_game.PlatformId, entry, progress);
            _manual = path;
            _manualNote = "From " + ManualLibrary.SourceName + ".";
            // Kept at once, so it isn't lost if the window is closed from its corner.
            _services.Db.SaveGameNote(_game.Id, _services.Db.GetGameNote(_game.Id).Notes, path);
        }
        catch (ManualException problem)
        {
            _manualNote = problem.Message;
        }
        finally
        {
            FindButton.IsEnabled = true;
            ShowManual();
        }
    }

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        _manualNote = null;
        _manual = null;
        ShowManual();
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        if (_services is not null && _game is not null && !_inGame)
            _services.Db.SaveGameNote(_game.Id, _notes.Text, _manual);
        Close();
    }
}

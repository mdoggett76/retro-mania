using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using RetroMania.App.Services;
using RetroMania.App.ViewModels;

namespace RetroMania.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        PadNavigation.Attach(this, PadPage);
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not SettingsViewModel vm)
            return;
        vm.PickFolder = PickFolderAsync;
        vm.RestartToUpdate = updates =>
        {
            // Closed while it was downloading: the status bar offers the restart instead.
            if (!IsVisible)
                return;
            _save = true;
            Close();
            Program.RestartToUpdate(updates);
        };
        vm.Confirm = (title, heading, body, yes) => MessageWindow.AskAsync(this, title, heading, body, yes);
        foreach (var row in vm.Emulators)
        {
            row.PickFolder = PickFolderAsync;
            row.PickFirmware = async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose the PS Vita system software files",
                    AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType("PS Vita system software") { Patterns = ["*.PUP", "*.pup"] }],
                });
                return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            };
        }
        Skills.Content = new Mania.Common.Ai.Pages.SkillsPage(vm.SkillsHost());
        vm.Themes.Confirm = (title, heading, body, yes) => MessageWindow.AskAsync(this, title, heading, body, yes);
        vm.Themes.AskNewTheme = (themes, preferred) => NewThemeWindow.AskAsync(this, themes, preferred);
        vm.Themes.OpenEditor = (theme, isNew) =>
        {
            // The editor works on the main window, so Settings steps aside and comes back afterwards.
            EditRequest = (theme, isNew);
            Close();
        };
        vm.Themes.PickSaveFile = async name =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export a theme",
                SuggestedFileName = name,
                DefaultExtension = "rmtheme",
                FileTypeChoices = [ThemeFiles],
            });
            return file?.TryGetLocalPath();
        };
        vm.Themes.PickOpenFile = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import a theme", FileTypeFilter = [ThemeFiles] });
            return files.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
        };
    }

    /// <summary>The wizard's steps, in order, by the name of the Settings section each one shows.</summary>
    public static readonly string[] WizardSteps = ["Library", "Emulators", "Artwork and info", "Stores", "AI Engine", "Achievements", "Bezels"];

    private bool _wizard;

    /// <summary>Set when Settings closed because the setup wizard was asked for.</summary>
    public bool WizardRequest { get; private set; }

    /// <summary>
    /// Turns this window into the first-run setup wizard: the same pages as Settings, only the basic ones,
    /// in the wizard's order, with Back and Next. Call before showing it.
    /// </summary>
    public void BeWizard()
    {
        _wizard = true;
        Title = "Set up Retro Mania";
        Heading.Text = "Welcome to Retro Mania";
        WizardIntro.IsVisible = true;
        // There are no games to look through yet: only the choices are asked for.
        DupesScan.IsVisible = false;
        var pages = Tabs.Items.OfType<TabItem>().ToList();
        Tabs.Items.Clear();
        foreach (var step in WizardSteps)
        {
            if (pages.FirstOrDefault(p => p.Header as string == step) is { } page)
                Tabs.Items.Add(page);
        }
        Tabs.SelectedIndex = 0;
        Tabs.SelectionChanged += (_, _) => ShowStep();
        BackButton.IsVisible = true;
        NextButton.IsVisible = true;
        DoneButton.Classes.Remove("primary");
        DoneButton.Classes.Add("outline");
        DoneButton.Content = "Skip the rest";
        CancelButton.IsVisible = false;
        ToolTip.SetTip(DoneButton, "Closes the wizard. What you have set so far is kept, and everything is in Settings.");
        ShowStep();
        // With a controller plugged in the wizard says how to work it, and starts on its first choice.
        // A controller may be plugged in, or found, a moment after the wizard opens.
        var said = false;
        void SayHow()
        {
            if (said || !PadNavigation.AnyPad)
                return;
            said = true;
            WizardIntro.Text += "\n\n" + PadNavigation.Hint;
            NextButton.Focus(Avalonia.Input.NavigationMethod.Tab);
        }
        void Changed(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(SayHow);
        Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(SayHow, Avalonia.Threading.DispatcherPriority.Loaded);
        if (PadNavigation.Controllers is { } pads)
        {
            pads.PadsChanged += Changed;
            Closed += (_, _) => pads.PadsChanged -= Changed;
        }
    }

    /// <summary>The controller's page buttons: the wizard's Back and Next, or the section before and after in Settings. B goes back a step.</summary>
    private bool PadPage(PadAction action)
    {
        var back = action is PadAction.PagePrevious or PadAction.Cancel;
        if (_wizard)
        {
            if (back)
                Back_Click(this, new RoutedEventArgs());
            else
                Next_Click(this, new RoutedEventArgs());
            return true;
        }
        if (action == PadAction.Cancel)
        {
            Close();
            return true;
        }
        var count = Tabs.Items.Count;
        if (count > 0)
            Tabs.SelectedIndex = Math.Clamp(Tabs.SelectedIndex + (back ? -1 : 1), 0, count - 1);
        return true;
    }

    private void ShowStep()
    {
        if (!_wizard)
            return;
        var step = Tabs.SelectedIndex;
        var count = Tabs.Items.Count;
        if (step < 0)
            return;
        StepText.Text = $"Step {step + 1} of {count}: {(Tabs.SelectedItem as TabItem)?.Header}";
        BackButton.IsEnabled = step > 0;
        var last = step == count - 1;
        NextButton.Content = last ? "Finish" : "Next";
        DoneButton.IsVisible = !last;
    }

    private void Next_Click(object? sender, RoutedEventArgs e)
    {
        if (Tabs.SelectedIndex >= Tabs.Items.Count - 1)
            Close();
        else
            Tabs.SelectedIndex++;
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (Tabs.SelectedIndex > 0)
            Tabs.SelectedIndex--;
    }

    private void Wizard_Click(object? sender, RoutedEventArgs e)
    {
        WizardRequest = true;
        Close();
    }

    /// <summary>Set when Settings closed because a theme is to be opened in the theme editor.</summary>
    public (RetroMania.Core.Themes.Theme Theme, bool IsNew)? EditRequest { get; private set; }

    /// <summary>Opens on the Themes tab, with this theme picked when it is there.</summary>
    public void ShowThemes(string? themeId)
    {
        if (this.GetLogicalDescendants().OfType<TabControl>().FirstOrDefault(t => t.Classes.Contains("settings")) is { } tabs)
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Header as string == "Themes");
        if (themeId is not null && DataContext is SettingsViewModel vm)
            vm.Themes.Select(themeId);
    }

    private static readonly FilePickerFileType ThemeFiles = new("Retro Mania theme") { Patterns = ["*.rmtheme"] };

    private async System.Threading.Tasks.Task<string?> PickFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return picked.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
    }

    /// <summary>True when what was typed and ticked is to be kept: Save, the wizard, or a step on to the theme editor.</summary>
    private bool _save;

    private void Done_Click(object? sender, RoutedEventArgs e)
    {
        _save = true;
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        (DataContext as SettingsViewModel)?.Remember();
    }

    /// <summary>The window has no title bar, so it is moved by its heading.</summary>
    private void Heading_PointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private async void ChooseSources_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        await vm.ChooseSourcesAsync(async (conflict, others) =>
        {
            var choice = new SourceChoiceViewModel(conflict, others);
            var window = new SourceChoiceWindow { DataContext = choice };
            await window.ShowDialog(this);
            return window.Continue ? choice.Answer : null;
        });
    }

    private async void AddMediaFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && await PickFolderAsync("Choose a folder that holds your artwork and videos") is { } path)
            vm.AddMediaFolder(path);
    }

    private async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Back up the Retro Mania library",
            SuggestedFileName = $"Retro Mania backup {System.DateTime.Now:yyyy-MM-dd}.zip",
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("Retro Mania backup") { Patterns = ["*.zip"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;
        try
        {
            var result = await System.Threading.Tasks.Task.Run(() => vm.Backup(path));
            await MessageWindow.ShowAsync(this, "Backup saved", "Your library is backed up",
                $"Saved to {result.ZipPath}\n\nThese instructions are also saved beside it as \"{System.IO.Path.GetFileName(result.InstructionsPath)}\", and inside the backup.\n\n{result.Instructions}");
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            await MessageWindow.ShowAsync(this, "Backup failed", "The backup could not be saved", ex.Message);
        }
    }

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restore a Retro Mania backup",
            FileTypeFilter = [new FilePickerFileType("Retro Mania backup") { Patterns = ["*.zip"] }],
        });
        if (files.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is not { } path)
            return;
        RetroMania.Core.Library.BackupManifest manifest;
        try
        {
            manifest = RetroMania.Core.Library.LibraryBackup.ReadManifest(path);
        }
        catch (System.IO.InvalidDataException ex)
        {
            await MessageWindow.ShowAsync(this, "Restore", "This backup can't be restored", ex.Message);
            return;
        }
        var sure = await MessageWindow.AskAsync(this, "Restore library",
            "Replace your library with this backup?",
            $"Backup made on {manifest.CreatedAt:d MMMM yyyy, HH:mm} on \"{manifest.Computer}\" by Retro Mania {manifest.AppVersion}, with {manifest.Games:N0} games.\n\n"
            + "Your current games list, favourites, play history, categories and settings are replaced by the ones in the backup. No game files, artwork, BIOS files or save states are deleted.\n\n"
            + "Retro Mania will restart and then list anything you still need to copy from the old PC.",
            "Yes, restore this backup");
        if (!sure)
            return;
        try
        {
            vm.Restore(path);
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException or System.IO.InvalidDataException)
        {
            await MessageWindow.ShowAsync(this, "Restore", "The backup could not be restored", ex.Message);
        }
    }

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;
        var sure = await MessageWindow.AskAsync(this, "Reset Retro Mania",
            "Reset Retro Mania to how it was when first installed?",
            "This empties your library (games list, favourites, play history and categories) and puts every setting back to its default, "
            + "including emulator folders, controller and arcade choices and your ScreenScraper login.\n\n"
            + "Your game files, downloaded artwork and videos, BIOS files, save states and the emulators Retro Mania installed are not deleted. "
            + "Retro Mania will restart and then list what is still on your PC and where.\n\n"
            + "This cannot be undone.",
            "Yes, reset Retro Mania");
        if (sure)
            vm.ResetEverything();
    }

    protected override void OnClosed(System.EventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
        {
            // Only Save keeps the changes; the wizard keeps each step as it goes, as does opening the theme editor.
            if (_save || _wizard || EditRequest is not null || WizardRequest)
                vm.SaveMetadataSettings();
            else
                vm.CancelChanges();
            vm.Detach();
        }
        base.OnClosed(e);
    }
}

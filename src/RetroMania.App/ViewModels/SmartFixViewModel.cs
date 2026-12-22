using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Library;

namespace RetroMania.App.ViewModels;

/// <summary>One problem on the Smart Fix screen, with a tick box when Retro Mania can fix it.</summary>
public partial class FindingRow(Finding finding, Action changed) : ObservableObject
{
    public Finding Finding { get; } = finding;
    public string Title => Finding.Title;
    public string Detail => Finding.Detail;
    public string Count => Finding.Count.ToString("N0");
    public IReadOnlyList<string> Examples => Finding.Examples;
    public bool HasExamples => Finding.Examples.Count > 0;
    public bool CanFix => Finding.CanFix;
    public bool AdviceOnly => !Finding.CanFix;

    /// <summary>What the fix does, or for a problem only the user can put right, where to go.</summary>
    public string Action => Finding.FixLabel ?? Finding.Advice ?? "";

    /// <summary>Fixes that take entries out of the library start unticked, so they are always a choice.</summary>
    [ObservableProperty]
    public partial bool IsChecked { get; set; } = finding.CanFix && finding.Id is not (SmartFix.Copies or SmartFix.Gone);

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>Smart Fix: scans the library for problems and applies the fixes the user ticks.</summary>
public partial class SmartFixViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly SmartFix _fix;

    public SmartFixViewModel(AppServices services)
    {
        _services = services;
        _fix = services.SmartFix();
    }

    public ObservableCollection<FindingRow> Findings { get; } = [];

    /// <summary>What the fixes applied so far did, one line each.</summary>
    public ObservableCollection<string> Done { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyPropertyChangedFor(nameof(AllClear))]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AllClear))]
    public partial bool Scanned { get; set; }

    public bool HasDone => Done.Count > 0;

    public bool AllClear => Scanned && !Busy && Findings.Count == 0;

    /// <summary>True once a fix has changed the library, so the main window knows to reload.</summary>
    public bool Changed { get; private set; }

    private bool NotBusy() => !Busy;

    private bool CanFix() => !Busy && Findings.Any(f => f.IsChecked);

    [RelayCommand(CanExecute = nameof(NotBusy))]
    public async Task ScanAsync()
    {
        Busy = true;
        try
        {
            Status = "Getting the list of BIOS files…";
            try
            {
                await _services.Bios.LoadAsync();
            }
            catch (Exception)
            {
                // Offline with no saved list: the BIOS check finds nothing, the rest still runs.
            }
            var progress = new Progress<string>(s => Status = s);
            var found = await Task.Run(() => _fix.Scan(progress));
            Findings.Clear();
            foreach (var f in found)
                Findings.Add(new FindingRow(f, FixCommand.NotifyCanExecuteChanged));
            Scanned = true;
            var fixable = found.Count(f => f.CanFix);
            // Posted, so it lands after the last progress line.
            Dispatcher.UIThread.Post(() => Status = found.Count == 0 ? ""
                : $"{found.Count} {(found.Count == 1 ? "kind of problem" : "kinds of problem")} found. "
                  + (fixable == 0 ? "None can be fixed from here." : $"{fixable} can be fixed from here: tick the ones you want and press Fix selected."),
                DispatcherPriority.Background);
        }
        finally
        {
            Busy = false;
            OnPropertyChanged(nameof(AllClear));
        }
    }

    [RelayCommand(CanExecute = nameof(CanFix))]
    private async Task FixAsync()
    {
        var chosen = Findings.Where(f => f.IsChecked).Select(f => f.Finding.Id).ToList();
        Busy = true;
        try
        {
            foreach (var id in chosen)
            {
                Status = "Fixing…";
                var did = await Task.Run(() => _fix.Apply(id));
                if (did.Length > 0)
                    Done.Add(did);
            }
            Changed = true;
            OnPropertyChanged(nameof(HasDone));
            if (chosen.Contains(SmartFix.Info) || chosen.Contains(SmartFix.Media))
                _services.Metadata.Wake();
        }
        finally
        {
            Busy = false;
        }
        await ScanAsync();
    }
}

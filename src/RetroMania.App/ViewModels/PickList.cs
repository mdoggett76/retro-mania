using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RetroMania.App.ViewModels;

/// <summary>One line of a drop-down list that takes several ticks.</summary>
public sealed partial class PickItem(string name, Action changed) : ViewModelBase
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>
/// A drop-down list where several lines can be ticked, such as machines or years. With nothing ticked it
/// means all of them. The button shows what is ticked: the names while they are few, then a count.
/// </summary>
public sealed partial class PickList(string all, string many, Action changed) : ViewModelBase
{
    private bool _quiet;

    public ObservableCollection<PickItem> Items { get; } = [];

    /// <summary>The names ticked, in the list's order. Empty means no narrowing.</summary>
    public IReadOnlyList<string> Chosen => Items.Where(i => i.IsOn).Select(i => i.Name).ToList();

    public bool HasChoice => Items.Any(i => i.IsOn);

    public string Summary
    {
        get
        {
            var chosen = Chosen;
            return chosen.Count == 0 ? all : chosen.Count <= 2 ? string.Join(", ", chosen) : $"{chosen.Count} {many}";
        }
    }

    /// <summary>Sets the lines on offer, keeping the ticks of names that are still there.</summary>
    public void SetItems(IEnumerable<string> names)
    {
        var kept = Chosen.ToHashSet(StringComparer.Ordinal);
        _quiet = true;
        Items.Clear();
        foreach (var name in names)
            Items.Add(new PickItem(name, Ticked) { IsOn = kept.Contains(name) });
        _quiet = false;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasChoice));
    }

    [RelayCommand]
    private void Clear()
    {
        if (!HasChoice)
            return;
        _quiet = true;
        foreach (var item in Items)
            item.IsOn = false;
        _quiet = false;
        Ticked();
    }

    private void Ticked()
    {
        if (_quiet)
            return;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasChoice));
        changed();
    }
}

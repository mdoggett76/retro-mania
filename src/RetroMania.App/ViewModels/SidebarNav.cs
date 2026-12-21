using System;
using System.Threading.Tasks;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RetroMania.App.ViewModels;

/// <summary>One row of the sidebar list: a heading that folds a group away, or something to pick.</summary>
public abstract class NavRow : ObservableObject
{
    /// <summary>How far the row is set in, to show which group it belongs to.</summary>
    public Thickness Indent { get; set; }

    /// <summary>Headings fold their group away when pressed; they are never selected.</summary>
    public virtual bool IsHeading => false;
}

/// <summary>A heading over rows that can be folded away: a category (Platforms, Stores) or a maker within one.</summary>
public sealed partial class NavHeading(string key, string name, bool isCategory) : NavRow
{
    /// <summary>Remembered between runs, so a folded group stays folded.</summary>
    public string Key { get; } = key;

    public string Name { get; } = name;

    /// <summary>A top-level category (in capitals) rather than a maker inside one.</summary>
    public bool IsCategory { get; } = isCategory;

    public bool IsMaker => !IsCategory;

    public override bool IsHeading => true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArrowAngle), nameof(ToggleName))]
    public partial bool IsExpanded { get; set; } = true;

    /// <summary>The maker's logo, once downloaded; a tile with the maker's first letter shows until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon), nameof(ShowInitial))]
    public partial Avalonia.Media.Imaging.Bitmap? Icon { get; set; }

    public bool HasIcon => Icon is not null;

    public bool ShowInitial => IsMaker && Icon is null;

    public string Initial { get; } = name.Length > 0 ? name[..1].ToUpperInvariant() : "";

    /// <summary>Games under a maker, shown beside its name.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    /// <summary>The arrow points down when open and right when folded.</summary>
    public double ArrowAngle => IsExpanded ? 0 : -90;

    public string ToggleName => (IsExpanded ? "Fold away " : "Show ") + Name;
}

/// <summary>One thing the right-click menu of a sidebar row can do for that row's games.</summary>
/// <param name="Confirm">Asked first, when the action is a big one; null to go straight ahead.</param>
public sealed record GroupAction(string Label, Func<Task> Run, string? Confirm = null);

/// <summary>One kind of thing a search looks for, with its tick box.</summary>
public sealed partial class SearchKindItem(string key, string name, bool isOn) : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsOn { get; set; } = isOn;
}

/// <summary>A part of the library that isn't a machine: everything, favourites, recently played.</summary>
public sealed partial class SectionItem(string name, Core.Data.LibrarySection section) : NavRow
{
    public string Name { get; } = name;

    /// <summary>How many games the row holds, where that is shown (the All row).</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    public Core.Data.LibrarySection Section { get; } = section;
}

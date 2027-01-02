using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.Core.Metadata;

namespace RetroMania.App.ViewModels;

/// <summary>One source in an order of sources: its tick, and whether it can be used as things are set up.</summary>
public partial class SourceRow(string kind, string? name = null) : ViewModelBase
{
    public string Kind { get; } = kind;

    public string Name { get; } = name ?? SourceKind.NameOf(kind);

    /// <summary>What the user chose. Kept while the source can't be used, so the tick comes back when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Ticked))]
    public partial bool On { get; set; }

    /// <summary>False when the source can't be used yet: no login, or no AI engine that can do the job.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Ticked))]
    public partial bool Available { get; set; } = true;

    /// <summary>What the source is, or what it needs before it can be ticked.</summary>
    [ObservableProperty]
    public partial string Hint { get; set; } = "";

    /// <summary>The tick as shown: a source that can't be used is never shown ticked.</summary>
    public bool Ticked
    {
        get => On && Available;
        set
        {
            if (Available)
                On = value;
        }
    }
}

/// <summary>The sources for media or for info, or the kinds of picture to show, as a list the user ticks and drags into order, best first.</summary>
public partial class SourceListViewModel : ViewModelBase
{
    /// <param name="order">The order to start from.</param>
    /// <param name="name">What each entry is called; the names of the sources when left out.</param>
    public SourceListViewModel(SourceOrder order, System.Func<string, string>? name = null)
    {
        foreach (var kind in order.Order)
            Rows.Add(new SourceRow(kind, name?.Invoke(kind)) { On = order.Uses(kind) });
    }

    public ObservableCollection<SourceRow> Rows { get; } = [];

    public SourceRow? Row(string kind) => Rows.FirstOrDefault(r => r.Kind == kind);

    /// <summary>The order as it stands, with the ticks the user chose.</summary>
    public SourceOrder Order => new(Rows.Select(r => r.Kind).ToList(), Rows.Where(r => r.On).Select(r => r.Kind));

    /// <summary>Puts a source at a place in the list, 0 being the top. A place outside the list is the nearest end.</summary>
    public void Move(SourceRow row, int to)
    {
        var from = Rows.IndexOf(row);
        to = System.Math.Clamp(to, 0, Rows.Count - 1);
        if (from >= 0 && from != to)
            Rows.Move(from, to);
    }

    [RelayCommand]
    private void MoveUp(SourceRow row) => Move(row, Rows.IndexOf(row) - 1);

    [RelayCommand]
    private void MoveDown(SourceRow row) => Move(row, Rows.IndexOf(row) + 1);
}

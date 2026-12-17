using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroMania.App.Services;
using RetroMania.Core.Data;

namespace RetroMania.App.ViewModels;

/// <summary>One kind of artwork or video the user can switch on or off.</summary>
public sealed partial class MediaTypeOption(MediaTypeChoices owner, string type, bool isChecked) : ObservableObject
{
    public string Type { get; } = type;
    public string Name { get; } = MediaType.Describe(type);

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = isChecked;

    partial void OnIsCheckedChanged(bool value) => owner.Save();
}

/// <summary>The kinds of artwork and video to fetch, saved as soon as one is ticked or unticked.</summary>
public sealed class MediaTypeChoices
{
    private readonly AppServices _services;

    public MediaTypeChoices(AppServices services)
    {
        _services = services;
        var chosen = services.MediaTypes;
        Options = MediaType.All.Select(t => new MediaTypeOption(this, t, chosen.Contains(t))).ToList();
    }

    public IReadOnlyList<MediaTypeOption> Options { get; }

    internal void Save()
    {
        if (Options is null)
            return;
        _services.MediaTypes = Options.Where(o => o.IsChecked).Select(o => o.Type).ToHashSet();
        _services.Metadata.Wake();
    }
}

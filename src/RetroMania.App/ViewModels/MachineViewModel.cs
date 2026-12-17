using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>The machine panel shown above the games when a platform is picked.</summary>
public sealed partial class MachineViewModel : ViewModelBase
{
    public MachineViewModel(PlatformInfo info, MachineFacts facts, int gamesInLibrary)
    {
        Name = info.Name;
        Maker = info.Maker;
        Years = facts.Years;
        CreatedBy = facts.CreatedBy;
        GamesReleased = facts.GamesReleased;
        InLibrary = gamesInLibrary.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
    }

    public string Name { get; }
    public string Maker { get; }
    public string Years { get; }
    public string CreatedBy { get; }
    public string GamesReleased { get; }
    public string InLibrary { get; }

    [ObservableProperty]
    public partial Bitmap? Picture { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    [ObservableProperty]
    public partial string Credit { get; set; } = "";

    [ObservableProperty]
    public partial string? ArticleUrl { get; set; }

    public void Show(MachineDetails? details, Bitmap? picture)
    {
        Picture = picture;
        if (details is null)
        {
            Description = "The picture and description download the first time you open this machine while online.";
            return;
        }
        Description = details.Description;
        Credit = details.ImageCredit;
        ArticleUrl = details.ArticleUrl;
    }

    /// <summary>Loads a downloaded machine picture at the given width, or null if it isn't there.</summary>
    public static Task<Bitmap?> LoadPictureAsync(string path, int width) => Task.Run(() =>
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var fs = File.OpenRead(path);
            return (Bitmap?)Bitmap.DecodeToWidth(fs, width, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    });
}

using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace RetroMania.App.Views;

/// <summary>Shown while Retro Mania checks for updates and loads the library; the status line says which.</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    /// <summary>Draws the splash frame by frame into a folder as numbered pictures, to make a video from.</summary>
    public void SaveFrames(string folder, int seconds, int perSecond)
    {
        Directory.CreateDirectory(folder);
        using var target = new RenderTargetBitmap(new PixelSize((int)Width, (int)Height));
        for (var i = 0; i < seconds * perSecond; i++)
        {
            Scene.FixedTime = (double)i / perSecond;
            target.Render(Picture);
            using var file = File.Create(Path.Combine(folder, $"f{i:0000}.png"));
            target.Save(file, new PngBitmapEncoderOptions());
        }
        Scene.FixedTime = null;
    }

    public string Status
    {
        get => StatusText.Text ?? "";
        set => StatusText.Text = value;
    }
}

using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace RetroMania.App.Views;

/// <summary>Year in Review: shows the picture of a period's play and saves it as a PNG.</summary>
public partial class ReviewWindow : Window
{
    private readonly byte[] _png = [];
    private readonly string _name = "Retro Mania";

    public ReviewWindow()
    {
        InitializeComponent();
    }

    public ReviewWindow(byte[] png, string name) : this()
    {
        _png = png;
        _name = name;
        using var stream = new MemoryStream(png);
        Picture.Source = new Bitmap(stream);
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save your Year in Review",
            SuggestedFileName = _name + ".png",
            DefaultExtension = "png",
            FileTypeChoices = [FilePickerFileTypes.ImagePng],
        });
        if (file is null)
            return;
        try
        {
            await using var to = await file.OpenWriteAsync();
            await to.WriteAsync(_png);
            Status.Text = "Saved to " + (file.TryGetLocalPath() ?? file.Name) + ".";
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Status.Text = "The picture couldn't be saved: " + problem.Message;
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

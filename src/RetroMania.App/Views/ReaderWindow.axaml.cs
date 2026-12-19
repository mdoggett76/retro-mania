using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using RetroMania.Core.Collections;

namespace RetroMania.App.Views;

/// <summary>
/// Shows a scanned magazine or book (a comic-book archive) a page at a time. Arrow keys, Page Up/Down and
/// Space turn the page, Home and End go to the ends, F switches between the whole page and its full width.
/// </summary>
public partial class ReaderWindow : Window
{
    private readonly ComicBook? _book;
    private int _page;
    private int _request;
    private bool _fitWidth;

    public ReaderWindow()
    {
        InitializeComponent();
    }

    public ReaderWindow(string path, string title, int startPage) : this()
    {
        Title = title;
        Heading.Text = title;
        try
        {
            _book = ComicBook.Open(path);
        }
        catch (IOException e)
        {
            ShowNote(e.Message);
        }
        if (_book is { PageCount: 0 })
            ShowNote("This file has no pages that can be shown.");
        _page = _book is { PageCount: > 0 } ? Math.Clamp(startPage, 0, _book.PageCount - 1) : 0;
        Scroller.SizeChanged += (_, _) => Layout();
        Opened += (_, _) => _ = ShowPageAsync();
        Closed += (_, _) =>
        {
            (PageImage.Source as IDisposable)?.Dispose();
            _book?.Dispose();
        };
    }

    /// <summary>The page showing (counted from 0), so the reader can open there next time.</summary>
    public int Page => _page;

    private void ShowNote(string text)
    {
        Note.Text = text;
        Note.IsVisible = true;
        PageText.Text = "";
        PreviousButton.IsEnabled = NextButton.IsEnabled = FitButton.IsEnabled = false;
    }

    private async Task ShowPageAsync()
    {
        if (_book is not { PageCount: > 0 } book)
            return;
        var request = ++_request;
        var index = _page;
        PageText.Text = $"Page {index + 1} of {book.PageCount}";
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index < book.PageCount - 1;
        Bitmap? bitmap = null;
        string? problem = null;
        try
        {
            bitmap = await Task.Run(() =>
            {
                using var stream = new MemoryStream(book.ReadPage(index));
                // Scans can be far larger than any screen; 2,400 across stays sharp at full width.
                return Bitmap.DecodeToWidth(stream, 2400, BitmapInterpolationMode.HighQuality);
            });
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
            problem = $"Page {index + 1} can't be shown: {e.Message}";
        }
        if (request != _request)
        {
            bitmap?.Dispose();
            return;
        }
        var old = PageImage.Source as IDisposable;
        PageImage.Source = bitmap;
        old?.Dispose();
        Note.Text = problem;
        Note.IsVisible = problem is not null;
        Scroller.Offset = default;
        Layout();
    }

    /// <summary>Sizes the page to the window: all of it, or its full width with the rest a scroll away.</summary>
    private void Layout()
    {
        var view = Scroller.Bounds.Size;
        if (view.Width < 1 || view.Height < 1)
            return;
        if (_fitWidth)
        {
            PageImage.Width = Math.Max(100, view.Width - 24);
            PageImage.Height = double.NaN;
            PageImage.MaxHeight = double.PositiveInfinity;
            Scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        else
        {
            PageImage.Width = double.NaN;
            PageImage.Height = view.Height;
            PageImage.MaxHeight = view.Height;
            Scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
        FitButton.Content = _fitWidth ? "Whole page" : "Fit width";
    }

    private void Go(int page)
    {
        if (_book is not { PageCount: > 0 } book)
            return;
        var target = Math.Clamp(page, 0, book.PageCount - 1);
        if (target == _page)
            return;
        _page = target;
        _ = ShowPageAsync();
    }

    private void Previous_Click(object? sender, RoutedEventArgs e) => Go(_page - 1);
    private void Next_Click(object? sender, RoutedEventArgs e) => Go(_page + 1);
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void Fit_Click(object? sender, RoutedEventArgs e)
    {
        _fitWidth = !_fitWidth;
        Scroller.Offset = default;
        Layout();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right or Key.PageDown or Key.Space:
                Go(_page + 1);
                break;
            case Key.Left or Key.PageUp or Key.Back:
                Go(_page - 1);
                break;
            case Key.Home:
                Go(0);
                break;
            case Key.End:
                Go(int.MaxValue - 1);
                break;
            case Key.F:
                Fit_Click(null, e);
                break;
            case Key.Escape:
                Close();
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }
}

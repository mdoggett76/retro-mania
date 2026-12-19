using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using RetroMania.Core.Collections;

namespace RetroMania.App.Views;

/// <summary>
/// Plays a soundtrack album: the music files in the album's folder, in order, one after another. Space pauses,
/// the arrow keys change track, Esc stops and closes.
/// </summary>
public partial class SoundtrackWindow : Window
{
    private readonly IReadOnlyList<string> _tracks = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private MediaPlayer? _player;
    private Media? _media;
    private int _index = -1;
    private bool _choosing;
    private bool _previewsWereSuspended;

    public SoundtrackWindow()
    {
        InitializeComponent();
    }

    public SoundtrackWindow(string playlist, string title) : this()
    {
        Title = title;
        Heading.Text = title;
        var folder = Path.GetDirectoryName(playlist) ?? "";
        _tracks = ExoMediaPack.Tracks(folder);
        TrackList.ItemsSource = _tracks.Select(Path.GetFileNameWithoutExtension).ToList();
        LoadCover(folder);
        _timer.Tick += (_, _) => ShowTime();
        Opened += (_, _) =>
        {
            // Video previews are stopped while an album plays: they share the app's sound, muted.
            _previewsWereSuspended = VideoSnap.Suspended;
            VideoSnap.Suspended = true;
            if (_tracks.Count == 0)
                ShowNote("This album has no music files that can be played.");
            else
                Play(0);
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            VideoSnap.Suspended = _previewsWereSuspended;
            var player = _player;
            var media = _media;
            _player = null;
            _media = null;
            // Stopping waits for the audio to finish, so it is done off the window's thread.
            Task.Run(() =>
            {
                player?.Stop();
                player?.Dispose();
                media?.Dispose();
            });
        };
    }

    private void LoadCover(string folder)
    {
        var file = new[] { "cover.jpg", "cover.png", "folder.jpg", "front.jpg" }.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists);
        if (file is null)
            return;
        try
        {
            using var stream = File.OpenRead(file);
            Cover.Source = Bitmap.DecodeToWidth(stream, 440);
            Cover.IsVisible = true;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
        }
    }

    private void ShowNote(string text)
    {
        Note.Text = text;
        Note.IsVisible = true;
        PreviousButton.IsEnabled = PauseButton.IsEnabled = NextButton.IsEnabled = false;
    }

    private void Play(int index)
    {
        if (index < 0 || index >= _tracks.Count)
        {
            // Past the last track: the album is finished.
            NowPlaying.Text = "Finished";
            PauseButton.IsEnabled = false;
            _timer.Stop();
            return;
        }
        if (VideoSnap.SharedVlc is not { } vlc)
        {
            ShowNote("The music player could not start on this PC.");
            return;
        }
        if (_player is null)
        {
            _player = new MediaPlayer(vlc);
            // VLC raises this on its own thread, and must not be called back from it.
            _player.EndReached += (_, _) => Dispatcher.UIThread.Post(() => Play(_index + 1));
            // Windows keeps one mute switch for the whole app, and the muted video previews leave it on.
            // It can only be turned off once sound is running, so do it as each track starts.
            _player.Playing += (_, _) => Dispatcher.UIThread.Post(Unmute);
        }
        _index = index;
        var old = _media;
        _media = new Media(vlc, new Uri(_tracks[index]));
        _player.Play(_media);
        old?.Dispose();
        _choosing = true;
        TrackList.SelectedIndex = index;
        _choosing = false;
        NowPlaying.Text = Path.GetFileNameWithoutExtension(_tracks[index]);
        PauseButton.Content = "Pause";
        PauseButton.IsEnabled = true;
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index < _tracks.Count - 1;
        _timer.Start();
    }

    private void Unmute()
    {
        if (_player is not { } player)
            return;
        player.Mute = false;
        if (player.Volume != 100)
            player.Volume = 100;
    }

    private void ShowTime()
    {
        // A preview that started while the album plays would mute the app again.
        if (_player is { Mute: true, IsPlaying: true })
            Unmute();
        if (_player is not { } player)
            return;
        var length = player.Length;
        var time = player.Time;
        Progress.Value = length > 0 ? Math.Clamp((double)time / length, 0, 1) : 0;
        TimeText.Text = length > 0 ? $"{Clock(time)} / {Clock(length)}" : "";
    }

    private static string Clock(long milliseconds)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void TrackList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_choosing && TrackList.SelectedIndex >= 0 && TrackList.SelectedIndex != _index)
            Play(TrackList.SelectedIndex);
    }

    private void Previous_Click(object? sender, RoutedEventArgs e) => Play(Math.Max(0, _index - 1));

    private void Next_Click(object? sender, RoutedEventArgs e)
    {
        if (_index < _tracks.Count - 1)
            Play(_index + 1);
    }

    private void Pause_Click(object? sender, RoutedEventArgs e)
    {
        if (_player is not { } player)
            return;
        var playing = player.IsPlaying;
        player.SetPause(playing);
        PauseButton.Content = playing ? "Play" : "Pause";
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Space when e.Source is not Button:
                Pause_Click(null, e);
                break;
            case Key.Right:
                Next_Click(null, e);
                break;
            case Key.Left:
                Previous_Click(null, e);
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }
}

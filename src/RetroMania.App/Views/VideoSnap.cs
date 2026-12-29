using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace RetroMania.App.Views;

/// <summary>
/// Plays a game's video snap, on a loop, a moment after the game is picked. VLC draws each frame into
/// memory and the control paints it like a picture, so artwork and text can sit on top of it.
/// </summary>
public sealed class VideoSnap : Control
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<VideoSnap, string?>(nameof(Source));

    public static readonly StyledProperty<bool> IsMutedProperty =
        AvaloniaProperty.Register<VideoSnap, bool>(nameof(IsMuted), true);

    public static readonly StyledProperty<Stretch> StretchProperty =
        AvaloniaProperty.Register<VideoSnap, Stretch>(nameof(Stretch), Stretch.UniformToFill);

    /// <summary>True while the video shows a picture, so the screenshot under it can be hidden.</summary>
    public static readonly DirectProperty<VideoSnap, bool> IsPlayingProperty =
        AvaloniaProperty.RegisterDirect<VideoSnap, bool>(nameof(IsPlaying), v => v.IsPlaying);

    private static readonly object VlcLock = new();
    private static System.Threading.Tasks.Task<LibVLC?>? _vlcTask;
    private static readonly List<VideoSnap> Live = [];
    private static bool _suspended;

    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private Session? _session;
    private WriteableBitmap? _bitmap;
    private bool _isPlaying;

    public VideoSnap()
    {
        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            Start();
        };
        ClipToBounds = true;
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool IsMuted
    {
        get => GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public Stretch Stretch
    {
        get => GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set => SetAndRaise(IsPlayingProperty, ref _isPlaying, value);
    }

    /// <summary>Stops every video while a game is being played, and lets them start again afterwards.</summary>
    public static bool Suspended
    {
        get => _suspended;
        set
        {
            _suspended = value;
            foreach (var v in Live.ToArray())
            {
                if (value)
                    v.Stop();
                else
                    v.Restart();
            }
        }
    }

    /// <summary>The app's one media engine, for other players (the soundtrack player). Null when it can't start.</summary>
    internal static LibVLC? SharedVlc => VlcAsync().GetAwaiter().GetResult();

    /// <summary>
    /// Starts the media engine in the background. Its first start reads every one of its plug-ins from disk,
    /// which takes several seconds: done on the window's own thread, that froze the window just after it opened.
    /// </summary>
    public static void Warm() => _ = VlcAsync();

    /// <summary>The media engine, started once on a background thread. Null when it can't start.</summary>
    private static System.Threading.Tasks.Task<LibVLC?> VlcAsync()
    {
        lock (VlcLock)
        {
            return _vlcTask ??= System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    LibVLCSharp.Shared.Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                    return new LibVLC("--no-video-title-show", "--quiet", "--no-osd", "--no-snapshot-preview");
                }
                catch (Exception e) when (e is VLCException or DllNotFoundException or BadImageFormatException or InvalidOperationException)
                {
                    return null;
                }
            });
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Live.Add(this);
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Live.Remove(this);
        Stop();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
            Restart();
        else if (change.Property == IsMutedProperty && _session is { } session)
            session.Player.Mute = IsMuted;
        else if (change.Property == IsVisibleProperty && !IsVisible)
            Stop();
        else if (change.Property == IsVisibleProperty)
            Restart();
    }

    private void Restart()
    {
        Stop();
        if (!_suspended && IsVisible && VisualRoot is not null && Source is { } path && File.Exists(path))
            _delay.Start(); // half a second, so scrolling through games doesn't start a video for each
    }

    private async void Start()
    {
        if (Source is not { } path)
            return;
        // The engine may still be starting: the window carries on, and the video begins once it is ready.
        var vlc = await VlcAsync();
        if (vlc is null || _session is not null || _suspended || !IsVisible || VisualRoot is null || Source != path)
            return;
        _session = new Session(this, vlc, path, IsMuted);
    }

    private void Stop()
    {
        _delay.Stop();
        var session = _session;
        _session = null;
        IsPlaying = false;
        session?.Close();
        InvalidateVisual();
    }

    /// <summary>One playback: VLC's player and the memory it draws into.</summary>
    private sealed class Session
    {
        private readonly VideoSnap _owner;
        private readonly Media _media;
        private readonly object _lock = new();
        private IntPtr _buffer;
        private byte[]? _frame;
        private int _width, _height;
        private bool _ready;

        public MediaPlayer Player { get; }

        public Session(VideoSnap owner, LibVLC vlc, string path, bool muted)
        {
            _owner = owner;
            _media = new Media(vlc, new Uri(path));
            _media.AddOption(":input-repeat=65535");
            Player = new MediaPlayer(_media) { Mute = muted, EnableHardwareDecoding = true };
            Player.SetVideoFormatCallbacks(VideoFormat, CleanupVideo);
            Player.SetVideoCallbacks(LockFrame, null, DisplayFrame);
            Player.Play();
        }

        public void Close()
        {
            // Stopping waits for VLC's threads, which may be posting a frame: don't block the UI on it.
            System.Threading.Tasks.Task.Run(() =>
            {
                Player.Stop();
                Player.Dispose();
                _media.Dispose();
                lock (_lock)
                {
                    if (_buffer != IntPtr.Zero)
                        Marshal.FreeHGlobal(_buffer);
                    _buffer = IntPtr.Zero;
                }
            });
        }

        // VLC's threads.

        private uint VideoFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
            pitches = width * 4;
            lines = height;
            lock (_lock)
            {
                _width = (int)width;
                _height = (int)height;
                if (_buffer != IntPtr.Zero)
                    Marshal.FreeHGlobal(_buffer);
                _buffer = Marshal.AllocHGlobal((int)(pitches * lines));
                _frame = new byte[pitches * lines];
            }
            return 1;
        }

        private void CleanupVideo(ref IntPtr opaque)
        {
        }

        private IntPtr LockFrame(IntPtr opaque, IntPtr planes)
        {
            Marshal.WriteIntPtr(planes, _buffer);
            return IntPtr.Zero;
        }

        private void DisplayFrame(IntPtr opaque, IntPtr picture)
        {
            lock (_lock)
            {
                if (_buffer == IntPtr.Zero || _frame is null)
                    return;
                Marshal.Copy(_buffer, _frame, 0, _frame.Length);
                _ready = true;
            }
            Dispatcher.UIThread.Post(() => _owner.ShowFrame(this), DispatcherPriority.Render);
        }

        /// <summary>Copies the latest frame into the bitmap. UI thread.</summary>
        public bool CopyTo(ref WriteableBitmap? bitmap)
        {
            lock (_lock)
            {
                if (!_ready || _frame is null || _width == 0)
                    return false;
                if (bitmap is null || bitmap.PixelSize.Width != _width || bitmap.PixelSize.Height != _height)
                {
                    bitmap?.Dispose();
                    bitmap = new WriteableBitmap(new PixelSize(_width, _height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                }
                using (var fb = bitmap.Lock())
                {
                    var row = _width * 4;
                    for (var y = 0; y < _height; y++)
                        Marshal.Copy(_frame, y * row, fb.Address + y * fb.RowBytes, row);
                }
                _ready = false;
                return true;
            }
        }
    }

    private void ShowFrame(Session session)
    {
        if (session != _session || !session.CopyTo(ref _bitmap))
            return;
        IsPlaying = true;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!IsPlaying || _bitmap is null)
            return;
        var source = new Size(_bitmap.PixelSize.Width, _bitmap.PixelSize.Height);
        var bounds = new Rect(Bounds.Size);
        var scale = Stretch == Stretch.Uniform
            ? Math.Min(bounds.Width / source.Width, bounds.Height / source.Height)
            : Math.Max(bounds.Width / source.Width, bounds.Height / source.Height);
        var size = source * scale;
        var dest = new Rect((bounds.Width - size.Width) / 2, (bounds.Height - size.Height) / 2, size.Width, size.Height);
        context.DrawImage(_bitmap, new Rect(source), dest);
    }
}

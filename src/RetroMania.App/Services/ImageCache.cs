using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace RetroMania.App.Services;

/// <summary>
/// Loads artwork off the UI thread and keeps the most recently used pictures in memory, so
/// scrolling back over the grid doesn't decode the same covers again.
/// </summary>
public sealed class ImageCache(string dataFolder, int capacity = 600)
{
    private readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Image)>> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<(string Key, Bitmap Image)> _order = new();
    private readonly Dictionary<string, Task<Bitmap?>> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _decoders = new(Math.Max(2, Environment.ProcessorCount / 2));
    private readonly Lock _lock = new();

    public string DataFolder { get; } = dataFolder;

    /// <summary>A picture already in memory, or null.</summary>
    public Bitmap? Peek(string relativePath, int? width = null)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(Key(relativePath, width), out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                return node.Value.Image;
            }
        }
        return null;
    }

    /// <summary>Loads a picture stored relative to the data folder, optionally decoded at a smaller width.</summary>
    public Task<Bitmap?> LoadAsync(string relativePath, int? width = null)
    {
        var key = Key(relativePath, width);
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
                return Task.FromResult<Bitmap?>(node.Value.Image);
            if (_loading.TryGetValue(key, out var pending))
                return pending;
            var task = DecodeAsync(key, Path.Combine(DataFolder, relativePath), width);
            _loading[key] = task;
            return task;
        }
    }

    private async Task<Bitmap?> DecodeAsync(string key, string path, int? width)
    {
        await _decoders.WaitAsync().ConfigureAwait(false);
        Bitmap? image = null;
        try
        {
            image = await Task.Run(() =>
            {
                using var fs = File.OpenRead(path);
                return width is { } w ? Bitmap.DecodeToWidth(fs, w, BitmapInterpolationMode.HighQuality) : new Bitmap(fs);
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            image = null;
        }
        finally
        {
            _decoders.Release();
        }

        lock (_lock)
        {
            _loading.Remove(key);
            if (image is not null)
            {
                _map[key] = _order.AddFirst((key, image));
                while (_order.Count > capacity)
                {
                    // Old covers are dropped from the cache but not disposed: a tile on screen may still show one.
                    _map.Remove(_order.Last!.Value.Key);
                    _order.RemoveLast();
                }
            }
        }
        return image;
    }

    private static string Key(string relativePath, int? width) => width is { } w ? $"{relativePath}@{w}" : relativePath;
}

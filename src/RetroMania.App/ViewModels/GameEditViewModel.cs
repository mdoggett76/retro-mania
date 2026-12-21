using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Import;
using RetroMania.Core.Metadata;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

/// <summary>One kind of picture, or the video, in the edit window: what the game has now and what it will have.</summary>
public sealed partial class EditMediaViewModel(string type, string label, string hint) : ViewModelBase
{
    public string Type { get; } = type;
    public string Label { get; } = label;
    public string Hint { get; } = hint;
    public bool IsVideo => Type == MediaType.Video;

    /// <summary>The file chosen to replace it, not yet saved.</summary>
    public string? NewFile { get; private set; }

    /// <summary>True when what the game has is to be taken off.</summary>
    public bool Removed { get; private set; }

    [ObservableProperty]
    public partial Bitmap? Picture { get; set; }

    /// <summary>What the game has, in words: where it came from, or the file chosen.</summary>
    [ObservableProperty]
    public partial string State { get; set; } = "None";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowVideoMark))]
    public partial bool HasOne { get; set; }

    public bool ShowVideoMark => IsVideo && HasOne;

    public void Choose(string file, Bitmap? picture)
    {
        NewFile = file;
        Removed = false;
        Picture = picture;
        HasOne = true;
        State = Path.GetFileName(file) + " (yours, saved when you press Save)";
    }

    [RelayCommand]
    private void Remove()
    {
        NewFile = null;
        Removed = true;
        Picture = null;
        HasOne = false;
        State = "None";
    }
}

/// <summary>
/// Edit a game's details and its pictures and video by hand, for a game the look-up couldn't match or got wrong.
/// What is saved here is kept: later look-ups leave the details and the user's own media alone.
/// </summary>
public sealed partial class GameEditViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly GameRecord _game;

    public GameEditViewModel(AppServices services, GameRecord game)
    {
        _services = services;
        _game = game;
        PlatformName = (PlatformCatalog.Find(game.PlatformId) ?? PlatformCatalog.All[0]).Name;
        Title = game.Title;
        Year = game.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
        Publisher = game.Publisher ?? "";
        Developer = game.Developer ?? "";
        Genre = game.Genre ?? "";
        Players = game.Players?.ToString(CultureInfo.InvariantCulture) ?? "";
        Description = game.Description ?? "";
        WasEdited = game.IsEdited;
        Media =
        [
            new(MediaType.BoxFront, "Cover", "The box art shown on the game's tile"),
            new(MediaType.Snap, "Screenshot", "The picture on the game info card"),
            new(MediaType.Title, "Title screen", "Shown on the card when there is no screenshot"),
            new(MediaType.Video, "Video", "Plays on the game info card"),
        ];
        _ = LoadMediaAsync();
    }

    public string PlatformName { get; }
    public IReadOnlyList<EditMediaViewModel> Media { get; }

    /// <summary>True when the game already carries hand edits, so they can be undone.</summary>
    public bool WasEdited { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string Year { get; set; }

    [ObservableProperty]
    public partial string Publisher { get; set; }

    [ObservableProperty]
    public partial string Developer { get; set; }

    [ObservableProperty]
    public partial string Genre { get; set; }

    [ObservableProperty]
    public partial string Players { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial string Problem { get; set; } = "";

    /// <summary>True once something was saved or undone, so the card is drawn again.</summary>
    public bool Saved { get; private set; }

    private async Task LoadMediaAsync()
    {
        var media = await Task.Run(() => _services.Db.GetMedia(_game.Id));
        foreach (var row in Media)
        {
            if (media.FirstOrDefault(m => m.Type == row.Type) is not { } have)
                continue;
            row.HasOne = true;
            row.State = have.Source == MediaRecord.Yours ? "Yours" : "From " + have.Source;
            if (!row.IsVideo)
                row.Picture = await _services.Images.LoadAsync(have.Thumb ?? have.File, 300);
            else
                row.State += " · " + Path.GetFileName(have.File);
        }
    }

    /// <summary>A picture or video the user picked for one of the rows.</summary>
    public void Choose(EditMediaViewModel row, string file)
    {
        Problem = "";
        if (row.IsVideo)
        {
            if (!ImageStore.VideoExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                Problem = "Choose a video file: " + string.Join(", ", ImageStore.VideoExtensions.Select(e => e[1..])) + ".";
            else
                row.Choose(file, null);
            return;
        }
        try
        {
            using var stream = File.OpenRead(file);
            row.Choose(file, Bitmap.DecodeToWidth(stream, 300));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NullReferenceException)
        {
            Problem = Path.GetFileName(file) + " isn't a picture Retro Mania can read. Choose a PNG, JPEG, WebP, GIF or BMP.";
        }
    }

    /// <summary>Saves the details and the media changes. False, with <see cref="Problem"/> set, when something is wrong.</summary>
    public bool Save()
    {
        Problem = "";
        var title = Title.Trim();
        if (title.Length == 0)
        {
            Problem = "The game needs a name.";
            return false;
        }
        int? year = null, players = null;
        if (Year.Trim().Length > 0)
        {
            if (!int.TryParse(Year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var y) || y < 1950 || y > DateTime.Now.Year + 1)
            {
                Problem = "The year should be four digits, such as 1987.";
                return false;
            }
            year = y;
        }
        if (Players.Trim().Length > 0)
        {
            if (!int.TryParse(Players.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) || p < 1 || p > 99)
            {
                Problem = "Players should be a number, such as 2.";
                return false;
            }
            players = p;
        }

        try
        {
            var store = new ImageStore(_services.Paths);
            var added = new List<MediaRecord>();
            foreach (var row in Media.Where(m => m.NewFile is not null))
            {
                var record = row.IsVideo
                    ? store.SaveVideo(row.NewFile!, _game.PlatformId, MediaRecord.Yours)
                    : store.Save(File.ReadAllBytes(row.NewFile!), _game.PlatformId, row.Type, MediaRecord.Yours);
                if (record is null)
                {
                    Problem = Path.GetFileName(row.NewFile) + " couldn't be read.";
                    return false;
                }
                added.Add(record);
            }
            foreach (var row in Media.Where(m => m.Removed))
                _services.Db.DeleteMedia(_game.Id, row.Type);
            _services.Db.SaveMedia(_game.Id, added);

            _game.Title = title;
            _game.SortTitle = GameName.MakeSortTitle(title);
            _game.Year = year;
            _game.Publisher = Blank(Publisher);
            _game.Developer = Blank(Developer);
            _game.Genre = Blank(Genre);
            _game.Players = players;
            _game.Description = Blank(Description);
            _services.Db.SaveEdits(_game);
            Saved = true;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = "The changes couldn't be saved: " + e.Message;
            return false;
        }
    }

    /// <summary>Drops the hand edits and the user's own media, and has the game looked up again.</summary>
    public void Undo()
    {
        _services.Db.ClearEdits(_game.Id);
        _services.Metadata.Prioritise(_game.Id);
        Saved = true;
    }

    private static string? Blank(string value) => value.Trim().Length == 0 ? null : value.Trim();
}

using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroMania.Core.Themes;

/// <summary>A theme that could not be read, saved or brought in, with a message fit to show.</summary>
public sealed class ThemeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The themes that ship with the app. They can't be changed; editing one starts from a copy.</summary>
public static class BuiltInThemes
{
    /// <summary>The themes Retro Mania has always come with.</summary>
    public static IReadOnlyList<Theme> Original { get; } =
    [
        NeonArcade(), DeepSea(), Ember(), SunsetStrip(), ForestCabinet(), GreenScreen(), Graphite(), GrapeSoda(),
        CrimsonGold(), Blueprint(), Daylight(),
    ];

    /// <summary>Every theme the user can't change: the original ones, then the Theme Mania ones.</summary>
    public static IReadOnlyList<Theme> All => [.. Original, .. ThemeManiaThemes.All];

    private static PaneRect R(PaneId pane, double x, double y, double w, double h) =>
        new() { Pane = pane, X = x, Y = y, W = w, H = h };

    private static Theme Made(string id, string name, ThemeColours colours, ThemeFonts fonts, List<PaneRect> placed) => new Theme
    {
        Id = id,
        BuiltIn = true,
        Name = name,
        Author = "Retro Mania",
        Colours = colours,
        Fonts = fonts,
        Placed = placed,
    }.Normalise();

    /// <summary>Dusk purples and orange. A tall featured game across the top, with machine info beside the games.</summary>
    public static Theme SunsetStrip() => Made("sunset-strip", "Sunset Strip",
        new ThemeColours { Background = "#1A1026", Panel = "#2A1838", Text = "#FBEFF2", Accent = "#FF8A3D", Accent2 = "#FF5C8A" },
        new ThemeFonts { Display = "Chakra Petch", Body = "Segoe UI" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 11),
            R(PaneId.Games, 0, 14, 35, 13), R(PaneId.Info, 35, 14, 13, 13),
        ]);

    /// <summary>Greens and amber. Machine info sits to the left of the games.</summary>
    public static Theme ForestCabinet() => Made("forest-cabinet", "Forest Cabinet",
        new ThemeColours { Background = "#0C1710", Panel = "#15261A", Text = "#EAF4E6", Accent = "#7BD66A", Accent2 = "#F2B84B" },
        new ThemeFonts { Display = "Trebuchet MS", Body = "Verdana" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10),
            R(PaneId.Info, 0, 13, 12, 14), R(PaneId.Games, 12, 13, 36, 14),
        ]);

    /// <summary>A green-on-black monitor. The featured game stands upright beside the navigation, with machine info under the games.</summary>
    public static Theme GreenScreen() => Made("green-screen", "Green Screen",
        new ThemeColours { Background = "#050A05", Panel = "#0B160B", Text = "#C8F7C5", Accent = "#39FF6A", Accent2 = "#B6FF3B" },
        new ThemeFonts { Display = "Consolas", Body = "Consolas" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 14, 24),
            R(PaneId.Games, 14, 3, 34, 14), R(PaneId.Info, 14, 17, 34, 10),
        ]);

    /// <summary>Charcoal greys with coral. The featured game is across the top, the games in the middle and machine info along the bottom.</summary>
    public static Theme Graphite() => Made("graphite", "Graphite",
        new ThemeColours { Background = "#121416", Panel = "#1D2125", Text = "#EEF1F4", Accent = "#FF6B6B", Accent2 = "#74C0FC" },
        new ThemeFonts { Display = "Georgia", Body = "Segoe UI" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 48, 10),
            R(PaneId.Games, 0, 13, 48, 8), R(PaneId.Info, 0, 21, 48, 6),
        ]);

    /// <summary>Purple and lime. The games come first, then machine info, with the featured game upright down the right.</summary>
    public static Theme GrapeSoda() => Made("grape-soda", "Grape Soda",
        new ThemeColours { Background = "#160B24", Panel = "#241238", Text = "#F3EAFB", Accent = "#B5F23D", Accent2 = "#C77DFF" },
        new ThemeFonts { Display = "Bahnschrift", Body = "Inter" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 24, 24), R(PaneId.Info, 24, 3, 10, 24),
            R(PaneId.Featured, 34, 3, 14, 24),
        ]);

    /// <summary>Deep red and gold. The games come first, with the featured game across the bottom.</summary>
    public static Theme CrimsonGold() => Made("crimson-gold", "Crimson and Gold",
        new ThemeColours { Background = "#170709", Panel = "#270D11", Text = "#FBEDE6", Accent = "#F5C542", Accent2 = "#FF5A5F" },
        new ThemeFonts { Display = "Georgia", Body = "Trebuchet MS" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Games, 0, 3, 36, 14),
            R(PaneId.Info, 36, 3, 12, 14), R(PaneId.Featured, 0, 17, 48, 10),
        ]);

    /// <summary>Navy with pale blue lines. The featured game is upright down the whole right side, beside the menu bar.</summary>
    public static Theme Blueprint() => Made("blueprint", "Blueprint",
        new ThemeColours { Background = "#0A1830", Panel = "#112548", Text = "#E8F1FF", Accent = "#6CB6FF", Accent2 = "#FFD43B" },
        new ThemeFonts { Display = "Bahnschrift", Body = "Verdana" },
        [
            R(PaneId.TitleBar, 0, 0, 34, 3), R(PaneId.Games, 0, 3, 34, 15), R(PaneId.Info, 0, 18, 34, 9),
            R(PaneId.Featured, 34, 0, 14, 27),
        ]);

    /// <summary>
    /// A light theme: warm paper and white panels with dark text. The soft accent and the warning colour are set
    /// by hand, since the ones worked out for dark themes are too pale to read on white.
    /// </summary>
    public static Theme Daylight() => Made("daylight", "Daylight",
        new ThemeColours
        {
            Background = "#F2EFE8",
            Panel = "#FFFFFF",
            Text = "#1E2430",
            Accent = "#C2410C",
            Accent2 = "#0F6CBD",
            Overrides = new() { ["MagentaSoft"] = "#9A3412", ["Danger"] = "#C81E1E" },
        },
        new ThemeFonts { Display = "Bahnschrift", Body = "Segoe UI" },
        [
            R(PaneId.TitleBar, 0, 0, 48, 3), R(PaneId.Featured, 0, 3, 34, 11),
            R(PaneId.Info, 34, 3, 14, 24), R(PaneId.Games, 0, 14, 34, 13),
        ]);

    /// <summary>The look Retro Mania has always had, shade for shade.</summary>
    public static Theme NeonArcade() => new Theme
    {
        Id = Theme.DefaultId,
        BuiltIn = true,
        Name = "Neon Arcade",
        Author = "Retro Mania",
        Colours = new ThemeColours
        {
            Overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Sidebar"] = "#0F0F1C",
                ["SidebarBorder"] = "#1F1F35",
                ["PanelBorder"] = "#25254A",
                ["Input"] = "#17172A",
                ["InputBorder"] = "#26263F",
                ["Hover"] = "#1A1A2E",
                ["SelectedNav"] = "#1D1A33",
                ["ChipBorder"] = "#2C2C48",
                ["Outline"] = "#3A3A60",
                ["TextBright"] = "#C9C9E3",
                ["TextNav"] = "#B9B9D6",
                ["TextSecondary"] = "#9A9ABD",
                ["TextMuted"] = "#8C8CB0",
                ["TextLabel"] = "#7C7CA0",
                ["MagentaSoft"] = "#FF7CC4",
                ["OnAccent"] = "#0B0B14",
                ["Placeholder"] = "#1B0F3A",
            },
        },
    }.Normalise();

    public static Theme DeepSea() => new Theme
    {
        Id = "deep-sea",
        BuiltIn = true,
        Name = "Deep Sea",
        Author = "Retro Mania",
        Colours = new ThemeColours { Background = "#06131A", Panel = "#0C222C", Text = "#E6F4F1", Accent = "#2DD4BF", Accent2 = "#FBBF24" },
        Fonts = new ThemeFonts { Display = "Bahnschrift", Body = "Segoe UI" },
    }.Normalise();

    public static Theme Ember() => new Theme
    {
        Id = "ember",
        BuiltIn = true,
        Name = "Ember",
        Author = "Retro Mania",
        Colours = new ThemeColours { Background = "#140C0A", Panel = "#221512", Text = "#F6EBE4", Accent = "#FF7A2F", Accent2 = "#FFD166" },
    }.Normalise();
}

/// <summary>
/// The themes on this PC: the built-in ones, and the user's own, each a folder under the library's Themes
/// folder holding theme.json and any pictures. A theme travels as one .rmtheme file (a zip of that folder).
/// </summary>
public sealed class ThemeStore(string folder)
{
    public const string FileName = "theme.json";
    public const string PackageExtension = ".rmtheme";

    /// <summary>Pictures a theme may carry. Nothing else is kept when a theme is brought in.</summary>
    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".webp"];
    private const long MaxPictureBytes = 20L << 20;
    private const int MaxPictures = 40;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Folder { get; } = folder;

    public string FolderOf(string id) => Path.Combine(Folder, id);

    /// <summary>Every theme, built-in ones first. A user theme that can't be read is left out.</summary>
    public IReadOnlyList<Theme> List()
    {
        ThemeManiaThemes.Reload();
        var all = BuiltInThemes.All.Select(t => t.Clone()).ToList();
        if (Directory.Exists(Folder))
        {
            foreach (var dir in Directory.EnumerateDirectories(Folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (File.Exists(Path.Combine(dir, FileName)))
                        all.Add(Read(dir));
                }
                catch (ThemeException)
                {
                }
            }
        }
        return all;
    }

    /// <summary>The theme with this id. Throws <see cref="ThemeException"/> when it is missing or can't be read.</summary>
    public Theme Load(string id)
    {
        if (BuiltInThemes.All.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } builtIn)
            return builtIn.Clone();
        if (!IsSafeId(id) || !File.Exists(Path.Combine(FolderOf(id), FileName)))
            throw new ThemeException($"The theme \"{id}\" is no longer on this PC.");
        return Read(FolderOf(id));
    }

    /// <summary>The theme with this id, or the default theme and the reason when it can't be used.</summary>
    public (Theme Theme, string? Problem) LoadOrDefault(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return (BuiltInThemes.NeonArcade(), null);
        try
        {
            return (Load(id), null);
        }
        catch (ThemeException e)
        {
            return (BuiltInThemes.NeonArcade(), e.Message);
        }
    }

    private static Theme Read(string dir)
    {
        try
        {
            var theme = JsonSerializer.Deserialize<Theme>(File.ReadAllText(Path.Combine(dir, FileName)), Json)
                ?? throw new ThemeException("The theme's file is empty.");
            if (theme.Format > Theme.CurrentFormat)
                throw new ThemeException($"The theme \"{theme.Name}\" was made with a newer Retro Mania. Update Retro Mania to use it.");
            theme.Id = Path.GetFileName(dir);
            theme.BuiltIn = false;
            theme.Group = ThemeManiaThemes.OriginalGroup;
            return theme.Normalise();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new ThemeException($"The theme in {Path.GetFileName(dir)} can't be read: {e.Message}", e);
        }
    }

    /// <summary>Saves a user theme, giving a new one a folder named after it. Returns the saved theme.</summary>
    public Theme Save(Theme theme)
    {
        if (theme.BuiltIn)
            throw new ThemeException("A built-in theme can't be changed. Make a copy and change that.");
        theme.Normalise();
        if (!IsSafeId(theme.Id))
            theme.Id = NewId(theme.Name);
        try
        {
            var dir = FolderOf(theme.Id);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, FileName);
            File.WriteAllText(file + ".new", JsonSerializer.Serialize(theme, Json));
            File.Move(file + ".new", file, overwrite: true);
            return theme;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme couldn't be saved: {e.Message}", e);
        }
    }

    /// <summary>
    /// Sets aside a folder for a theme that is being made and hasn't been saved yet, so pictures can go in it.
    /// Returns the theme's id. Until the theme is saved the folder holds no theme file and isn't listed.
    /// </summary>
    public string Reserve(string name)
    {
        var id = NewId(string.IsNullOrWhiteSpace(name) ? "theme" : name);
        try
        {
            Directory.CreateDirectory(FolderOf(id));
            return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme couldn't be made: {e.Message}", e);
        }
    }

    /// <summary>
    /// Copies a picture into a theme's folder to be drawn behind the panes. Returns the file's name in the
    /// folder, which is what the theme stores.
    /// </summary>
    public string AddPicture(string id, string file)
    {
        if (!IsSafeId(id))
            throw new ThemeException("Save the theme before giving it a picture.");
        if (!IsPicture(file))
            throw new ThemeException("A background picture must be a PNG, JPEG or WebP file.");
        try
        {
            if (new FileInfo(file).Length > MaxPictureBytes)
                throw new ThemeException("That picture is too large. Pick one under 20 MB.");
            Directory.CreateDirectory(FolderOf(id));
            var name = "background-" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + Path.GetExtension(file).ToLowerInvariant();
            File.Copy(file, Path.Combine(FolderOf(id), name), overwrite: true);
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The picture couldn't be copied: {e.Message}", e);
        }
    }

    /// <summary>Removes pictures in a theme's folder that the theme no longer uses.</summary>
    public void TidyPictures(Theme theme)
    {
        if (!IsSafeId(theme.Id) || !Directory.Exists(FolderOf(theme.Id)))
            return;
        foreach (var picture in Directory.EnumerateFiles(FolderOf(theme.Id), "background-*").Where(IsPicture))
        {
            if (!Path.GetFileName(picture).Equals(theme.BackgroundImage, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Delete(picture);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>A copy of a theme under a new name, with its pictures, saved as a user theme.</summary>
    public Theme Copy(Theme source, string name)
    {
        var copy = source.Clone();
        copy.BuiltIn = false;
        copy.Group = ThemeManiaThemes.OriginalGroup;
        copy.Id = "";
        copy.Name = name;
        copy.Author = "";
        Save(copy);
        if (!source.BuiltIn && IsSafeId(source.Id) && Directory.Exists(FolderOf(source.Id)))
        {
            foreach (var picture in Directory.EnumerateFiles(FolderOf(source.Id)).Where(IsPicture))
                File.Copy(picture, Path.Combine(FolderOf(copy.Id), Path.GetFileName(picture)), overwrite: true);
        }
        return copy;
    }

    /// <summary>Deletes a user theme's folder. Built-in themes stay.</summary>
    public void Delete(string id)
    {
        if (BuiltInThemes.All.Any(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            throw new ThemeException("A built-in theme can't be deleted.");
        if (!IsSafeId(id) || !Directory.Exists(FolderOf(id)))
            return;
        try
        {
            Directory.Delete(FolderOf(id), recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme couldn't be deleted: {e.Message}", e);
        }
    }

    /// <summary>Writes a theme and its pictures to one file that can be given to someone else.</summary>
    public void Export(Theme theme, string file)
    {
        try
        {
            if (File.Exists(file))
                File.Delete(file);
            using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
            var entry = zip.CreateEntry(FileName);
            using (var to = entry.Open())
                JsonSerializer.Serialize(to, theme.Clone().Normalise(), Json);
            if (!theme.BuiltIn && IsSafeId(theme.Id) && Directory.Exists(FolderOf(theme.Id)))
            {
                foreach (var picture in Directory.EnumerateFiles(FolderOf(theme.Id)).Where(IsPicture).Take(MaxPictures))
                    zip.CreateEntryFromFile(picture, Path.GetFileName(picture));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme couldn't be exported: {e.Message}", e);
        }
    }

    /// <summary>
    /// Brings in a theme file as a new user theme. Only the theme's settings and its pictures are taken, by
    /// file name alone, so a file from someone else can't put anything outside the theme's own folder.
    /// </summary>
    public Theme Import(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals(FileName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ThemeException("That file isn't a Retro Mania theme.");
            if (entry.Length > 1 << 20)
                throw new ThemeException("That theme's settings are too large to be real.");
            Theme theme;
            using (var from = entry.Open())
                theme = JsonSerializer.Deserialize<Theme>(from, Json) ?? throw new ThemeException("That theme is empty.");
            if (theme.Format > Theme.CurrentFormat)
                throw new ThemeException("That theme was made with a newer Retro Mania. Update Retro Mania to use it.");
            theme.Id = "";
            theme.BuiltIn = false;
            Save(theme);
            var kept = 0;
            foreach (var picture in zip.Entries)
            {
                var name = Path.GetFileName(picture.FullName.Replace('\\', '/'));
                // Top-level pictures only: no folders, nothing but pictures, nothing oversized.
                if (name.Length == 0 || name != picture.FullName || !IsPicture(name) || picture.Length > MaxPictureBytes || kept >= MaxPictures)
                    continue;
                picture.ExtractToFile(Path.Combine(FolderOf(theme.Id), name), overwrite: true);
                kept++;
            }
            return theme;
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new ThemeException($"That theme couldn't be brought in: {e.Message}", e);
        }
    }

    private static bool IsPicture(string file) => PictureExtensions.Contains(Path.GetExtension(file).ToLowerInvariant());

    /// <summary>An id is a plain folder name: letters, digits, dashes. Never a path.</summary>
    internal static bool IsSafeId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 60 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
        && BuiltInThemes.All.All(t => !t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private string NewId(string name)
    {
        var slug = new string(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (slug.Contains("--"))
            slug = slug.Replace("--", "-");
        if (slug.Length == 0)
            slug = "theme";
        if (slug.Length > 40)
            slug = slug[..40].Trim('-');
        var id = slug;
        for (var n = 2; !IsSafeId(id) || Directory.Exists(FolderOf(id)); n++)
            id = $"{slug}-{n}";
        return id;
    }
}

using System.Text;

namespace RetroMania.Core.Emulators;

/// <summary>
/// A minimal INI reader and writer that keeps every line it doesn't change, in order, so editing
/// one key never disturbs the rest of an emulator's settings file.
/// </summary>
public sealed class IniFile
{
    private readonly List<string> _lines;

    private IniFile(List<string> lines) => _lines = lines;

    public static IniFile Load(string path) =>
        new(File.Exists(path) ? File.ReadAllLines(path).ToList() : []);

    public static IniFile Parse(string text) => new(text.Replace("\r\n", "\n").Split('\n').ToList());

    public string? Get(string section, string key)
    {
        var (start, end) = FindSection(section);
        if (start < 0)
            return null;
        for (var i = start + 1; i < end; i++)
        {
            if (KeyOf(_lines[i]) is { } k && k.Equals(key, StringComparison.OrdinalIgnoreCase))
                return _lines[i][(_lines[i].IndexOf('=') + 1)..].Trim();
        }
        return null;
    }

    public void Set(string section, string key, string value)
    {
        var line = $"{key} = {value}";
        var (start, end) = FindSection(section);
        if (start < 0)
        {
            if (_lines.Count > 0 && _lines[^1].Length > 0)
                _lines.Add("");
            _lines.Add($"[{section}]");
            _lines.Add(line);
            return;
        }
        for (var i = start + 1; i < end; i++)
        {
            if (KeyOf(_lines[i]) is { } k && k.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                _lines[i] = line;
                return;
            }
        }
        // Insert after the section's last non-blank line.
        var at = end;
        while (at > start + 1 && string.IsNullOrWhiteSpace(_lines[at - 1]))
            at--;
        _lines.Insert(at, line);
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ToString(), new UTF8Encoding(false));
    }

    public override string ToString() => string.Join("\r\n", _lines) + "\r\n";

    private (int Start, int End) FindSection(string section)
    {
        var start = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var t = _lines[i].Trim();
            if (t.StartsWith('[') && t.EndsWith(']'))
            {
                if (start >= 0)
                    return (start, i);
                if (t[1..^1].Equals(section, StringComparison.OrdinalIgnoreCase))
                    start = i;
            }
        }
        return (start, _lines.Count);
    }

    private static string? KeyOf(string line)
    {
        var t = line.TrimStart();
        if (t.Length == 0 || t[0] is ';' or '#' or '[')
            return null;
        var eq = t.IndexOf('=');
        return eq > 0 ? t[..eq].Trim() : null;
    }
}

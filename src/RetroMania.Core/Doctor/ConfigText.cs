using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RetroMania.Core.Doctor;

/// <summary>The shape of an emulator's settings file.</summary>
public enum ConfigFormat
{
    /// <summary>[Section] then Name = Value (Dolphin, PCSX2).</summary>
    Ini,

    /// <summary>A Qt settings file: Name=Value, with Name\default=false beside a value that is not the default (Azahar).</summary>
    QtIni,

    /// <summary>[section] then name = value, a comment allowed after the value (Xenia, xemu).</summary>
    Toml,

    /// <summary>"Name: value" at the top, or indented under "Section:" (Vita3K, RPCS3).</summary>
    Yaml,

    /// <summary>Elements inside the root: Section/Name (Cemu).</summary>
    Xml,
}

/// <summary>
/// Reads and changes one value in an emulator's settings file, leaving every other line as it was. A section or
/// a value that is not there yet is added; the emulators fill in the rest when they next run.
/// </summary>
public static class ConfigText
{
    private static string Eol(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private static List<string> Lines(string text) => text.Length == 0 ? [] : [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];

    public static string? Get(string text, ConfigFormat format, string section, string name)
    {
        if (format == ConfigFormat.Xml)
            return Element(Parse(text), section, name, create: false)?.Value;
        var lines = Lines(text);
        var at = Find(lines, format, section, name, out _);
        if (at < 0)
            return null;
        var value = ValueOf(lines[at], format, name);
        // A Qt value marked as "use the default" is not in force.
        if (format == ConfigFormat.QtIni && Find(lines, format, section, name + "\\default", out _) is >= 0 and var flag
            && ValueOf(lines[flag], format, name + "\\default") == "true")
            return null;
        return value;
    }

    /// <summary>Sets a value, or takes it out when <paramref name="value"/> is null.</summary>
    public static string Set(string text, ConfigFormat format, string section, string name, string? value)
    {
        if (format == ConfigFormat.Xml)
        {
            var doc = Parse(text);
            if (value is null)
                Element(doc, section, name, create: false)?.Remove();
            else
                Element(doc, section, name, create: true)!.Value = value;
            return doc.Declaration is null ? doc.ToString() : doc.Declaration + Environment.NewLine + doc;
        }
        var eol = Eol(text);
        var lines = Lines(text);
        SetLine(lines, format, section, name, value);
        if (format == ConfigFormat.QtIni)
            SetLine(lines, format, section, name + "\\default", value is null ? null : "false");
        return string.Join(eol, lines);
    }

    /// <summary>Every value in a file, with the section and name <see cref="Get"/> finds it by. Lists, and values further in, are left out.</summary>
    public static IReadOnlyList<(string Section, string Name, string Value)> All(string text, ConfigFormat format)
    {
        var all = new List<(string Section, string Name, string Value)>();
        if (format == ConfigFormat.Xml)
        {
            void Into(XElement at, string path)
            {
                foreach (var same in at.Elements().GroupBy(e => e.Name.ToString()).Where(g => g.Count() == 1))
                {
                    var e = same.Single();
                    if (e.HasElements)
                        Into(e, path.Length == 0 ? same.Key : path + "/" + same.Key);
                    else
                        all.Add((path, same.Key, e.Value));
                }
            }
            Into(Parse(text).Root!, "");
            return all;
        }
        var section = "";
        foreach (var line in Lines(text))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or ';')
                continue;
            string name;
            if (format == ConfigFormat.Yaml)
            {
                var indent = line.Length - line.TrimStart(' ').Length;
                var colon = trimmed.IndexOf(':', StringComparison.Ordinal);
                if (indent is not (0 or 2) || colon <= 0 || trimmed[0] == '-')
                    continue;
                name = trimmed[..colon];
                if (indent == 0)
                    section = "";
                if (colon == trimmed.Length - 1)
                {
                    section = indent == 0 ? name : section;
                    continue;
                }
            }
            else
            {
                if (trimmed[0] == '[')
                {
                    section = trimmed.Trim('[', ']');
                    continue;
                }
                var eq = trimmed.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0)
                    continue;
                name = trimmed[..eq].Trim();
            }
            if (Get(text, format, section, name) is { } value && !all.Any(a => a.Section == section && a.Name == name))
                all.Add((section, name, value));
        }
        return all;
    }

    private static XDocument Parse(string text)
    {
        try
        {
            if (text.Trim().Length > 0)
                return XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
        }
        return new XDocument(new XElement("content"));
    }

    private static XElement? Element(XDocument doc, string section, string name, bool create)
    {
        var at = doc.Root!;
        foreach (var part in (section.Length == 0 ? name : section + "/" + name).Split('/'))
        {
            var next = at.Element(part);
            if (next is null)
            {
                if (!create)
                    return null;
                next = new XElement(part);
                at.Add(next);
            }
            at = next;
        }
        return at;
    }

    private static bool IsYamlKey(string line, string indent, string name) =>
        line.StartsWith(indent + name + ":", StringComparison.Ordinal) && (indent.Length == 0 || !line.StartsWith(indent + " ", StringComparison.Ordinal));

    /// <summary>The line holding the value, or -1; <paramref name="insertAt"/> is where it would go (-1 when its section is missing).</summary>
    private static int Find(List<string> lines, ConfigFormat format, string section, string name, out int insertAt)
    {
        insertAt = -1;
        if (format == ConfigFormat.Yaml)
        {
            if (section.Length == 0)
            {
                insertAt = lines.Count;
                return lines.FindIndex(l => IsYamlKey(l, "", name));
            }
            var head = lines.FindIndex(l => l.TrimEnd() == section + ":");
            if (head < 0)
                return -1;
            insertAt = head + 1;
            for (var i = head + 1; i < lines.Count && (lines[i].Length == 0 || lines[i][0] is ' ' or '#'); i++)
            {
                if (IsYamlKey(lines[i], "  ", name))
                    return i;
            }
            return -1;
        }
        var start = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.Ordinal));
        if (start < 0)
            return -1;
        insertAt = start + 1;
        var key = new Regex(@"^\s*" + Regex.Escape(name) + @"\s*=");
        for (var i = start + 1; i < lines.Count && !lines[i].TrimStart().StartsWith('['); i++)
        {
            if (key.IsMatch(lines[i]))
                return i;
        }
        return -1;
    }

    private static string ValueOf(string line, ConfigFormat format, string name)
    {
        if (format == ConfigFormat.Yaml)
            return line[(line.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1)..].Trim().Trim('"', '\'');
        var value = line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim();
        if (format == ConfigFormat.Toml)
        {
            if (value.StartsWith('"'))
            {
                var close = value.IndexOf('"', 1);
                return close > 0 ? value[1..close] : value.Trim('"');
            }
            var hash = value.IndexOf('#', StringComparison.Ordinal);
            return (hash >= 0 ? value[..hash] : value).Trim();
        }
        return value.Trim('"');
    }

    /// <summary>A TOML value as it is written: true, false and numbers bare, anything else in quotes.</summary>
    private static string Written(ConfigFormat format, string value) =>
        format == ConfigFormat.Toml && value is not ("true" or "false") && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? "\"" + value + "\""
            : value;

    private static void SetLine(List<string> lines, ConfigFormat format, string section, string name, string? value)
    {
        var at = Find(lines, format, section, name, out var insertAt);
        if (value is null)
        {
            if (at >= 0)
                lines.RemoveAt(at);
            return;
        }
        var indent = format == ConfigFormat.Yaml && section.Length > 0 ? "  " : "";
        var fresh = format switch
        {
            ConfigFormat.Yaml => $"{indent}{name}: {value}",
            ConfigFormat.QtIni => $"{name}={value}",
            _ => $"{name} = {Written(format, value)}",
        };
        if (at >= 0)
        {
            // A comment after a TOML value stays where it was.
            if (format == ConfigFormat.Toml && Regex.Match(lines[at], @"^(\s*[^=]+=\s*)(""[^""]*""|[^#\s]*)(.*)$") is { Success: true } m)
                fresh = m.Groups[1].Value + (m.Groups[2].Value.StartsWith('"') ? "\"" + value + "\"" : Written(format, value)) + m.Groups[3].Value;
            lines[at] = fresh;
            return;
        }
        if (insertAt < 0)
        {
            // The section is new: it goes at the end, after a blank line.
            if (lines.Count > 0 && lines[^1].Length == 0)
                lines.RemoveAt(lines.Count - 1);
            if (lines.Count > 0)
                lines.Add("");
            lines.Add(format == ConfigFormat.Yaml ? section + ":" : "[" + section + "]");
            lines.Add(fresh);
            lines.Add("");
            return;
        }
        if (format == ConfigFormat.Yaml && section.Length == 0 && lines.Count > 0 && lines[^1].Length == 0)
            insertAt = lines.Count - 1;
        lines.Insert(insertAt, fresh);
    }
}

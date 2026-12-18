using System.Text;

namespace RetroMania.Core.Stores;

/// <summary>
/// Valve's KeyValues text format, used by Steam's libraryfolders.vdf, appmanifest_*.acf and loginusers.vdf:
/// quoted keys followed by a quoted value or a { } block of more keys.
/// </summary>
public sealed class Vdf
{
    private readonly Dictionary<string, Vdf> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, Vdf> Children => _children;

    public IReadOnlyDictionary<string, string> Values => _values;

    public string? this[string key] => _values.GetValueOrDefault(key);

    public Vdf? Child(string key) => _children.GetValueOrDefault(key);

    public static Vdf Parse(string text)
    {
        var position = 0;
        return ParseBlock(text, ref position, top: true);
    }

    private static Vdf ParseBlock(string text, ref int i, bool top)
    {
        var node = new Vdf();
        while (true)
        {
            var key = Token(text, ref i);
            if (key is null || key == "}")
                return node;
            var value = Token(text, ref i);
            if (value is null)
                return node;
            if (value == "{")
                node._children[key] = ParseBlock(text, ref i, top: false);
            else
                node._values[key] = value;
        }
    }

    /// <summary>The next quoted string (unescaped), brace or bare word, or null at the end.</summary>
    private static string? Token(string text, ref int i)
    {
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
                i++;
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/')
                while (i < text.Length && text[i] != '\n')
                    i++;
            else
                break;
        }
        if (i >= text.Length)
            return null;
        if (text[i] is '{' or '}')
            return text[i++].ToString();
        var sb = new StringBuilder();
        if (text[i] == '"')
        {
            i++;
            while (i < text.Length && text[i] != '"')
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    i++;
                    sb.Append(text[i] switch { 'n' => '\n', 't' => '\t', var c => c });
                }
                else
                {
                    sb.Append(text[i]);
                }
                i++;
            }
            i++;
            return sb.ToString();
        }
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"'))
            sb.Append(text[i++]);
        return sb.ToString();
    }
}

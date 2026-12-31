using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Mania.Common.Ai;

namespace RetroMania.Core.Themes;

/// <summary>One pane as the AI placed it on the grid.</summary>
public sealed record DesignedPane(string Pane, double X, double Y, double W, double H, bool Visible);

/// <summary>
/// What the AI wants changed in a theme. Anything it leaves alone is null (or "keep"), so a follow-up request
/// such as "make the accent warmer" changes one colour and nothing else.
/// </summary>
public sealed record ThemeDesign
{
    /// <summary>A sentence or two, in plain words, on what was changed.</summary>
    public string Summary { get; init; } = "";

    public string? Background { get; init; }
    public string? Panel { get; init; }
    public string? Text { get; init; }
    public string? Accent { get; init; }
    public string? Accent2 { get; init; }
    public string? DisplayFont { get; init; }
    public string? BodyFont { get; init; }

    /// <summary>The name of a ready-made arrangement, "custom" for <see cref="Panes"/>, or null to keep the layout.</summary>
    public string? Arrangement { get; init; }

    public IReadOnlyList<DesignedPane> Panes { get; init; } = [];

    /// <summary>"auto", "screenshot" or "box", or null to keep.</summary>
    public string? FeaturedPicture { get; init; }

    /// <summary>Whether the featured game lists its save states, or null to keep.</summary>
    public bool? ShowSaves { get; init; }
}

/// <summary>An earlier request in the same editing session and what the AI said it did.</summary>
public sealed record DesignTurn(string Request, string Summary);

/// <summary>Designs or adjusts a theme from a description in plain words.</summary>
public interface IThemeDesigner
{
    string Name { get; }

    /// <summary>
    /// Asks for changes to a theme. <paramref name="bigScreen"/> says the colours and fonts given are Big
    /// Screen's own, where the layout isn't the AI's to change.
    /// </summary>
    Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct);
}

/// <summary>Why the AI couldn't design: not set up, not running, or a reply that made no sense.</summary>
public sealed class ThemeDesignException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The instructions and JSON schema every AI is given for theme design, and how a reply is checked and applied.</summary>
public static partial class ThemeDesignPrompt
{
    private static readonly string[] PaneNames = ["TitleBar", "Featured", "Games", "Info"];

    public static string Schema { get; } = BuildSchema();

    private static string BuildSchema()
    {
        static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode)v).ToArray());
        JsonObject Colour() => new() { ["type"] = new JsonArray("string", "null") };
        JsonObject OneOf(IEnumerable<string> values) => new() { ["type"] = "string", ["enum"] = Strings(values) };
        var fonts = ThemeFonts.Choices.Prepend("keep").ToList();
        var properties = new JsonObject
        {
            ["summary"] = new JsonObject { ["type"] = "string" },
            ["background"] = Colour(),
            ["panel"] = Colour(),
            ["text"] = Colour(),
            ["accent"] = Colour(),
            ["accent2"] = Colour(),
            ["display_font"] = OneOf(fonts),
            ["body_font"] = OneOf(fonts),
            ["arrangement"] = OneOf(ThemeLayouts.All.Select(a => a.Name).Prepend("custom").Prepend("keep")),
            ["panes"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["properties"] = new JsonObject
                    {
                        ["pane"] = OneOf(PaneNames),
                        ["x"] = new JsonObject { ["type"] = "number" },
                        ["y"] = new JsonObject { ["type"] = "number" },
                        ["w"] = new JsonObject { ["type"] = "number" },
                        ["h"] = new JsonObject { ["type"] = "number" },
                        ["visible"] = new JsonObject { ["type"] = "boolean" },
                    },
                    ["required"] = Strings(["pane", "x", "y", "w", "h", "visible"]),
                },
            },
            ["featured_picture"] = OneOf(["keep", "auto", "screenshot", "box"]),
            ["save_states"] = OneOf(["keep", "show", "hide"]),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
            ["required"] = Strings(properties.Select(p => p.Key).ToList()),
        }.ToJsonString();
    }

    /// <summary>The schema in the form Claude's structured output takes.</summary>
    public static Dictionary<string, JsonElement> ClaudeSchema()
    {
        using var doc = JsonDocument.Parse(Schema);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    public static string System(Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("""
            You are the designer inside the theme editor of Retro Mania, a Windows front end for retro video games.
            The user describes the look they want in plain words; you answer with changes to the theme as JSON only, matching the schema.
            The user will often follow up with small requests ("a bit darker", "swap the accents", "put the navigation on the right").
            Change ONLY what the request asks for or clearly implies. For everything else answer null (colours), "keep" (fonts, arrangement, options) and an empty panes list.
            A first, broad request ("a 1980s arcade look", "calm forest colours") should set all five colours and both fonts.

            COLOURS, each a six digit code such as "#1A2B3C":
            - background: behind everything. Themes are usually dark here, but a light theme is fine when asked for.
            - panel: boxes, cards and menus. A shade close to the background, slightly lighter on dark themes or slightly darker on light ones.
            - text: the main text. Lighter and dimmer text shades are worked out from it. It must contrast strongly with background and panel (at least 7 to 1).
            - accent: buttons, the selected item, highlights. Words on buttons are worked out to be readable on it.
            - accent2: headings in lists, links, the selected game. It is used as text on the background, so it must stand out from it (at least 4.5 to 1) and look different from accent.

            FONTS, by exact name:
            - "Chakra Petch": angular, technical, arcade and sci-fi. "Inter": clean modern sans serif, very readable.
            - "Segoe UI": the plain Windows look. "Bahnschrift": narrow, engineered, road-sign style. "Trebuchet MS": friendly and rounded, early 2000s.
            - "Verdana": wide and plain, easy to read small. "Georgia": a serif, bookish and classic. "Consolas": fixed width, terminal and code.
            display_font is for headings and game names; body_font is for lists, descriptions and buttons and should stay easy to read.
            """);
        if (bigScreen)
        {
            sb.AppendLine("""

                The user is editing BIG SCREEN, the full-screen view for a TV and a game pad. Only its colours and fonts are yours to change here:
                answer "keep" for arrangement, featured_picture and save_states, and an empty panes list.
                """);
        }
        else
        {
            sb.AppendLine("""

                LAYOUT. The navigation (search box and the list of machines, stores and lists) is always down the left of the window and is not yours to move.
                The rest of the window is the main display, which has four panes:
                - TitleBar: the menu bar with the page's name and the window's buttons. A flat strip 3 high, normally right across the top. Required.
                - Featured: the selected game's picture, details and Play button. Wide and short (about 9 to 10 high), or tall and narrow at a side (about 14 wide).
                - Games: the grid or list of games. The biggest pane. Required.
                - Info: facts about the selected machine. Narrow and tall at a side (about 12 wide), or wide and short along the bottom (about 7 high).
                To change the layout, prefer a ready-made arrangement by name:
                """);
            foreach (var a in ThemeLayouts.All)
                sb.AppendLine(inv, $"- \"{a.Name}\"");
            sb.AppendLine("""
                Only when none fits, answer arrangement "custom" and give all four panes in panes. Rules for a custom layout:
                - The grid covers the main display only: 48 columns by 27 rows; x and w count columns, y and h count rows; multiples of 0.5 only.
                - Panes must not overlap and must stay inside the grid. Together the visible panes should fill the whole grid with no holes.
                - Smallest sizes (w by h): TitleBar 16 by 3, Featured 10 by 7, Games 14 by 8, Info 8 by 5.
                - Featured and Info may be left out with visible false (still give them a rectangle). The other two must be visible.
                When the layout is not being changed, answer arrangement "keep" and an empty panes list.

                OPTIONS. featured_picture: "auto" (screenshot or video with the box art in front), "screenshot" (screenshot or video alone), "box" (box art alone).
                save_states: whether the featured game lists its save states ("show" or "hide").
                """);
        }
        sb.AppendLine().AppendLine(bigScreen ? "BIG SCREEN'S COLOURS AND FONTS NOW:" : "THE THEME NOW:");
        var c = bigScreen ? theme.BigScreen?.Colours ?? theme.Colours : theme.Colours;
        var f = bigScreen ? theme.BigScreen?.Fonts ?? theme.Fonts : theme.Fonts;
        sb.AppendLine(inv, $"background {c.Background}, panel {c.Panel}, text {c.Text}, accent {c.Accent}, accent2 {c.Accent2}");
        sb.AppendLine(inv, $"display_font \"{f.Display}\", body_font \"{f.Body}\"");
        if (!bigScreen)
        {
            var rects = theme.Placed ?? theme.AsSnapped(1208, 868);
            sb.AppendLine("panes: " + string.Join("; ", rects.Select(r =>
                string.Create(inv, $"{r.Pane} x {r.X:0.#} y {r.Y:0.#} w {r.W:0.#} h {r.H:0.#}{(r.Visible ? "" : " (not shown)")}"))));
            sb.AppendLine(inv, $"featured_picture {theme.Option(PaneId.Featured, Theme.PictureOption) ?? "auto"}, save_states {(theme.Option(PaneId.Featured, Theme.SavesOption) == "hide" ? "hide" : "show")}");
        }
        if (earlier.Count > 0)
        {
            sb.AppendLine().AppendLine("EARLIER IN THIS SESSION (already applied; the theme above is the result):");
            foreach (var turn in earlier.TakeLast(6))
                sb.AppendLine(inv, $"- The user asked: \"{turn.Request}\". You answered: {turn.Summary}");
        }
        sb.AppendLine().AppendLine("""
            summary: one or two short sentences in plain English telling the user what you changed, without colour codes.
            If the request asks for something you cannot change here (pictures, icons, sounds, text size, anything outside this list), change what you can and say so in the summary.
            """);
        return sb.ToString();
    }

    /// <summary>Reads the AI's JSON reply. Anything missing or odd is taken as "leave it alone".</summary>
    public static ThemeDesign Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ThemeDesignException("The AI gave no answer. Try again.");
        // Small models sometimes wrap the JSON in a code fence or a sentence.
        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start)
            throw new ThemeDesignException("The AI's answer wasn't understood. Try wording it another way.");
        try
        {
            using var doc = JsonDocument.Parse(json[start..(end + 1)]);
            var root = doc.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            string? Kept(string name) => Str(name) is { Length: > 0 } s && !s.Equals("keep", StringComparison.OrdinalIgnoreCase) ? s : null;
            var panes = new List<DesignedPane>();
            if (root.TryGetProperty("panes", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in list.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
                {
                    double Num(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
                    var name = p.TryGetProperty("pane", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                    var visible = !p.TryGetProperty("visible", out var vis) || vis.ValueKind != JsonValueKind.False;
                    panes.Add(new DesignedPane(name, Num("x"), Num("y"), Num("w"), Num("h"), visible));
                }
            }
            return new ThemeDesign
            {
                Summary = Str("summary") ?? "",
                Background = Str("background"),
                Panel = Str("panel"),
                Text = Str("text"),
                Accent = Str("accent"),
                Accent2 = Str("accent2"),
                DisplayFont = Kept("display_font"),
                BodyFont = Kept("body_font"),
                Arrangement = Kept("arrangement"),
                Panes = panes,
                FeaturedPicture = Kept("featured_picture"),
                ShowSaves = Kept("save_states")?.ToLowerInvariant() switch { "show" => true, "hide" => false, _ => null },
            };
        }
        catch (JsonException e)
        {
            throw new ThemeDesignException("The AI's answer wasn't understood. Try wording it another way.", e);
        }
    }

    [GeneratedRegex("^#?([0-9A-Fa-f]{6})$")]
    private static partial Regex HexColour();

    private static string? Hex(string? value) =>
        value is not null && HexColour().Match(value.Trim()) is { Success: true } m ? "#" + m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>
    /// Puts a design into a theme: colours and fonts into the sets given (the theme's own, or Big Screen's),
    /// and the layout and pane options into the theme when <paramref name="layout"/> allows. Everything is
    /// checked first; what can't be used is left as it was and named in the notes returned. The first value
    /// returned says whether anything changed at all.
    /// </summary>
    public static (bool Changed, IReadOnlyList<string> Notes) Apply(ThemeDesign design, Theme theme, ThemeColours colours, ThemeFonts fonts, bool layout)
    {
        var notes = new List<string>();
        var changed = false;

        var before = (colours.Background, colours.Panel, colours.Text, colours.Accent, colours.Accent2);
        colours.Background = Hex(design.Background) ?? colours.Background;
        colours.Panel = Hex(design.Panel) ?? colours.Panel;
        colours.Text = Hex(design.Text) ?? colours.Text;
        colours.Accent = Hex(design.Accent) ?? colours.Accent;
        colours.Accent2 = Hex(design.Accent2) ?? colours.Accent2;
        if (before != (colours.Background, colours.Panel, colours.Text, colours.Accent, colours.Accent2))
        {
            // Shades set by hand belong to the colours they were picked for.
            colours.Overrides.Clear();
            changed = true;
            if (Readable(colours))
                notes.Add("Some colours were nudged lighter or darker so everything stays readable.");
        }

        string? Font(string? name) => name is null ? null : ThemeFonts.Choices.FirstOrDefault(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (Font(design.DisplayFont) is { } display && display != fonts.Display)
            (fonts.Display, changed) = (display, true);
        if (Font(design.BodyFont) is { } body && body != fonts.Body)
            (fonts.Body, changed) = (body, true);

        if (!layout)
            return (changed, notes);

        if (design.Arrangement is { } arrangement)
        {
            if (ThemeLayouts.All.FirstOrDefault(a => a.Name.Equals(arrangement, StringComparison.OrdinalIgnoreCase)) is { } ready)
            {
                changed |= !Same(theme.Placed, ready.Panes);
                theme.Placed = ready.Copy();
            }
            else if (arrangement.Equals("custom", StringComparison.OrdinalIgnoreCase))
            {
                if (Placement(design.Panes, out var problem) is { } placed)
                {
                    changed |= !Same(theme.Placed, placed);
                    theme.Placed = placed;
                }
                else
                {
                    notes.Add($"The layout it suggested couldn't be used ({problem}), so the panes stay where they were.");
                }
            }
        }

        void Option(string name, string? value)
        {
            if ((theme.Option(PaneId.Featured, name) ?? "") == (value ?? ""))
                return;
            changed = true;
            if (value is null)
            {
                if (theme.Panes.TryGetValue(PaneId.Featured, out var options) && options.Remove(name) && options.Count == 0)
                    theme.Panes.Remove(PaneId.Featured);
                return;
            }
            if (!theme.Panes.TryGetValue(PaneId.Featured, out var all))
                theme.Panes[PaneId.Featured] = all = [];
            all[name] = value;
        }
        switch (design.FeaturedPicture?.ToLowerInvariant())
        {
            case "auto":
                Option(Theme.PictureOption, null);
                break;
            case "screenshot" or "box":
                Option(Theme.PictureOption, design.FeaturedPicture.ToLowerInvariant());
                break;
        }
        if (design.ShowSaves is { } saves)
            Option(Theme.SavesOption, saves ? null : "hide");
        return (changed, notes);
    }

    /// <summary>
    /// Moves the text and accent colours towards white (on a dark background) or black (on a light one) until
    /// they can be read on the background and panels. A safety net: small models pick lovely colours that
    /// can't be read. True when anything was moved.
    /// </summary>
    private static bool Readable(ThemeColours c)
    {
        var towards = ThemePalette.Luminance(c.Background) < 0.4 ? "#FFFFFF" : "#000000";
        string Fix(string colour, double needs, params string[] on)
        {
            for (var step = 1; step <= 12 && on.Any(b => ThemePalette.Contrast(colour, b) < needs); step++)
                colour = ThemePalette.Mix(colour, towards, 0.12);
            return colour;
        }
        var before = (c.Text, c.Accent, c.Accent2);
        c.Text = Fix(c.Text, 7, c.Background, c.Panel);
        c.Accent = Fix(c.Accent, 3.2, c.Background);
        c.Accent2 = Fix(c.Accent2, 4.5, c.Background, c.Panel);
        return before != (c.Text, c.Accent, c.Accent2);
    }

    private static bool Same(IReadOnlyList<PaneRect>? a, IReadOnlyList<PaneRect> b) =>
        a is not null && a.OrderBy(r => r.Pane).Select(r => (r.Pane, r.X, r.Y, r.W, r.H, r.Visible))
            .SequenceEqual(b.OrderBy(r => r.Pane).Select(r => (r.Pane, r.X, r.Y, r.W, r.H, r.Visible)));

    /// <summary>The AI's panes as a sound free layout, or null and the reason it isn't one.</summary>
    private static List<PaneRect>? Placement(IReadOnlyList<DesignedPane> panes, out string problem)
    {
        static double Half(double v) => Math.Round(v * 2) / 2;
        var placed = Theme.DefaultPlacement();
        foreach (var rect in placed)
        {
            var given = panes.LastOrDefault(p => p.Pane.Equals(rect.Pane.ToString(), StringComparison.OrdinalIgnoreCase));
            if (given is null || double.IsNaN(given.X + given.Y + given.W + given.H))
            {
                if (Theme.IsRequired(rect.Pane))
                {
                    problem = $"it left out the {Theme.NameOf(rect.Pane).ToLowerInvariant()}";
                    return null;
                }
                rect.Visible = false;
                continue;
            }
            var (minW, minH) = PaneRect.Smallest(rect.Pane);
            rect.W = Math.Clamp(Half(given.W), minW, PaneRect.Columns);
            rect.H = Math.Clamp(Half(given.H), minH, PaneRect.Rows);
            rect.X = Math.Clamp(Half(given.X), 0, PaneRect.Columns - rect.W);
            rect.Y = Math.Clamp(Half(given.Y), 0, PaneRect.Rows - rect.H);
            rect.Visible = given.Visible || Theme.IsRequired(rect.Pane);
        }
        var problems = new Theme { Placed = placed }.Problems();
        problem = problems.Count > 0 ? "some panes lay over each other" : "";
        return problems.Count > 0 ? null : placed;
    }
}

/// <summary>
/// Designs themes with Claude, using the user's own API key, or with no key the Claude Console sign-in that
/// Anthropic's ant tool saved on this PC (ant auth login).
/// </summary>
public sealed class ClaudeThemeDesigner(string? apiKey, string model = ModelGuide.DefaultClaude) : IThemeDesigner
{
    public string Name => "Claude";

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        var client = string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        Message response;
        try
        {
            response = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                System = ThemeDesignPrompt.System(theme, bigScreen, earlier),
                OutputConfig = new OutputConfig { Effort = Effort.Low, Format = new JsonOutputFormat { Schema = ThemeDesignPrompt.ClaudeSchema() } },
                Messages = [new UserMessageParam { Content = request }],
            }, ct).ConfigureAwait(false);
        }
        catch (AnthropicUnauthorizedException e)
        {
            throw new ThemeDesignException(string.IsNullOrWhiteSpace(apiKey)
                ? "Claude needs you to sign in. Use Sign in in Settings > AI Engine, or add an API key there."
                : "Claude refused the API key. Check it in Settings > AI Engine.", e);
        }
        catch (AnthropicRateLimitException e)
        {
            throw new ThemeDesignException("Claude is busy. Try again in a minute.", e);
        }
        catch (AnthropicApiException e) when (e.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        {
            throw new ThemeDesignException("Your Claude Console account has no credits left. Add some under Billing in the Console.", e);
        }
        catch (AnthropicApiException e)
        {
            throw new ThemeDesignException("Claude couldn't answer: " + e.Message, e);
        }
        catch (AnthropicException e) when (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ThemeDesignException("Claude isn't set up yet. Sign in, or add an API key, in Settings > AI Engine.", e);
        }
        catch (HttpRequestException e)
        {
            throw new ThemeDesignException("Couldn't reach Claude: " + e.Message, e);
        }
        AiUsage.Record("Claude", response.Usage.InputTokens, response.Usage.OutputTokens);
        if (response.StopReason == "refusal")
            throw new ThemeDesignException("Claude wouldn't do that. Try wording it another way.");
        return ThemeDesignPrompt.Parse(string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)));
    }
}

/// <summary>Designs themes with a model running on this PC in Ollama (https://ollama.com), free and offline.</summary>
public sealed class OllamaThemeDesigner(HttpClient http, string model, string baseUrl = "http://localhost:11434") : IThemeDesigner
{
    public string Name => $"Ollama ({model})";

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["think"] = false,
            ["format"] = JsonNode.Parse(ThemeDesignPrompt.Schema),
            ["options"] = new JsonObject { ["temperature"] = 0.4, ["num_predict"] = 900, ["num_ctx"] = 8192 },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = ThemeDesignPrompt.System(theme, bigScreen, earlier) },
                new JsonObject { ["role"] = "user", ["content"] = request },
            },
        };
        HttpResponseMessage response;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            response = await http.PostAsync(baseUrl.TrimEnd('/') + "/api/chat", content, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new ThemeDesignException("Ollama isn't running. Start Ollama, or install it from Settings > AI Engine.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ThemeDesignException(OllamaLocal.TooSlow, e);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (text.Contains("not found", StringComparison.OrdinalIgnoreCase))
                    throw new ThemeDesignException($"Ollama doesn't have the model {model} yet. Download it from Settings > AI Engine.");
                throw new ThemeDesignException($"Ollama couldn't answer ({(int)response.StatusCode}).");
            }
            AiUsage.RecordAnswer("Ollama", text);
            try
            {
                using var doc = JsonDocument.Parse(text);
                return ThemeDesignPrompt.Parse(doc.RootElement.GetProperty("message").GetProperty("content").GetString());
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new ThemeDesignException("Ollama's answer wasn't understood.", e);
            }
        }
    }
}

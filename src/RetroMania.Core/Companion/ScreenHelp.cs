using System.Text.Json;
using Mania.Common.Ai;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Ai;
using RetroMania.Core.Doctor;
using SkiaSharp;

namespace RetroMania.Core.Companion;

/// <summary>
/// Help with the screen a player is stuck on: the AI is shown a picture of the game (the one saved with a
/// save state, or any screenshot) and asked a question about it.
/// </summary>
public static class ScreenHelp
{
    public const string DefaultQuestion = "What is happening here, and what should I do next?";

    /// <summary>The longest side a picture is sent at; a bigger one is made smaller first, which costs less and reads as well.</summary>
    public const int LongestSide = 1280;

    private const string Schema = """
        {"type":"object","properties":{"answer":{"type":"string"}},"required":["answer"],"additionalProperties":false}
        """;

    /// <param name="platformId">The machine's id, for what the user added for that machine alone.</param>
    /// <param name="skill">The Game Companion skill to go by, when it is not the one in use.</param>
    public static string System(string title, string machine, string? platformId = null, AiSkill? skill = null) =>
        (skill ?? Skills.Now(SkillLibrary.GameCompanion)).Prompt(new Dictionary<string, string> { ["title"] = title, ["machine"] = machine },
            platformId is null ? [] : [GameDoctor.MachineChoice(platformId)]);

    /// <summary>
    /// A picture file as a PNG no bigger than <see cref="LongestSide"/> on its longest side. Null when it
    /// can't be read as a picture.
    /// </summary>
    public static byte[]? Prepare(string path)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(path);
            if (bitmap is null || bitmap.Width < 8 || bitmap.Height < 8)
                return null;
            var scale = Math.Min(1.0, (double)LongestSide / Math.Max(bitmap.Width, bitmap.Height));
            using var sized = scale < 1
                ? bitmap.Resize(new SKImageInfo((int)Math.Round(bitmap.Width * scale), (int)Math.Round(bitmap.Height * scale)), new SKSamplingOptions(SKCubicResampler.Mitchell))
                : bitmap;
            using var data = (sized ?? bitmap).Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Asks the AI about a picture of the game. Throws <see cref="AiChatException"/> in words for the user.</summary>
    public static async Task<string> AskAsync(IAiJson ai, string title, string machine, string question, byte[] png, CancellationToken ct,
        string? platformId = null, AiSkill? skill = null)
    {
        AiUsage.Begin(AiUsage.Companion);
        question = string.IsNullOrWhiteSpace(question) ? DefaultQuestion : question.Trim();
        var json = await ai.AskAsync(System(title, machine, platformId, skill), question, png, "screen_help", Schema, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("answer", out var answer) && answer.GetString() is { Length: > 0 } text)
                return text.Trim();
        }
        catch (JsonException)
        {
        }
        throw new AiChatException($"{ai.Name}'s answer wasn't understood. Try again.");
    }
}

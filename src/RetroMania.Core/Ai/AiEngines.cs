using Mania.Common.Ai;
using RetroMania.Core.Lists;
using RetroMania.Core.Themes;

namespace RetroMania.Core.Ai;

/// <summary>Writes intelligent lists with an OpenAI-compatible service.</summary>
public sealed class OpenAiListWriter(OpenAiChat chat) : IListWriter
{
    public string Name => chat.Name;

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        try
        {
            var json = await chat.AskAsync(ListPrompt.System(context), prompt, "game_list", ListPrompt.Schema, 0, ct).ConfigureAwait(false);
            return ListPrompt.Fix(ListPrompt.Parse(json), context);
        }
        catch (AiChatException e)
        {
            throw new ListWriterException(e.Message, e);
        }
    }
}

/// <summary>Designs themes with an OpenAI-compatible service.</summary>
public sealed class OpenAiThemeDesigner(OpenAiChat chat) : IThemeDesigner
{
    public string Name => chat.Name;

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        try
        {
            return ThemeDesignPrompt.Parse(await chat.AskAsync(ThemeDesignPrompt.System(theme, bigScreen, earlier), request, "theme_design",
                ThemeDesignPrompt.Schema, 0.4, ct).ConfigureAwait(false));
        }
        catch (AiChatException e)
        {
            throw new ThemeDesignException(e.Message, e);
        }
    }
}

/// <summary>A list writer that first makes sure its engine is running.</summary>
public sealed class StartedListWriter(IListWriter inner, Func<CancellationToken, Task> start) : IListWriter
{
    public string Name => inner.Name;

    public async Task<GameListRules> WriteAsync(string prompt, ListContext context, CancellationToken ct)
    {
        await start(ct).ConfigureAwait(false);
        return await inner.WriteAsync(prompt, context, ct).ConfigureAwait(false);
    }
}

/// <summary>A theme designer that first makes sure its engine is running.</summary>
public sealed class StartedThemeDesigner(IThemeDesigner inner, Func<CancellationToken, Task> start) : IThemeDesigner
{
    public string Name => inner.Name;

    public async Task<ThemeDesign> DesignAsync(string request, Theme theme, bool bigScreen, IReadOnlyList<DesignTurn> earlier, CancellationToken ct)
    {
        await start(ct).ConfigureAwait(false);
        return await inner.DesignAsync(request, theme, bigScreen, earlier, ct).ConfigureAwait(false);
    }
}

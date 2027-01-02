using Mania.Common.Ai;
using Mania.Common.Ai.Skills;
using RetroMania.Core.Ai;
using RetroMania.Core.Companion;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;

namespace RetroMania.Tests;

/// <summary>Library Assistant, Game Companion and Game Details, as skills from the common library that the user can add to.</summary>
public class MovedSkillTests
{
    private static readonly ListContext Context = new([new ListPlatform("amiga", "Amiga", "Commodore", 4), new ListPlatform("snes", "SNES", "Nintendo", 2)], ["Platform", "Shooter"]);

    private static AiSkill With(string skill, params (string Text, string? OnlyFor, string? Corrects)[] mine)
    {
        var shipped = SkillLibrary.Get(AiSetup.Program, skill);
        return shipped with
        {
            Additions = [.. mine.Select(m => new SkillAddition(skill, SkillPartKind.Topic, "", m.Text)
            {
                OnlyFor = m.OnlyFor,
                Corrects = m.Corrects,
                Seen = m.Corrects is null ? [] : [shipped.Part(m.Corrects).Version],
            })],
        };
    }

    private sealed class Listening(Func<string, string> answer) : IAiJson
    {
        public List<(string Schema, string System)> Told { get; } = [];
        public string Name => "Fake";

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Told.Add((schemaName, system));
            return Task.FromResult(answer(schemaName));
        }

        public Task<string> AskAsync(string system, string user, byte[] png, string schemaName, string schema, CancellationToken ct) => AskAsync(system, user, schemaName, schema, ct);
    }

    [Fact]
    public void The_library_assistant_is_told_what_it_was_before_it_became_a_skill()
    {
        var question = LibraryAsk.System(Context, new DateOnly(2026, 12, 31));
        Assert.StartsWith("Today is 2026-12-31.\nYou answer questions about the user's own retro game library.", question.ReplaceLineEndings("\n"));
        Assert.Contains("- about: \"game_problem\" when the user describes trouble", question);
        Assert.EndsWith("- amiga: Amiga, Commodore\n- snes: SNES, Nintendo\n\nGenres used in the library: Platform, Shooter", question.ReplaceLineEndings("\n").TrimEnd());
        var list = ListPrompt.System(Context);
        Assert.StartsWith("You turn a request for a list of video games into search rules", list);
        Assert.EndsWith(list.ReplaceLineEndings("\n"), question.ReplaceLineEndings("\n"));          // a question ends with the rules a list is made with
        Assert.DoesNotContain("journey", list);
        Assert.StartsWith("You are checking a list of games in a person's retro game library. They asked for this list:\n\n\"wild {west}\"\n", ListReview.System("wild {west}").ReplaceLineEndings("\n"));
        Assert.DoesNotContain("{{", question + list + ListReview.System("x"));
    }

    [Fact]
    public async Task What_the_user_adds_to_the_library_assistant_goes_with_the_work_it_is_for()
    {
        var skill = With(SkillLibrary.LibraryAssistant, ("ALWAYS", null, null), ("TOURS", "work-journey", null), ("CHECKS", "work-check", null), ("LISTS", "work-list", null),
            ("ORDER", null, "sort"), ("STOPS", null, "journey-stops"));
        var context = Context with { Skill = skill };

        var question = LibraryAsk.System(context, new DateOnly(2026, 12, 31));
        Assert.All(["ALWAYS", "ORDER"], mine => Assert.Contains(mine, question));
        Assert.All(["TOURS", "CHECKS", "LISTS", "STOPS"], mine => Assert.DoesNotContain(mine, question));
        var list = ListPrompt.System(context);
        Assert.All(["ALWAYS", "LISTS"], mine => Assert.Contains(mine, list));
        Assert.All(["TOURS", "CHECKS", "ORDER", "STOPS"], mine => Assert.DoesNotContain(mine, list));
        var check = ListReview.System("racing", skill);
        Assert.All(["ALWAYS", "CHECKS"], mine => Assert.Contains(mine, check));
        Assert.All(["TOURS", "LISTS", "ORDER", "STOPS"], mine => Assert.DoesNotContain(mine, check));

        using var tmp = new TempDir();
        var db = new LibraryDatabase(new AppPaths(tmp.Path).Database);
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", tmp.Path + Path.DirectorySeparatorChar, false);
        foreach (var title in new[] { "Turrican", "Zool", "Superfrog" })
            db.AddGames([(new GameRecord { PlatformId = "amiga", Title = title, SortTitle = title.ToLowerInvariant(), Genre = "Platform" }, [new GameFileRecord { RootId = root.Id, RelativePath = title + ".rom", Size = 1 }])]);
        var ai = new Listening(schema => schema == "journey" ? """{"name":"Jumps","intro":"","stops":[{"game":1,"note":""},{"game":2,"note":""},{"game":3,"note":""}]}""" : """
            {"platforms":[],"exclude_platforms":[],"exclude_terms":[],"year_from":null,"year_to":null,"min_players":null,"favourites_only":false,
            "groups":[{"field":"genre","terms":["platform"]}],"played":"any","reply":"Platform games.","like":null,"chipset":"any","sort":"best_rated","limit":3,"wants":"games"}
            """);
        await JourneyPlanner.PlanAsync(ai, db, "platform games", context, null, CancellationToken.None);
        Assert.Equal(["library_question", "journey"], ai.Told.Select(t => t.Schema));
        Assert.All(["ALWAYS", "TOURS", "ORDER"], mine => Assert.Contains(mine, ai.Told[0].System));          // finding the games is part of the journey
        Assert.DoesNotContain("STOPS", ai.Told[0].System);
        Assert.All(["ALWAYS", "TOURS", "STOPS"], mine => Assert.Contains(mine, ai.Told[1].System));
        Assert.All(["ORDER", "CHECKS", "You turn a request"], not => Assert.DoesNotContain(not, ai.Told[1].System));
        Assert.StartsWith("You plan a \"journey\"", ai.Told[1].System);
    }

    [Fact]
    public async Task What_the_user_adds_to_the_game_companion_can_be_for_one_machine()
    {
        var skill = With(SkillLibrary.GameCompanion, ("ALWAYS", null, null), ("AMIGA", GameDoctor.MachineChoice("amiga"), null), ("SNES", GameDoctor.MachineChoice("snes"), null));
        var ai = new Listening(_ => """{"answer":"Jump."}""");

        Assert.Equal("Jump.", await ScreenHelp.AskAsync(ai, "Zool", "Amiga", "?", [1], CancellationToken.None, "amiga", skill));

        var told = ai.Told.Single().System;
        Assert.StartsWith("You help someone who is playing the game \"Zool\" on the Amiga.", told);
        Assert.All(["ALWAYS", "AMIGA", "at most 130 words"], mine => Assert.Contains(mine, told));
        Assert.DoesNotContain("SNES", told);
        Assert.DoesNotContain("ALWAYS", ScreenHelp.System("Zool", "Amiga", "amiga", SkillLibrary.Get(AiSetup.Program, SkillLibrary.GameCompanion)));
    }

    [Fact]
    public async Task Game_details_keeps_descriptions_and_covers_apart()
    {
        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var shipped = SkillLibrary.Get(AiSetup.Program, SkillLibrary.GameDetails);
        Assert.Equal("Front cover box art for the Amiga video game \"Zool\" (1992). Genre: Platform. About the game: A ninja. A painted illustration in the style of game boxes of its era, "
            + "portrait format, filling the frame. The only text is the game's title. No company logos, ratings badges, barcodes or platform markings.",
            OneLine(OpenAiAssist.CoverPrompt("Zool", "Amiga", 1992, "Platform", "A ninja.", shipped)));
        Assert.StartsWith("Front cover box art for the Amiga video game \"Zool\". A painted", OneLine(OpenAiAssist.CoverPrompt("Zool", "Amiga", null, " ", null, shipped)));
        Assert.Equal(400 + "About the game: ".Length, OpenAiAssist.CoverPrompt("Zool", "Amiga", null, null, new string('x', 900), shipped).Split('\n')[1].Length);

        var skill = With(SkillLibrary.GameDetails, ("BRITISH", null, null), ("BOLD", "work-cover", null), ("WEB", "work-research", null), ("SHORT", null, "tidy-length"));
        var cover = OpenAiAssist.CoverPrompt("Zool", "Amiga", 1992, null, null, skill);
        Assert.EndsWith("markings.\nBOLD", cover);
        Assert.All(["BRITISH", "WEB", "SHORT", "USER"], not => Assert.DoesNotContain(not, cover));
        Assert.All(["BRITISH", "SHORT"], mine => Assert.Contains(mine, OpenAiAssist.TidySystem(skill)));
        Assert.All(["BOLD", "WEB"], not => Assert.DoesNotContain(not, OpenAiAssist.TidySystem(skill)));
        Assert.All(["BRITISH", "WEB"], mine => Assert.Contains(mine, AiResearch.System(skill)));
        Assert.All(["BOLD", "SHORT"], not => Assert.DoesNotContain(not, AiResearch.System(skill)));
        Assert.Contains("<description></description>", AiResearch.System(shipped));

        var ai = new Listening(_ => """{"description":"A ninja from the Nth dimension runs and jumps."}""");
        Assert.StartsWith("A ninja", await new SplitAssist(ai, null, skill: skill).TidyAsync("Zool", "Amiga", "text", CancellationToken.None));
        Assert.Contains("SHORT", ai.Told.Single().System);
    }
}

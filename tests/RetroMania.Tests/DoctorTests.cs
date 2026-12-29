using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Emulators;
using RetroMania.Core.Lists;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class DoctorTests
{
    private sealed class FakeAi(string answer) : IAiJson
    {
        public string Name => "Fake";
        public string? Asked { get; private set; }

        public Task<string> AskAsync(string system, string user, string schemaName, string schema, CancellationToken ct)
        {
            Asked = user;
            return Task.FromResult(answer);
        }
    }

    private sealed record Setup(LibraryDatabase Db, GameTweaks Tweaks, RetroArchAdapter Ra, DoctorTarget Target);

    /// <summary>A library with one Dreamcast game and a RetroArch folder with the Flycast core's options.</summary>
    private static Setup Make(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        db.AddGames([(new GameRecord { PlatformId = "dreamcast", Title = "Crazy Taxi 2", SortTitle = "crazy taxi 2", LastPlayed = "2026-12-29T10:00:00Z", PlayCount = 1 },
            [new GameFileRecord { RootId = root.Id, RelativePath = "Crazy Taxi 2 (USA).chd", Size = 1 }])]);
        db.RecordPlay(db.QueryGames(new GameQuery()).Single().Id, new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc), 600, "RetroArch");
        var game = db.QueryGames(new GameQuery()).Single();
        tmp.Write("ra/retroarch.cfg", "audio_driver = \"wasapi\"\nvideo_vsync = \"true\"\nvideo_swap_interval = \"1\"\n");
        tmp.Write("ra/config/Flycast/Flycast.opt", "reicast_threaded_rendering = \"enabled\"\nreicast_internal_resolution = \"640x480\"\n");
        var ra = new RetroArchAdapter(new RetroArchOptions { InstallFolder = Path.Combine(tmp.Path, "ra"), SaveStateFolder = tmp.Path, WorkFolder = tmp.Path });
        var target = new DoctorTarget(game, PlatformCatalog.Find("dreamcast")!, "RetroArch · Flycast", true, false, "flycast", "Flycast", "Crazy Taxi 2 (USA)", []);
        return new Setup(db, new GameTweaks(db), ra, target);
    }

    private const string Fix = """
        {"reply":"The game has no working sound, so nothing keeps it in time.","shader":"crt_light","aspect":"keep","integer_scale":"keep","bezel":"keep",
         "run_ahead":-1,"rotation":-1,
         "retroarch":[{"key":"video_swap_interval","value":"3"},{"key":"video_vsync","value":"true"},{"key":"system_directory","value":"C:\\x"},{"key":"cheevos_username","value":"me"}],
         "core_options":[{"key":"reicast_threaded_rendering","value":"disabled"},{"key":"reicast_made_up","value":"on"}],
         "use_core":null,"manual_steps":["Check the sound device in Windows."],"helps_all_games":true}
        """;

    [Fact]
    public async Task A_fix_keeps_only_what_can_safely_be_changed_for_the_game()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var ai = new FakeAi(Fix);

        var plan = await GameDoctor.AskAsync(ai, s.Target, s.Ra, s.Tweaks, new PcFacts(180, 8), [], "it runs too fast with no sound", [], CancellationToken.None);

        // The AI was told how the game is set up and what the PC is like, and nothing about folders or accounts.
        Assert.Contains("Game: Crazy Taxi 2 (Dreamcast)", ai.Asked);
        Assert.Contains("Screen refresh rate: 180 Hz", ai.Asked);
        Assert.Contains("Sound device channels: 8", ai.Asked);
        Assert.Contains("- audio_driver = wasapi", ai.Asked);
        Assert.Contains("- reicast_threaded_rendering = enabled", ai.Asked);
        Assert.EndsWith("The user now says: it runs too fast with no sound", ai.Asked);

        // vsync is already true, a folder setting is never written, and a core option the core doesn't have is dropped.
        Assert.Equal(["display:shader=crt_light", "retroarch:video_swap_interval=3", "option:reicast_threaded_rendering=disabled"],
            plan.Changes.Select(c => $"{c.Kind}:{c.Key}={c.Value}"));
        Assert.True(plan.Wide);
        Assert.Contains("Check the sound device in Windows.", plan.Steps);
        // A setting off the list becomes something for the user to do; an account name is not even that... it is harmless text.
        Assert.DoesNotContain(plan.Steps, step => step.Contains("C:\\x", StringComparison.Ordinal));
    }

    [Fact]
    public void A_fix_for_one_game_changes_only_that_game_and_can_be_undone()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var plan = GameDoctor.Parse(Fix, s.Target, s.Ra, s.Tweaks);
        var coreFile = Path.Combine(tmp.Path, "ra", "config", "Flycast", "Flycast.opt");
        var gameFile = Path.Combine(tmp.Path, "ra", "config", "Flycast", "Crazy Taxi 2 (USA).opt");
        var before = File.ReadAllText(coreFile);

        var undo = GameDoctor.Apply(s.Db, s.Tweaks, s.Ra, s.Target, plan.Changes, FixScope.Game);

        var game = s.Db.GetGame(s.Target.Game.Id)!;
        Assert.Equal(ShaderChoice.CrtLight, DisplaySettings.FromJson(game.Display)!.Shader);
        Assert.Equal(["video_swap_interval = \"3\""], s.Tweaks.RetroArchLines(game));
        // The game gets its own options file, made from the core's with the one change; the core's is untouched.
        Assert.Equal(before, File.ReadAllText(coreFile));
        var own = CoreOptionsFile.Load(gameFile);
        Assert.Equal("disabled", own.Get("reicast_threaded_rendering"));
        Assert.Equal("640x480", own.Get("reicast_internal_resolution"));
        Assert.True(s.Tweaks.HasAny(game));
        // Asked again, nothing is left to change.
        Assert.Empty(GameDoctor.Parse(Fix, s.Target, s.Ra, s.Tweaks).Changes);

        GameDoctor.Undo(s.Db, s.Target.Game, undo);

        Assert.Null(s.Db.GetGame(game.Id)!.Display);
        Assert.Empty(s.Tweaks.RetroArchLines(game));
        Assert.False(File.Exists(gameFile));
        Assert.False(s.Tweaks.HasAny(game));
    }

    [Fact]
    public void A_fix_for_the_machine_reaches_its_other_games_and_a_game_fix_wins_over_it()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var plan = GameDoctor.Parse(Fix, s.Target, s.Ra, s.Tweaks);

        GameDoctor.Apply(s.Db, s.Tweaks, s.Ra, s.Target, plan.Changes, FixScope.Machine);

        // Another Dreamcast game, with no settings of its own, gets the look and the RetroArch setting.
        var other = new GameRecord { Id = 999, PlatformId = "dreamcast", Title = "Other" };
        Assert.Equal(ShaderChoice.CrtLight, s.Tweaks.MachineDisplay("dreamcast")!.Shader);
        Assert.Equal(["video_swap_interval = \"3\""], s.Tweaks.RetroArchLines(other));
        Assert.Empty(s.Tweaks.RetroArchLines(new GameRecord { Id = 5, PlatformId = "snes", Title = "Elsewhere" }));
        Assert.Null(s.Db.GetGame(s.Target.Game.Id)!.Display);
        Assert.Equal("disabled", CoreOptionsFile.Load(Path.Combine(tmp.Path, "ra", "config", "Flycast", "Flycast.opt")).Get("reicast_threaded_rendering"));

        // A later fix for the one game beats the machine's, and one for all of RetroArch sits under both.
        GameDoctor.Apply(s.Db, s.Tweaks, s.Ra, s.Target, [new("retroarch", "video_swap_interval", "2", "")], FixScope.Game);
        GameDoctor.Apply(s.Db, s.Tweaks, s.Ra, s.Target, [new("retroarch", "audio_latency", "128", ""), new("retroarch", "video_swap_interval", "4", "")], FixScope.Emulator);
        Assert.Equal(["audio_latency = \"128\"", "video_swap_interval = \"2\""], s.Tweaks.RetroArchLines(s.Target.Game).Order());
        Assert.Equal(["audio_latency = \"128\"", "video_swap_interval = \"3\""], s.Tweaks.RetroArchLines(other).Order());

        // Taking earlier fixes away leaves the game as it would start without them.
        GameDoctor.RemoveEarlier(s.Db, s.Target.Game);
        Assert.Empty(s.Tweaks.RetroArchLines(s.Target.Game));
        Assert.Null(s.Tweaks.MachineDisplay("dreamcast"));
    }

    [Fact]
    public void An_emulator_retro_mania_cannot_change_gets_steps_and_no_changes()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var pcsx2 = s.Target with { Platform = PlatformCatalog.Find("ps2")!, EmulatorName = "PCSX2", IsRetroArch = false, Core = null, CoreName = null };

        var plan = GameDoctor.Parse(Fix, pcsx2, null, s.Tweaks);

        Assert.Empty(plan.Changes);
        Assert.Equal(["Check the sound device in Windows."], plan.Steps);
        Assert.Contains("cannot change this emulator's settings", GameDoctor.Facts(pcsx2, null, s.Tweaks, new PcFacts(60, 2), []));
    }

    [Fact]
    public void Only_listed_retroarch_settings_with_sensible_values_are_ever_written()
    {
        Assert.True(RetroArchSettings.IsAllowed("audio_driver", "dsound"));
        Assert.False(RetroArchSettings.IsAllowed("audio_driver", "C:\\evil.dll"));
        Assert.False(RetroArchSettings.IsAllowed("video_swap_interval", "9"));
        Assert.False(RetroArchSettings.IsAllowed("savestate_directory", "C:\\"));
        Assert.False(RetroArchSettings.IsAllowed("cheevos_password", "x"));
        Assert.False(RetroArchSettings.IsAllowed("netplay_ip_address", "1.2.3.4"));
    }

    [Fact]
    public void The_last_line_for_a_setting_is_the_one_retroarch_is_given()
    {
        Assert.Equal(["video_fullscreen = \"true\"", "video_scale_integer = \"false\"", "audio_driver = \"sdl2\""],
            RetroArchAdapter.LastWins(["audio_driver = \"dsound\"", "video_fullscreen = \"true\"", "video_scale_integer = \"true\"",
                "video_scale_integer = \"false\"", "audio_driver = \"sdl2\""]));
    }

    private static readonly ListContext Context = new([new ListPlatform("dreamcast", "Dreamcast", "Sega", 1)], ["Racing"]);

    private const string NoRules = """
        "platforms":[],"exclude_platforms":[],"exclude_terms":[],"year_from":null,"year_to":null,"min_players":null,"min_rating":null,
        "favourites_only":false,"groups":[],"played":"any","like":null,"chipset":"any","sort":"best_rated","limit":12,"wants":"games","follows_on":false
        """;

    [Fact]
    public async Task A_question_about_trouble_with_a_game_is_passed_on_with_the_game_named()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var named = new FakeAi("{" + NoRules + ",\"reply\":\"\",\"about\":\"game_problem\",\"problem_game\":\"Crazy Taxi 2\"}");
        var one = await LibraryAsk.AskAsync(named, s.Db, "Crazy Taxi 2 runs too fast", Context, [], CancellationToken.None);
        Assert.Equal("Crazy Taxi 2", one.Problem?.Game);
        Assert.Null(one.Turn);
        Assert.Equal(["Crazy Taxi 2"], LibraryAsk.FindNamed(s.Db, "crazy taxi 2").Select(g => g.Title));

        // A small model that doesn't fill in "about" is still understood from the words.
        var vague = new FakeAi("{" + NoRules + ",\"reply\":\"I can only answer questions about your games.\",\"about\":\"library\",\"problem_game\":null}");
        var two = await LibraryAsk.AskAsync(vague, s.Db, "a game I played recently has no sound", Context, [], CancellationToken.None);
        Assert.NotNull(two.Problem);
        Assert.Null(two.Problem!.Game);

        // An ordinary question is not taken for a problem.
        var plain = new FakeAi("{" + NoRules.Replace("\"groups\":[]", "\"groups\":[{\"field\":\"genre\",\"terms\":[\"racing\"]}]") + ",\"reply\":\"Racing games.\",\"about\":\"library\",\"problem_game\":null}");
        Assert.Null((await LibraryAsk.AskAsync(plain, s.Db, "racing games", Context, [], CancellationToken.None)).Problem);
        Assert.Equal(["Crazy Taxi 2"], s.Db.GetRecentlyPlayed(8).Select(g => g.Title));
    }
}

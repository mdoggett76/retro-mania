using Mania.Common.Ai;
using Mania.Common.Ai.Skills;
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

    [Fact]
    public void The_users_additions_go_where_they_belong()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var shipped = SkillLibrary.Get(AiSetup.Program, SkillLibrary.RetroSupport);
        SkillAddition Mine(string text, string? onlyFor = null, string? corrects = null) => new(shipped.Id, SkillPartKind.Topic, "", text)
            { OnlyFor = onlyFor, Corrects = corrects, Seen = corrects is null ? [] : [shipped.Part(corrects).Version] };
        var skill = shipped with
        {
            Additions = [Mine("Always."), Mine("With RetroArch.", "emulator-retroarch"), Mine("With Dolphin.", "emulator-dolphin"),
                Mine("On Dreamcast.", GameDoctor.MachineChoice("dreamcast")), Mine("On GameCube.", GameDoctor.MachineChoice("gamecube")), Mine("Dolphin put right.", corrects: "dolphin")],
        };
        var system = GameDoctor.System(s.Target, skill);
        Assert.Contains("Always.", system);
        Assert.Contains("With RetroArch.", system);
        Assert.Contains("On Dreamcast.", system);
        Assert.DoesNotContain("With Dolphin.", system);
        Assert.DoesNotContain("On GameCube.", system);

        var dolphin = s.Target with { IsRetroArch = false, Standalone = EmulatorKind.Dolphin };
        Assert.Contains("With Dolphin.", GameDoctor.System(dolphin, skill));
        Assert.Contains("Dolphin put right.", GameDoctor.Facts(dolphin, null, s.Tweaks, new PcFacts(60, 2), [], skill));
        Assert.DoesNotContain("Dolphin put right.", GameDoctor.Facts(s.Target, s.Ra, s.Tweaks, new PcFacts(60, 2), [], skill));
        Assert.Equal(shipped.Prompt(), GameDoctor.System(s.Target, shipped));           // nothing added, nothing different
    }

    [Fact]
    public void Every_emulator_the_skill_knows_can_be_chosen_for_an_addition()
    {
        var choices = SkillLibrary.Get(AiSetup.Program, SkillLibrary.RetroSupport).Choices.Select(c => c.Id).ToList();
        foreach (var emulator in EmulatorSettings.All)
            Assert.Contains("emulator-" + emulator.Kind.ToString().ToLowerInvariant(), choices);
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
    public void A_mame_game_can_have_listed_mame_options_changed_and_undone()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var mame = s.Target with { Platform = PlatformCatalog.Find("arcade")!, EmulatorName = "MAME", IsRetroArch = false, IsMame = true, Core = null, CoreName = null };
        const string answer = """
            {"reply":"MAME may be reading the pad the wrong way.","shader":"keep","aspect":"keep","integer_scale":"keep","bezel":"keep","run_ahead":-1,"rotation":-1,
             "retroarch":[{"key":"audio_driver","value":"dsound"}],"core_options":[],
             "mame":[{"key":"-joystickprovider","value":"dinput"},{"key":"joystick","value":"1"},{"key":"background_input","value":"true"},
                     {"key":"rompath","value":"C:\\x"},{"key":"cheat","value":"1"},{"key":"joystick_deadzone","value":"7"}],
             "use_core":null,"manual_steps":["Press Back to insert a coin."],"helps_all_games":true}
            """;

        // The AI is told what MAME does with a pad, which pads are connected and how MAME is set now.
        var facts = GameDoctor.Facts(mame, null, s.Tweaks, new PcFacts(60, 2) { Pads = [2] }, []);
        Assert.Contains("controllers connected right now: slot 2", facts);
        Assert.Contains("may not be the one a game treats as player 1", facts);
        Assert.Contains("- joystickprovider = auto", facts);
        Assert.Contains("Back/Select (the small left button)", GameDoctor.System());

        // Only listed options with a value they take, and not ones already so; RetroArch settings mean nothing here.
        var plan = GameDoctor.Parse(answer, mame, null, s.Tweaks);
        Assert.Equal(["mame:joystickprovider=dinput", "mame:background_input=1"], plan.Changes.Select(c => $"{c.Kind}:{c.Key}={c.Value}"));
        Assert.DoesNotContain(plan.Steps, step => step.Contains("C:\\x", StringComparison.Ordinal));
        Assert.True(plan.CanWiden);
        Assert.False(plan.OnlyRetroArch);

        // For the one game, then for every MAME game; the game's own wins.
        var undo = GameDoctor.Apply(s.Db, s.Tweaks, null, mame, plan.Changes, FixScope.Game);
        Assert.Equal(["-joystickprovider", "dinput", "-background_input"], s.Tweaks.MameArgs(mame.Game));
        GameDoctor.Apply(s.Db, s.Tweaks, null, mame, [new DoctorChange("mame", "joystickprovider", "xinput", ""), new DoctorChange("mame", "volume", "-6", "")], FixScope.Machine);
        Assert.Equal(["-joystickprovider", "dinput", "-volume", "-6", "-background_input"], s.Tweaks.MameArgs(mame.Game));
        Assert.Contains("- joystickprovider = dinput (set by an earlier fix)", GameDoctor.Facts(mame, null, s.Tweaks, new PcFacts(60, 2), []));
        Assert.True(s.Tweaks.HasAny(mame.Game));

        GameDoctor.Undo(s.Db, mame.Game, undo);
        Assert.Equal(["-joystickprovider", "xinput", "-volume", "-6"], s.Tweaks.MameArgs(mame.Game));
        GameDoctor.RemoveEarlier(s.Db, mame.Game);
        Assert.Empty(s.Tweaks.MameArgs(mame.Game));
        // A value written by hand into the library is still never passed on unless it is on the list.
        s.Tweaks.Write(GameTweaks.MameKey, new Dictionary<string, string> { ["rompath"] = "C:\\x", ["throttle"] = "0" });
        Assert.Equal(["-nothrottle"], s.Tweaks.MameArgs(mame.Game));
    }

    [Fact]
    public void A_spectrum_pad_can_be_made_a_kempston_joystick()
    {
        using var tmp = new TempDir();
        var s = Make(tmp);
        var spectrum = s.Target with { Platform = PlatformCatalog.Find("zxspectrum")!, EmulatorName = "RetroArch · Fuse", Core = "fuse", CoreName = "Fuse", AllGames = true };
        const string answer = """
            {"reply":"I can make your pad a Kempston joystick.","shader":"keep","aspect":"keep","integer_scale":"keep","bezel":"keep","run_ahead":-1,"rotation":-1,
             "retroarch":[{"key":"input_libretro_device_p1","value":"Kempston Joystick"},{"key":"input_libretro_device_p2","value":"Light Gun"}],
             "core_options":[],"mame":[],"emulator":[],"use_core":null,"manual_steps":["In the game's menu choose Kempston."],"helps_all_games":true}
            """;

        // The AI is told the kinds of controller the core has, and to change them itself.
        var facts = GameDoctor.Facts(spectrum, s.Ra, s.Tweaks, new PcFacts(60, 2), []);
        Assert.Contains("- Kempston Joystick", facts);
        Assert.Contains("input_libretro_device_p1", facts);
        Assert.DoesNotContain("Kinds of controller", GameDoctor.Facts(s.Target, s.Ra, s.Tweaks, new PcFacts(60, 2), []));

        // A kind the core has becomes its number; one it does not have is not a change.
        var plan = GameDoctor.Parse(answer, spectrum, s.Ra, s.Tweaks);
        Assert.Equal(["retroarch:input_libretro_device_p1=513"], plan.Changes.Select(c => $"{c.Kind}:{c.Key}={c.Value}"));
        Assert.Equal("Controller in port 1: Kempston Joystick", plan.Changes[0].Text);
        // It belongs to the machine's core, so it is never offered for every RetroArch game.
        Assert.False(plan.OnlyRetroArch);
        Assert.True(plan.CanWiden);

        var undo = GameDoctor.Apply(s.Db, s.Tweaks, s.Ra, spectrum, plan.Changes, FixScope.Machine);
        Assert.Contains("input_libretro_device_p1 = \"513\"", s.Tweaks.RetroArchLines(spectrum.Game));
        Assert.Contains("Port 1 is now: Kempston Joystick", GameDoctor.Facts(spectrum, s.Ra, s.Tweaks, new PcFacts(60, 2), []));
        Assert.Empty(GameDoctor.Parse(answer, spectrum, s.Ra, s.Tweaks).Changes);
        GameDoctor.Undo(s.Db, spectrum.Game, undo);
        Assert.DoesNotContain(s.Tweaks.RetroArchLines(spectrum.Game), l => l.Contains("libretro_device", StringComparison.Ordinal));

        // The same key on a core with no list, or a made-up number, changes nothing.
        Assert.Empty(GameDoctor.Parse(answer, s.Target, s.Ra, s.Tweaks).Changes);
        s.Tweaks.Write(GameTweaks.MachineKey("zxspectrum"), new Dictionary<string, string> { ["input_libretro_device_p1"] = "C:\\x" });
        Assert.DoesNotContain(s.Tweaks.RetroArchLines(spectrum.Game), l => l.Contains("libretro_device", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_home_computer_core_has_its_kinds_of_controller()
    {
        foreach (var id in new[] { "zxspectrum", "amstradcpc", "amiga", "cd32", "c64", "vic20", "atari800", "msx", "x68000" })
        {
            foreach (var core in PlatformCatalog.Find(id)!.Cores)
            {
                var kinds = CoreControllers.For(core);
                Assert.True(kinds.Count > 1, $"{core} has no kinds of controller");
                Assert.Equal(kinds.Count, kinds.Select(k => k.Value).Distinct().Count());
                Assert.Equal(kinds.Count, kinds.Select(k => k.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                // Each number is a libretro device: a base kind (0 to 5) with the core's own variant above it.
                Assert.All(kinds, k => Assert.True((k.Value & 0xFF) <= 5 && k.Value >> 8 <= 8 && CoreControllers.IsStored(CoreControllers.Key(1), k.Value.ToString())));
            }
        }
        Assert.Equal(517, CoreControllers.Find("puae", "cd32 pad")!.Value);
        Assert.Equal(257, CoreControllers.Find("vice_x64sc", "Joystick")!.Value);
        Assert.Equal(513, CoreControllers.Find("bluemsx", "513")!.Name == "RetroPad Keyboard Map" ? 513 : 0);
        Assert.Empty(CoreControllers.For("flycast"));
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

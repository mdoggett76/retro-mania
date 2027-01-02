using Mania.Common.Ai.Skills;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Doctor;
using RetroMania.Core.Platforms;

namespace RetroMania.Tests;

public class EmulatorSettingsTests
{
    [Fact]
    public void An_ini_value_is_changed_in_place_and_a_missing_one_is_added()
    {
        const string text = "[Settings]\r\nInternalResolution = 1\r\nwideScreenHack = False\r\n[Enhancements]\r\nMaxAnisotropy = 0\r\n";
        Assert.Equal("1", ConfigText.Get(text, ConfigFormat.Ini, "Settings", "InternalResolution"));
        Assert.Null(ConfigText.Get(text, ConfigFormat.Ini, "Enhancements", "InternalResolution"));

        var changed = ConfigText.Set(text, ConfigFormat.Ini, "Settings", "InternalResolution", "3");
        Assert.Equal("[Settings]\r\nInternalResolution = 3\r\nwideScreenHack = False\r\n[Enhancements]\r\nMaxAnisotropy = 0\r\n", changed);

        // A value its section does not have yet goes under the section's heading; a new section goes at the end.
        changed = ConfigText.Set(changed, ConfigFormat.Ini, "Enhancements", "ForceTextureFiltering", "2");
        Assert.Contains("[Enhancements]\r\nForceTextureFiltering = 2\r\nMaxAnisotropy = 0", changed);
        changed = ConfigText.Set(changed, ConfigFormat.Ini, "Hardware", "VSync", "True");
        Assert.EndsWith("\r\n[Hardware]\r\nVSync = True\r\n", changed);
        Assert.Equal("True", ConfigText.Get(changed, ConfigFormat.Ini, "Hardware", "VSync"));

        // Taking a value out leaves the rest alone, and an empty file gets what it needs.
        Assert.DoesNotContain("VSync", ConfigText.Set(changed, ConfigFormat.Ini, "Hardware", "VSync", null));
        Assert.Equal("[EmuCore/GS]\nupscale_multiplier = 3\n", ConfigText.Set("", ConfigFormat.Ini, "EmuCore/GS", "upscale_multiplier", "3"));
    }

    [Fact]
    public void Yaml_values_are_found_at_the_top_and_under_their_section()
    {
        const string flat = "pstv-mode: false\nresolution-multiplier: 1\nscreen-filter: Bilinear\n";
        Assert.Equal("1", ConfigText.Get(flat, ConfigFormat.Yaml, "", "resolution-multiplier"));
        Assert.Equal("pstv-mode: false\nresolution-multiplier: 2\nscreen-filter: Bilinear\n", ConfigText.Set(flat, ConfigFormat.Yaml, "", "resolution-multiplier", "2"));
        Assert.Equal("pstv-mode: false\nresolution-multiplier: 1\nscreen-filter: Bilinear\nv-sync: true\n", ConfigText.Set(flat, ConfigFormat.Yaml, "", "v-sync", "true"));

        const string nested = "Core:\n  PPU Decoder: Recompiler (LLVM)\nVideo:\n  Renderer: Vulkan\n  Resolution Scale: 100\n  Vulkan:\n    Adapter: \"\"\nAudio:\n  Renderer: Cubeb\n";
        Assert.Equal("100", ConfigText.Get(nested, ConfigFormat.Yaml, "Video", "Resolution Scale"));
        Assert.Equal("Vulkan", ConfigText.Get(nested, ConfigFormat.Yaml, "Video", "Renderer"));
        Assert.Equal("Cubeb", ConfigText.Get(nested, ConfigFormat.Yaml, "Audio", "Renderer"));
        // A deeper value of the same name is not mistaken for the section's own.
        Assert.Null(ConfigText.Get(nested, ConfigFormat.Yaml, "Video", "Adapter"));

        var changed = ConfigText.Set(nested, ConfigFormat.Yaml, "Video", "Resolution Scale", "200");
        Assert.Contains("Video:\n  Renderer: Vulkan\n  Resolution Scale: 200\n  Vulkan:", changed);
        changed = ConfigText.Set(changed, ConfigFormat.Yaml, "Audio", "Master Volume", "80");
        Assert.Contains("Audio:\n  Master Volume: 80\n  Renderer: Cubeb", changed);
        Assert.Equal("Video:\n  Resolution Scale: 150\n", ConfigText.Set("", ConfigFormat.Yaml, "Video", "Resolution Scale", "150"));
    }

    [Fact]
    public void Toml_keeps_its_comments_and_quotes_words()
    {
        const string text = "[Display]\npostprocess_antialiasing = \"\"                 # Post-processing anti-aliasing.\n\n[GPU]\ndraw_resolution_scale_x = 1    # Integer pixel width scale.\nvsync = true   # Enable VSYNC.\n";
        Assert.Equal("1", ConfigText.Get(text, ConfigFormat.Toml, "GPU", "draw_resolution_scale_x"));
        Assert.Equal("", ConfigText.Get(text, ConfigFormat.Toml, "Display", "postprocess_antialiasing"));
        Assert.Equal("true", ConfigText.Get(text, ConfigFormat.Toml, "GPU", "vsync"));

        var changed = ConfigText.Set(text, ConfigFormat.Toml, "GPU", "draw_resolution_scale_x", "2");
        Assert.Contains("draw_resolution_scale_x = 2    # Integer pixel width scale.", changed);
        changed = ConfigText.Set(changed, ConfigFormat.Toml, "Display", "postprocess_antialiasing", "fxaa");
        Assert.Contains("postprocess_antialiasing = \"fxaa\"                 # Post-processing anti-aliasing.", changed);
        Assert.Equal("fxaa", ConfigText.Get(changed, ConfigFormat.Toml, "Display", "postprocess_antialiasing"));
        // xemu keeps tables inside tables under dotted headings.
        Assert.Equal("[display.quality]\nsurface_scale = 3\n", ConfigText.Set("", ConfigFormat.Toml, "display.quality", "surface_scale", "3"));
    }

    [Fact]
    public void A_qt_value_counts_only_when_it_is_not_marked_default_and_xml_is_read_by_path()
    {
        const string qt = "[Renderer]\nresolution_factor\\default=true\nresolution_factor=1\n";
        Assert.Null(ConfigText.Get(qt, ConfigFormat.QtIni, "Renderer", "resolution_factor"));
        var changed = ConfigText.Set(qt, ConfigFormat.QtIni, "Renderer", "resolution_factor", "4");
        Assert.Equal("[Renderer]\nresolution_factor\\default=false\nresolution_factor=4\n", changed);
        Assert.Equal("4", ConfigText.Get(changed, ConfigFormat.QtIni, "Renderer", "resolution_factor"));
        Assert.Equal("[Renderer]\n", ConfigText.Set(changed, ConfigFormat.QtIni, "Renderer", "resolution_factor", null));

        const string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<content><Graphic><VSync>1</VSync></Graphic><Audio><TVVolume>50</TVVolume></Audio></content>";
        Assert.Equal("1", ConfigText.Get(xml, ConfigFormat.Xml, "Graphic", "VSync"));
        var after = ConfigText.Set(xml, ConfigFormat.Xml, "Graphic", "UpscaleFilter", "3");
        Assert.Equal("3", ConfigText.Get(after, ConfigFormat.Xml, "Graphic", "UpscaleFilter"));
        Assert.Equal("50", ConfigText.Get(after, ConfigFormat.Xml, "Audio", "TVVolume"));
        Assert.StartsWith("<?xml", after);
        Assert.Equal("0", ConfigText.Get(ConfigText.Set("", ConfigFormat.Xml, "Graphic", "VSync", "0"), ConfigFormat.Xml, "Graphic", "VSync"));
    }

    [Fact]
    public void Every_listed_setting_takes_a_value_from_its_own_range_and_no_other()
    {
        foreach (var options in EmulatorSettings.All)
        {
            Assert.Contains(PlatformCatalog.All, p => p.Emulator == options.Kind);
            Assert.Equal(options.Settings.Count, options.Settings.Select(s => s.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (var s in options.Settings)
            {
                Assert.Null(s.Spelt("C:\\evil.dll"));
                Assert.Null(s.Spelt("99999"));
                // The first value named in its range is one it takes.
                var first = s.Values.Contains(" to ", StringComparison.Ordinal) ? s.Values.Split(" to ")[0] : s.Values.Split(", ")[0];
                Assert.True(s.Spelt(first) is not null, $"{options.Name} {s.Key} should take {first}");
            }
        }
        var dolphin = EmulatorSettings.For(EmulatorKind.Dolphin)!;
        Assert.Equal("True", dolphin.Find("vsync")!.Spelt("true"));
        Assert.Equal("true", EmulatorSettings.For(EmulatorKind.Vita3K)!.Find("v-sync")!.Spelt("True"));
        Assert.Null(EmulatorSettings.For(EmulatorKind.RetroArch));
    }

    private static (LibraryDatabase Db, GameTweaks Tweaks, GameRecord One, GameRecord Two, DoctorTarget Target, string Install, string Config) Vita(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        var games = new[] { "One", "Two" }.Select(t => (new GameRecord { PlatformId = "psvita", Title = t, SortTitle = t, Serial = "PCSE0000" + t.Length },
            (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = t + ".zip", Size = 1 }])).ToList();
        db.AddGames(games);
        var all = db.QueryGames(new GameQuery(PlatformId: "psvita"));
        var install = Path.Combine(tmp.Path, "Vita3K");
        var config = tmp.Write("Vita3K/portable/config.yml", "pstv-mode: false\nresolution-multiplier: 1\nscreen-filter: Bilinear\nv-sync: true\n");
        var one = all.First(g => g.Title == "One");
        var target = new DoctorTarget(one, PlatformCatalog.Find("psvita")!, "Vita3K", false, false, null, null, null, [])
        {
            Standalone = EmulatorKind.Vita3K,
            EmulatorFolder = install,
        };
        return (db, new GameTweaks(db), one, all.First(g => g.Title == "Two"), target, install, config);
    }

    [Fact]
    public void A_vita_game_can_be_made_clearer_and_the_emulator_gets_its_old_settings_back()
    {
        using var tmp = new TempDir();
        var s = Vita(tmp);
        var options = EmulatorSettings.For(EmulatorKind.Vita3K)!;
        const string answer = """
            {"reply":"Drawing at twice the size will look clearer.","shader":"crt","aspect":"keep","integer_scale":"keep","bezel":"keep","run_ahead":-1,"rotation":-1,
             "retroarch":[],"core_options":[],"mame":[],
             "emulator":[{"key":"resolution-multiplier","value":"2"},{"key":"screen-filter","value":"fsr"},{"key":"V-Sync","value":"True"},
                         {"key":"pref-path","value":"C:\\x"},{"key":"anisotropic-filtering","value":"3"}],
             "use_core":null,"manual_steps":[],"helps_all_games":true}
            """;

        // The AI is shown the emulator's settings with what they are now, and is told to change them itself.
        var facts = GameDoctor.Facts(s.Target, null, s.Tweaks, new PcFacts(60, 2), []);
        Assert.Contains("Emulator settings you may change in Vita3K", facts);
        Assert.Contains("- resolution-multiplier:", facts);
        Assert.Contains("; now 1", facts);
        Assert.DoesNotContain("cannot change this emulator's settings", facts);
        Assert.Contains("not manual_steps", GameDoctor.System());

        // Listed settings with a value they take, spelt as the file wants; one already so is left out, the rest become steps.
        var plan = GameDoctor.Parse(answer, s.Target, null, s.Tweaks);
        Assert.Equal(["emu:resolution-multiplier=2", "emu:screen-filter=FSR"], plan.Changes.Select(c => $"{c.Kind}:{c.Key}={c.Value}"));
        Assert.DoesNotContain(plan.Steps, step => step.Contains("C:\\x", StringComparison.Ordinal));
        Assert.True(plan.CanWiden);

        // Applying keeps the fix in the library; the emulator's file is only written when the game starts.
        var undo = GameDoctor.Apply(s.Db, s.Tweaks, null, s.Target, plan.Changes, FixScope.Game);
        Assert.Contains("resolution-multiplier: 1", File.ReadAllText(s.Config));
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.One);
        Assert.Equal("pstv-mode: false\nresolution-multiplier: 2\nscreen-filter: FSR\nv-sync: true\n", File.ReadAllText(s.Config));
        Assert.True(s.Tweaks.HasAny(s.One));
        Assert.Contains("now 2 (set by an earlier fix)", GameDoctor.Facts(s.Target, null, s.Tweaks, new PcFacts(60, 2), []));

        // Another game without the fix starts with what the file said before.
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.Two);
        Assert.Equal("pstv-mode: false\nresolution-multiplier: 1\nscreen-filter: Bilinear\nv-sync: true\n", File.ReadAllText(s.Config));

        // A fix for the whole machine reaches both; the game's own still wins.
        GameDoctor.Apply(s.Db, s.Tweaks, null, s.Target, [new DoctorChange("emu", "resolution-multiplier", "3", ""), new DoctorChange("emu", "audio-volume", "80", "")], FixScope.Machine);
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.Two);
        Assert.Contains("resolution-multiplier: 3", File.ReadAllText(s.Config));
        Assert.Contains("audio-volume: 80", File.ReadAllText(s.Config));
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.One);
        Assert.Contains("resolution-multiplier: 2", File.ReadAllText(s.Config));

        // Undo and "remove earlier fixes" put the file back as it was, the added line included.
        GameDoctor.Undo(s.Db, s.One, undo);
        GameDoctor.RemoveEarlier(s.Db, s.One);
        Assert.False(s.Tweaks.HasAny(s.One));
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.One);
        Assert.Equal("pstv-mode: false\nresolution-multiplier: 1\nscreen-filter: Bilinear\nv-sync: true\n", File.ReadAllText(s.Config));
        Assert.Null(s.Db.GetSetting(EmulatorSettings.BaseKey(EmulatorKind.Vita3K)));

        // A value written by hand into the library is never passed on unless it is on the list.
        s.Tweaks.Write(EmulatorSettings.GameKey(s.One.Id), new Dictionary<string, string> { ["pref-path"] = "C:\\x", ["v-sync"] = "false" });
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.One);
        Assert.DoesNotContain("pref-path", File.ReadAllText(s.Config));
        Assert.Contains("v-sync: false", File.ReadAllText(s.Config));
    }

    [Fact]
    public void A_question_about_a_whole_machine_names_it_and_is_answered_for_all_its_games()
    {
        Assert.Equal("psvita", GameDoctor.MachineNamed("Can you make the display look clearer and better on the Vita")?.Id);
        Assert.Equal("ps2", GameDoctor.MachineNamed("my PS2 games look blurry")?.Id);
        Assert.Equal("xbox360", GameDoctor.MachineNamed("Xbox 360 games tear")?.Id);
        Assert.Equal("ps3", GameDoctor.MachineNamed("everything in RPCS3 stutters")?.Id);
        Assert.Null(GameDoctor.MachineNamed("the game is too fast"));
        Assert.Null(GameDoctor.MachineNamed("make the picture sharper on my pc"));
        Assert.True(GameDoctor.LooksLikeProblem("Can you make the display look clearer and better on the Vita"));

        using var tmp = new TempDir();
        var s = Vita(tmp);
        var all = s.Target with { AllGames = true };
        Assert.Contains("every PlayStation Vita game, not this one", GameDoctor.Facts(all, null, s.Tweaks, new PcFacts(60, 2), []));
    }

    [Fact]
    public void Every_value_in_a_settings_file_is_found_with_its_place()
    {
        static string All(ConfigFormat format, string text) => string.Join(" ", ConfigText.All(text, format).Select(s => $"{s.Section}|{s.Name}={s.Value}"));
        Assert.Equal("Core|CPUThread=True GFX|MSAA=1", All(ConfigFormat.Ini, "[Core]\r\nCPUThread = True\r\n; note\r\n[GFX]\r\nMSAA = 1\r\nMSAA = 2\r\n"));
        Assert.Equal("GPU|vsync=true GPU|name=a b", All(ConfigFormat.Toml, "[GPU]\nvsync = true # a note\nname = \"a b\"\n"));
        Assert.Equal("Renderer|factor=2 Renderer|factor\\default=false", All(ConfigFormat.QtIni, "[Renderer]\nfactor=2\nfactor\\default=false\nvsync=1\nvsync\\default=true\n").Replace(" Renderer|vsync\\default=true", ""));
        Assert.Equal("|top=1 Video|Scale=100 Video|After=1 |end=x", All(ConfigFormat.Yaml, "top: 1\nlist:\n  - a\nVideo:\n  Scale: 100\n  Vulkan:\n    Deep: 1\n  After: 1\nend: x\n"));
        Assert.Equal("|check=1 Graphic|VSync=0 Graphic/Overlay|Position=2", All(ConfigFormat.Xml, "<content><check>1</check><Graphic><VSync>0</VSync><Overlay><Position>2</Position></Overlay></Graphic><P><E>a</E><E>b</E></P></content>"));
        // A value that was in quotes stays in quotes.
        Assert.Equal("[GPU]\nmode = \"2\" # a note\n", ConfigText.Set("[GPU]\nmode = \"1\" # a note\n", ConfigFormat.Toml, "GPU", "mode", "2"));
    }

    [Fact]
    public void A_setting_the_user_added_is_used_in_a_fix_and_put_back_when_the_user_deletes_it()
    {
        using var tmp = new TempDir();
        var s = Vita(tmp);
        File.AppendAllText(s.Config, "boot-apps-full-screen: false\n");
        var found = SettingFinder.In(EmulatorSettings.For(EmulatorKind.Vita3K)!, s.Install);
        Assert.Contains(new EmulatorSetting("boot-apps-full-screen", "false", "config.yml"), found);

        var setting = new SkillSetting("boot-apps-full-screen", "", null, "config.yml") { Choices = ["true", "false"] };
        Assert.Null(SettingFinder.Problem(setting, found, "Vita3K"));
        Assert.NotNull(SettingFinder.Problem(setting with { Key = "made-up" }, found, "Vita3K"));
        Assert.NotNull(SettingFinder.Problem(setting with { Choices = ["1", "0"] }, found, "Vita3K"));

        var shipped = SkillLibrary.Get(AiSetup.Program, SkillLibrary.RetroSupport);
        SkillAddition Mine(SkillSetting one) => new(shipped.Id, SkillPartKind.Action, one.Key, "fills the screen at once") { SettingOf = "vita3k-settings", Setting = one };
        var skill = shipped with { Additions = [Mine(setting), Mine(new SkillSetting("elsewhere", "", null, "other.yml") { Choices = ["a", "b"] })] };
        Assert.Contains("- boot-apps-full-screen: fills the screen at once; true, false; now false", GameDoctor.Facts(s.Target, null, s.Tweaks, new PcFacts(60, 2), [], skill));
        var options = EmulatorSettings.For(EmulatorKind.Vita3K, skill)!;
        Assert.Null(options.Find("elsewhere"));                                         // not one of the emulator's own files

        const string answer = """{"reply":"Try this.","emulator":[{"key":"boot-apps-full-screen","value":"True"}]}""";
        Assert.Empty(GameDoctor.Parse(answer, s.Target, null, s.Tweaks, shipped).Changes);
        var change = Assert.Single(GameDoctor.Parse(answer, s.Target, null, s.Tweaks, skill).Changes);
        Assert.Equal(("emu", "boot-apps-full-screen", "true"), (change.Kind, change.Key, change.Value));

        var was = File.ReadAllText(s.Config);
        s.Tweaks.Write(EmulatorSettings.GameKey(s.One.Id), new Dictionary<string, string> { ["boot-apps-full-screen"] = "true" });
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, options, s.Install, s.One);
        Assert.Contains("boot-apps-full-screen: true", File.ReadAllText(s.Config));
        // Deleted: nothing says any more what the setting is, but the file gets back what it said.
        EmulatorSettings.ApplyForLaunch(s.Db, s.Tweaks, EmulatorSettings.For(EmulatorKind.Vita3K, shipped)!, s.Install, s.One);
        Assert.Equal(was, File.ReadAllText(s.Config));
        Assert.Null(s.Db.GetSetting(EmulatorSettings.BaseKey(EmulatorKind.Vita3K)));
        Assert.Null(s.Db.GetSetting(EmulatorSettings.PlaceKey(EmulatorKind.Vita3K)));
    }

    [Fact]
    public void A_mame_option_is_given_as_mame_wants_it_however_on_and_off_are_listed()
    {
        foreach (var choices in new[] { new[] { "0", "1" }, ["1", "0"] })
        {
            var option = new SkillSetting("autosave", "") { Choices = choices };
            Assert.Equal(["-autosave"], option.Args("1"));
            Assert.Equal(["-noautosave"], option.Args("0"));
        }
        Assert.Equal(["-frameskip", "1"], new SkillSetting("frameskip", "") { Least = 0, Most = 1 }.Args("1"));
    }

    [Fact]
    public void Retroarch_settings_are_read_from_its_own_file()
    {
        using var tmp = new TempDir();
        tmp.Write("ra/retroarch.cfg", "# note\naudio_max_timing_skew = \"0.05\"\nsystem_directory = \"C:\\x\"\n");
        var ra = new RetroMania.Core.Emulators.RetroArchAdapter(new RetroMania.Core.Emulators.RetroArchOptions { InstallFolder = Path.Combine(tmp.Path, "ra"), SaveStateFolder = tmp.Path, WorkFolder = tmp.Path });
        var found = SettingFinder.InRetroArch(ra);
        Assert.Equal(["audio_max_timing_skew", "system_directory"], found.Select(s => s.Key));
        Assert.Equal("audio_max_timing_skew", Assert.Single(found, s => SettingRules.CanBeAdded(s.Key, s.Section, s.Now)).Key);
    }
}

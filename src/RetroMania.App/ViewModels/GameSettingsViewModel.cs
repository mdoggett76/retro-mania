using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroMania.App.Services;
using RetroMania.Core.Data;
using RetroMania.Core.Emulators;
using RetroMania.Core.Platforms;

namespace RetroMania.App.ViewModels;

public sealed record Choice<T>(string Name, T Value)
{
    public override string ToString() => Name;
}

/// <summary>
/// One game's own settings: which emulator and core run it, and how the picture looks. Everything
/// starts from the platform's recommended preset; saving a value the same as the preset still
/// stores it, so later changes to the presets don't change a game the user tuned.
/// </summary>
public sealed partial class GameSettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly GameRecord _game;
    private readonly PlatformInfo _platform;

    public GameSettingsViewModel(AppServices services, GameRecord game)
    {
        _services = services;
        _game = game;
        _platform = PlatformCatalog.Find(game.PlatformId) ?? PlatformCatalog.All[0];
        Title = game.Title;
        var files = services.Db.GetFiles(game.Id);
        var fromCollection = game.Emulator is nameof(EmulatorKind.C64Dreams) or nameof(EmulatorKind.ExoDos);
        IsPackage = _platform.IsStore || fromCollection || (files.Count > 0 && files[0].RelativePath.EndsWith(".rp9", System.StringComparison.OrdinalIgnoreCase));
        PackageHint = _platform.IsStore
            ? $"This game belongs to {_platform.Name}, which starts it, updates it and keeps its saves. Change its settings in the game or in {_platform.Name}."
            : game.Emulator == nameof(EmulatorKind.ExoDos)
            ? "This game comes from eXoDOS, so it runs in the DOSBox build and settings the collection chose for it. It is unzipped the first time you play it."
            : fromCollection
            ? "This game comes from C64 Dreams, so it runs with the collection's own RetroArch and the settings its curator chose for it: joystick port, disk drive, cropping, manual and music."
            : $"This game is a {(_platform.Id == "c64" ? "C64" : "Amiga")} Forever package, so it runs in {(_platform.Id == "c64" ? "C64" : "Amiga")} Forever with the settings saved inside the package. Change them in that app.";
        PlatformName = _platform.Name;

        Emulators = [new Choice<EmulatorKind?>($"Recommended ({GameLauncher.DisplayName(_platform.Emulator)})", null),
            .. GameLauncher.EmulatorsFor(_platform).Select(k => new Choice<EmulatorKind?>(GameLauncher.DisplayName(k), k))];
        var ra = services.RetroArch;
        Cores = [new Choice<string?>("Automatic (first installed)", null),
            .. _platform.Cores.Where(c => ra?.HasCore(c) == true).Select(c => new Choice<string?>(ra!.CoreDisplayName(c), c))];

        Emulator = Emulators.FirstOrDefault(e => e.Value?.ToString() == game.Emulator) ?? Emulators[0];
        Core = Cores.FirstOrDefault(c => c.Value == game.Core) ?? Cores[0];
        Load(DisplaySettings.For(_platform.Id, game.Display));
        IsCustom = game.Display is not null;
    }

    public string Title { get; }

    /// <summary>An RP9 package, which Amiga Forever or C64 Forever runs with its own settings.</summary>
    public bool IsPackage { get; }
    public bool IsNotPackage => !IsPackage;
    public string PackageHint { get; }
    public string PlatformName { get; }

    public IReadOnlyList<Choice<EmulatorKind?>> Emulators { get; }
    public IReadOnlyList<Choice<string?>> Cores { get; }

    public IReadOnlyList<Choice<ShaderChoice>> Shaders { get; } =
    [
        new("CRT (rich, with glow)", ShaderChoice.Crt),
        new("CRT (light and fast)", ShaderChoice.CrtLight),
        new("Scanlines only", ShaderChoice.Scanlines),
        new("LCD grid (handhelds)", ShaderChoice.Lcd),
        new("Sharp pixels, no shader", ShaderChoice.Off),
        new("Keep the emulator's own setting", ShaderChoice.Unchanged),
    ];

    public IReadOnlyList<Choice<AspectChoice>> Aspects { get; } =
    [
        new("As the console showed it", AspectChoice.Core),
        new("4:3", AspectChoice.FourByThree),
        new("16:9", AspectChoice.Wide),
        new("Fill the screen", AspectChoice.Fill),
    ];

    public IReadOnlyList<Choice<int>> Rotations { get; } =
    [
        new("None", 0),
        new("90° clockwise", 1),
        new("180°", 2),
        new("90° anticlockwise", 3),
    ];

    public IReadOnlyList<Choice<int>> RunAheads { get; } =
    [
        new("Off", 0),
        new("1 frame", 1),
        new("2 frames", 2),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesRetroArch), nameof(UsesMame), nameof(HasPicture))]
    public partial Choice<EmulatorKind?> Emulator { get; set; }

    [ObservableProperty]
    public partial bool Bezel { get; set; } = true;

    [ObservableProperty]
    public partial Choice<string?> Core { get; set; }

    [ObservableProperty]
    public partial Choice<ShaderChoice> Shader { get; set; } = null!;

    [ObservableProperty]
    public partial bool IntegerScale { get; set; }

    [ObservableProperty]
    public partial Choice<AspectChoice> Aspect { get; set; } = null!;

    [ObservableProperty]
    public partial Choice<int> Rotation { get; set; } = null!;

    [ObservableProperty]
    public partial Choice<int> RunAhead { get; set; } = null!;

    /// <summary>True once the game has its own display settings.</summary>
    [ObservableProperty]
    public partial bool IsCustom { get; set; }

    /// <summary>Display settings apply to RetroArch; Dolphin and PCSX2 keep their own.</summary>
    public bool UsesRetroArch => !IsPackage && (Emulator.Value ?? _platform.Emulator) == EmulatorKind.RetroArch;

    public bool UsesMame => !IsPackage && (Emulator.Value ?? _platform.Emulator) == EmulatorKind.Mame;

    /// <summary>Retro Mania sets the picture for RetroArch and MAME launches.</summary>
    public bool HasPicture => UsesRetroArch || UsesMame;

    public string StandaloneHint => "Dolphin and PCSX2 use their own graphics settings, which you can change in the emulator.";

    public bool Saved { get; private set; }

    private void Load(DisplaySettings d)
    {
        Shader = Shaders.FirstOrDefault(s => s.Value == d.Shader) ?? Shaders[0];
        IntegerScale = d.IntegerScale;
        Aspect = Aspects.FirstOrDefault(a => a.Value == d.Aspect) ?? Aspects[0];
        Rotation = Rotations.FirstOrDefault(r => r.Value == d.Rotation) ?? Rotations[0];
        RunAhead = RunAheads.FirstOrDefault(r => r.Value == d.RunAhead) ?? RunAheads[0];
        Bezel = d.Bezel;
    }

    private DisplaySettings Current() => new()
    {
        Shader = Shader.Value,
        IntegerScale = IntegerScale,
        Aspect = Aspect.Value,
        Rotation = Rotation.Value,
        RunAhead = UsesMame ? 0 : RunAhead.Value,
        Bezel = Bezel,
    };

    [RelayCommand]
    private void UseRecommended()
    {
        Load(DisplaySettings.Recommended(_platform.Id));
        Emulator = Emulators[0];
        Core = Cores[0];
        IsCustom = false;
    }

    [RelayCommand]
    private void Save()
    {
        var display = Current();
        var json = display == DisplaySettings.Recommended(_platform.Id) ? null : display.ToJson();
        _services.Db.SaveGameSetup(_game.Id, Emulator.Value?.ToString(), Core.Value, json);
        _game.Emulator = Emulator.Value?.ToString();
        _game.Core = Core.Value;
        _game.Display = json;
        Saved = true;
    }
}

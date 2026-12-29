using System.Globalization;

namespace RetroMania.Core.Doctor;

/// <summary>
/// The MAME options the assistant may change, each with the values it may take. They are added to MAME's command
/// line when a game starts; MAME's own files (mame.ini, its cfg folder) are never written. No paths, no cheats and
/// no button assignments: anything else an AI asks for is shown to the user as a step to do by hand.
/// </summary>
public static class MameSettings
{
    private static bool Bool(string v) => v is "0" or "1";

    private static Func<string, bool> Int(int min, int max) =>
        v => int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> Number(double min, double max) =>
        v => double.TryParse(v, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;

    private static Func<string, bool> OneOf(params string[] values) => v => values.Contains(v, StringComparer.Ordinal);

    public sealed record Setting(string Key, string Meaning, Func<string, bool> Accepts, string Values, string Default)
    {
        /// <summary>An on-or-off option: MAME takes it as "-name" or "-noname", with no value after it.</summary>
        public bool IsSwitch => Values == "0, 1";

        /// <summary>The option as MAME's command line takes it.</summary>
        public IEnumerable<string> Args(string value) => IsSwitch ? [value == "1" ? "-" + Key : "-no" + Key] : ["-" + Key, value];
    }

    public static IReadOnlyList<Setting> All { get; } =
    [
        new("joystick", "read game controllers at all", Bool, "0, 1", "1"),
        new("joystickprovider", "how controllers are read: winhybrid reads Xbox-style pads through XInput and others through DirectInput; dinput reads every pad through DirectInput, which helps when a pad is seen but its buttons do nothing; xinput reads Xbox-style pads only",
            OneOf("auto", "winhybrid", "dinput", "xinput"), "auto, winhybrid, dinput, xinput", "auto"),
        new("joystick_deadzone", "how far a stick must move before it counts; raise it for a stick that drifts", Number(0, 0.9), "0 to 0.9", "0.15"),
        new("joystick_saturation", "how far a stick must move to count as fully pushed", Number(0.3, 1), "0.3 to 1", "0.85"),
        new("joystick_threshold", "how far an analog stick must move to act as a digital direction", Number(0.05, 0.9), "0.05 to 0.9", "0.3"),
        new("joystick_contradictory", "allow left+right or up+down together", Bool, "0, 1", "0"),
        new("mouse", "let the mouse play (trackball, spinner and gun games)", Bool, "0, 1", "0"),
        new("lightgun", "read light gun devices", Bool, "0, 1", "0"),
        new("background_input", "keep reading controllers when MAME's window is not the one in front", Bool, "0, 1", "0"),
        new("coin_lockout", "ignore coins when the game's machine would have refused them", Bool, "0, 1", "1"),
        new("waitvsync", "wait for the screen's refresh; cures tearing", Bool, "0, 1", "0"),
        new("syncrefresh", "run at the screen's refresh rate instead of the game's own; changes speed and pitch", Bool, "0, 1", "0"),
        new("throttle", "keep the game to its real speed; 0 runs as fast as the PC can", Bool, "0, 1", "1"),
        new("speed", "speed as a multiple of the game's real speed", Number(0.25, 4), "0.25 to 4", "1"),
        new("autoframeskip", "skip frames automatically when the PC can't keep up", Bool, "0, 1", "0"),
        new("frameskip", "frames skipped out of every 12", Int(0, 10), "0 to 10", "0"),
        new("lowlatency", "draw each frame as late as possible to cut input delay", Bool, "0, 1", "0"),
        new("sound", "how sound reaches Windows", OneOf("auto", "wasapi", "xaudio2", "portaudio", "none"), "auto, wasapi, xaudio2, portaudio, none", "auto"),
        new("samplerate", "sound output rate in Hz", OneOf("22050", "44100", "48000", "96000"), "22050, 44100, 48000, 96000", "48000"),
        new("volume", "volume change in decibels", Int(-32, 0), "-32 to 0", "0"),
        new("audio_latency", "sound buffer; higher cures crackling, lower cuts delay", Number(0, 5), "0 to 5", "0"),
    ];

    private static readonly Dictionary<string, Setting> ByKey = All.ToDictionary(s => s.Key, StringComparer.Ordinal);

    public static bool IsAllowed(string key, string value) => ByKey.TryGetValue(key, out var s) && s.Accepts(value);

    public static Setting? Find(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>What the assistant is told about playing a MAME game with a controller, so it starts from how MAME really behaves.</summary>
    public const string Knowledge = """
        How MAME works with controllers, unless the user has changed it in MAME's own menu:
        - An arcade game does nothing until a coin goes in. On an Xbox-style pad Back/Select (the small left button)
          inserts a coin and Start starts a one-player game; on the keyboard 5 inserts a coin and 1 starts.
        - The stick or d-pad moves; A, B, X and Y are buttons 1 to 4. On the keyboard: arrow keys, Ctrl, Alt, Space.
        - MAME reads the controllers that are switched on when the game starts. One connected or woken afterwards is
          not seen until the game is started again.
        - Player 1 is the first controller MAME finds (XInput slot 1). If something else holds that slot (a second
          pad, a wheel, a virtual controller made by other software), the pad in the user's hands is player 2 and
          seems dead in a one-player game. Switching the other device off, or unplugging it, and starting the game
          again fixes that.
        - A PlayStation, Switch or generic pad is not XInput. MAME reads it through DirectInput, and its buttons can
          be numbered differently; joystickprovider dinput can help, or the pad's buttons are assigned in MAME's
          menu: press Tab in the game, Input Settings, Input Assignments (this system).
        - Tab opens MAME's menu, P pauses, Esc leaves the game.
        """;
}

using RetroMania.Core.Platforms;

namespace RetroMania.Core.Companion;

/// <summary>One line of a controls table: what a button on today's pad does on the old machine.</summary>
public sealed record PadControl(string Pad, string Does);

/// <summary>What the Game Companion shows for a machine: its usual controls, how games on it start, and the shortcuts that work while playing.</summary>
public sealed record CompanionGuide(
    IReadOnlyList<PadControl> Controls,
    string? ControlsNote,
    IReadOnlyList<string> Starting,
    IReadOnlyList<string> Shortcuts)
{
    /// <summary>The pad combination and the keys that open and close the companion during a game.</summary>
    public const string PadShortcut = "View + Y";
    public const string KeyShortcut = "Ctrl+Shift+H";

    private static PadControl C(string pad, string does) => new(pad, does);

    private static readonly PadControl[] Move = [C("D-pad or left stick", "Move")];

    /// <summary>The guide for a machine. Pad buttons are named as on an Xbox pad, by position.</summary>
    public static CompanionGuide For(PlatformInfo platform)
    {
        var (controls, note, starting) = Machine(platform);
        return new CompanionGuide(controls, note, starting, ShortcutsFor(platform));
    }

    private static List<string> ShortcutsFor(PlatformInfo platform)
    {
        var list = new List<string>
        {
            $"{PadShortcut} on the pad, or {KeyShortcut} on the keyboard, opens and closes this panel.",
        };
        if (platform.Emulator == EmulatorKind.Store)
            return list;
        list.Add("Hold View + Menu for a second to close the game and return to Retro Mania. Ctrl+Shift+Q does the same from the keyboard.");
        if (platform.Emulator is EmulatorKind.RetroArch or EmulatorKind.C64Dreams)
            list.Add("F1 opens RetroArch's menu: save and load states, change discs under Disc Control, and change Controls or Core Options.");
        return list;
    }

    private static (IReadOnlyList<PadControl> Controls, string? Note, IReadOnlyList<string> Starting) Machine(PlatformInfo platform)
    {
        const string remapped = "These are the emulator's usual settings. If you changed the controls in the emulator, yours apply.";
        switch (platform.Id)
        {
            case "arcade":
                return ([.. Move, C("View", "Insert a coin"), C("Menu", "Start, player 1"), C("A, B, X, Y", "Buttons 1 to 4"), C("LB, RB", "Buttons 5 and 6")],
                    "Each cabinet had its own buttons, so which pad button does what differs from game to game. On the keyboard, 5 inserts a coin, 1 starts and Tab opens MAME's menu, where Input (this machine) shows and changes this game's buttons.",
                    ["Insert a coin first, then press start: View, then Menu. Nothing happens on the title screen until a coin is in.",
                     "Some games check their memory for a few seconds before the title screen appears."]);
            case "nes" or "gb" or "gbc":
                return ([.. Move, C("A", "B"), C("B", "A"), C("View", "Select"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button: it starts the game and usually pauses it."]);
            case "snes" or "nds":
                return ([.. Move, C("A", "B"), C("B", "A"), C("X", "Y"), C("Y", "X"), C("LB, RB", "L and R"), C("View", "Select"), C("Menu", "Start")],
                    platform.Id == "nds" ? "The touch screen is worked with the mouse. " + remapped : remapped,
                    ["Menu is the Start button: it starts the game and usually pauses it."]);
            case "gba":
                return ([.. Move, C("A", "B"), C("B", "A"), C("LB, RB", "L and R"), C("View", "Select"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button: it starts the game and usually pauses it."]);
            case "n64":
                return ([C("Left stick", "Analogue stick"), C("D-pad", "D-pad"), C("A", "A"), C("X", "B"), C("Right stick", "The four C buttons"),
                         C("LT", "Z"), C("LB, RB", "L and R"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button."]);
            case "megadrive" or "32x" or "segacd":
                return ([.. Move, C("X", "A"), C("A", "B"), C("B", "C"), C("LB, Y, RB", "X, Y and Z on a six-button pad"), C("View", "Mode"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button: it starts the game and usually pauses it."]);
            case "mastersystem" or "gamegear":
                return ([.. Move, C("A", "Button 1"), C("B", "Button 2"), C("Menu", platform.Id == "gamegear" ? "Start" : "Pause")], remapped,
                    [platform.Id == "gamegear" ? "Menu is the Start button." : "The Master System has no Start button: button 1 starts most games, and Menu is the console's Pause."]);
            case "pce":
                return ([.. Move, C("A", "II"), C("B", "I"), C("View", "Select"), C("Menu", "Run")], remapped,
                    ["Menu is the Run button, which starts and pauses most games."]);
            case "psx" or "ps2":
                return ([C("D-pad", "D-pad"), C("Sticks", "Analogue sticks"), C("A", "Cross"), C("B", "Circle"), C("X", "Square"), C("Y", "Triangle"),
                         C("LB, RB", "L1 and R1"), C("LT, RT", "L2 and R2"), C("View", "Select"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button.", "A game on several discs asks for the next one when it is time: change it from the emulator's menu."]);
            case "saturn":
                return ([.. Move, C("A, B", "A and B"), C("X, Y", "X and Y"), C("LB, RB or LT, RT", "C, Z, L and R, depending on the core"), C("Menu", "Start")],
                    "The Saturn pad has six face buttons and today's pads have four, so cores spread them differently: check Controls in RetroArch's menu (F1).",
                    ["Menu is the Start button."]);
            case "dreamcast":
                return ([C("Left stick", "Analogue stick"), C("D-pad", "D-pad"), C("A, B, X, Y", "A, B, X and Y"), C("LT, RT", "L and R triggers"), C("Menu", "Start")], remapped,
                    ["Menu is the Start button.", "The first start may ask for the date and time: press A to accept."]);
            case "atari2600":
                return ([.. Move, C("A", "Fire"), C("View", "Select: choose the game variation"), C("Menu", "Reset: start the game")], remapped,
                    ["Menu is the console's Reset switch, which starts a game. View is its Select switch, which steps through the variations first."]);
            case "lynx":
                return ([.. Move, C("A", "B"), C("B", "A"), C("LB, RB", "Option 1 and Option 2"), C("Menu", "Pause")], remapped,
                    ["Most games start with A or B from the title screen."]);
            case "amiga":
                return ([C("D-pad or left stick", "Joystick"), C("A", "Fire"), C("B", "Second fire button"), C("Right stick", "Mouse pointer"),
                         C("LT, RT", "Left and right mouse buttons"), C("View", "On-screen keyboard")], remapped,
                    ["Most games start with fire. Some wait for the left mouse button: that is LT.",
                     "A game that asks for a key, such as F1 or Space, takes it from the on-screen keyboard: press View.",
                     "A game on several disks asks for the next one by name. Click the left stick (or press End) to take the disk out, click the right stick (or Page Down) for the next disk, Page Up for the one before, then the left stick or End again to put it in.",
                     "Cracked copies often show an intro or a trainer menu first: fire or the left mouse button moves on."]);
            case "cd32":
                return ([.. Move, C("A", "Red"), C("B", "Blue"), C("X", "Green"), C("Y", "Yellow"), C("LB, RB", "Rewind and Fast forward shoulders"),
                         C("Menu", "Play / Pause"), C("View", "On-screen keyboard")], remapped,
                    ["Menu is the pad's Play button, which starts most CD32 games.",
                     "Arcade conversions may want a coin first: fire (A) inserts one and up on the stick starts.",
                     "The CD32's own boot animation plays for a few seconds before the game loads."]);
            case "c64":
                return ([C("D-pad or left stick", "Joystick"), C("A", "Fire"), C("View", "On-screen keyboard")],
                    platform.Emulator == EmulatorKind.RetroArch ? remapped
                        : "Games from C64 Forever and C64 Dreams run in those collections' own setup, which may place the keyboard and menus differently.",
                    ["Most games start with fire. Many read the joystick in port 2 and a few in port 1: if fire does nothing, swap the port in RetroArch's menu (F1), Core Options.",
                     "Title screens often ask for a key: Space, or F1, F3, F5 and F7 to choose options. Take them from the on-screen keyboard with View.",
                     "Tape and disk games can take a minute to load, sometimes with a blank or striped screen."]);
            case "dos":
                return ([C("Keyboard and mouse", "Almost every DOS game is played with these"), C("Pad", "Only in games with joystick support, set up in the game's own options")], null,
                    ["Many games ask about sound or controls the first time they run: the usual answers are Sound Blaster, address 220, IRQ 7, DMA 1.",
                     "Esc usually skips an intro, and Alt+Enter switches between a window and the full screen.",
                     "eXoDOS games open with the collection's own menu, which offers the manual and extras before the game."]);
            case "gc" or "wii":
                return ([C("Left stick", "Control stick"), C("Right stick", "C stick"), C("A, B, X, Y", "A, B, X and Y"), C("LT, RT", "L and R"), C("RB", "Z"), C("Menu", "Start")],
                    "These are Dolphin's usual settings for an Xbox pad. Wii games made for the Wii Remote need it set up in Dolphin under Controllers.",
                    ["Menu is the Start button."]);
            case "zxspectrum" or "amstradcpc" or "msx" or "atari800" or "atarist" or "vic20" or "x68000":
                return ([C("D-pad or left stick", "Joystick"), C("A", "Fire"), C("Keyboard", "Menus, and games that have no joystick option")],
                    "This is a home computer, so many games are played from the keyboard. " + remapped,
                    ["Tape and disk games can take a while to load, sometimes with a striped or blank screen.",
                     "Many games first ask which controls to use: choose a joystick option (Kempston on the Spectrum) to play with the pad.",
                     "RetroArch's menu (F1), Core Options, sets the computer model when a game needs a particular one."]);
            case "colecovision" or "intellivision":
                return ([.. Move, C("A, B", "The side fire buttons"), C("Keyboard 0 to 9", "The controller's number pad")], remapped,
                    ["Most games start by picking a skill level on the number pad: press 1 on the keyboard.",
                     "The number pad can be put on pad buttons in RetroArch's menu (F1), Controls."]);
            case "psp":
                return ([C("D-pad", "D-pad"), C("Left stick", "Analogue nub"), C("A", "Cross"), C("B", "Circle"), C("X", "Square"), C("Y", "Triangle"), C("LB, RB", "L and R"), C("View", "Select"), C("Menu", "Start")],
                    remapped, ["Menu is the Start button."]);
            case "vectrex":
                return ([C("Left stick", "Joystick"), C("A, B, X, Y", "Buttons 1 to 4")], remapped,
                    ["Games start from their title screen with a button; a few first ask for the number of players with buttons 1 and 2."]);
            case "3do":
                return ([.. Move, C("A", "B"), C("B", "C"), C("X", "A"), C("LB, RB", "L and R"), C("View", "X (stop)"), C("Menu", "P (play and pause)")], remapped,
                    ["Menu is the pad's P button, which starts and pauses most games."]);
            case "jaguar":
                return ([.. Move, C("A, B, X", "The pad's B, A and C, depending on the core"), C("View", "Option"), C("Menu", "Pause")],
                    "The Jaguar pad also has a number pad that some games need: check Controls in RetroArch's menu (F1).",
                    ["Most games start with any of the three fire buttons."]);
        }
        if (platform.Emulator == EmulatorKind.Store)
            return ([], "This is a PC game: it uses its own controls, shown in its options menu.", []);
        return ([.. Move, C("A, B, X, Y", "The machine's main buttons"), C("Menu", "Start")], remapped, ["Menu is usually the Start button."]);
    }
}

using System.Text.RegularExpressions;

namespace RetroMania.Core.Bios;

/// <summary>One BIOS file an emulator can use, as libretro's System.dat lists it.</summary>
public sealed record BiosFile(string Name, long Size, string Md5);

/// <summary>
/// A set of interchangeable BIOS files, any one of which is enough (for example one PlayStation
/// BIOS for any region). <see cref="Blocking"/> groups stop a game launching when none is present.
/// </summary>
public sealed record BiosGroup(string PlatformId, string Label, IReadOnlyList<BiosFile> Files, bool Required, bool Blocking, string? Note = null);

/// <summary>
/// What each platform needs, built from libretro-database's System.dat (file names and MD5s) and
/// a short curated list of which files the default cores actually require. Nothing is downloaded
/// except that list of names and checksums: the files themselves always come from the user.
/// </summary>
public static partial class BiosCatalog
{
    public const string SystemDatUrl = "https://raw.githubusercontent.com/libretro/libretro-database/master/dat/System.dat";

    private sealed record Spec(string PlatformId, string Section, string Label, string Pattern, bool Required, bool Blocking, string? Note = null);

    private static readonly Spec[] Specs =
    [
        new("psx", "Sony - PlayStation", "PlayStation BIOS", @"^scph(5500|5501|5502|5552|7001|7002|7003|7502|1001|1002|3000|3500|5000|101|102A|102B)\.bin$", true, true,
            "Any one region works. SCPH-5502 or SCPH-5552 is the European one."),
        new("ps2", "Sony - PlayStation 2", "PlayStation 2 BIOS", @"^pcsx2/bios/", true, true,
            "Any one console's BIOS works; a European one suits PAL discs."),
        new("segacd", "Sega - Mega CD - Sega CD", "Mega-CD BIOS", @"^bios_CD_[EUJ]\.bin$", true, true,
            "One per region: E for European discs, U for American, J for Japanese."),
        new("saturn", "Sega - Saturn", "Saturn BIOS", @"^(mpr-17933|sega_101|saturn_bios)\.bin$", true, false,
            "The Mednafen Saturn core needs mpr-17933.bin (Europe and USA) or sega_101.bin (Japan)."),
        new("cd32", "Commodore - Amiga", "CD32 Kickstart and extended ROM", @"^kick40060\.CD32(\.ext)?$", true, true,
            "Both files are needed."),
        new("amiga", "Commodore - Amiga", "Amiga Kickstart ROMs", @"^kick\d+\.A(500|600|1200)$", false, false,
            "PUAE has a built-in replacement, but real Kickstarts run more games. Kickstart 1.3 (kick34005.A500) and 3.1 (kick40068.A1200) cover most."),
        new("lynx", "Atari - Lynx", "Lynx boot ROM", @"^lynxboot\.img$", true, false,
            "The Handy core won't start games without it."),
        new("dreamcast", "Sega - Dreamcast", "Dreamcast BIOS", @"^dc/(dc_boot|flash)\.bin$", false, false,
            "Flycast can boot without them, but some games need the real BIOS."),
        new("nds", "Nintendo - Nintendo DS", "Nintendo DS BIOS and firmware", @"^(bios7|bios9|firmware)\.bin$", false, false,
            "melonDS has free replacements; the real files improve compatibility."),
        new("gba", "Nintendo - Game Boy Advance", "Game Boy Advance BIOS", @"^gba_bios\.bin$", false, false, "Shows the boot logo and fixes a few games."),
        new("gb", "Nintendo - Gameboy", "Game Boy boot ROM", @"^(dmg_boot|gb_bios)\.bin$", false, false),
        new("gbc", "Nintendo - Gameboy Color", "Game Boy Color boot ROM", @"^(cgb_boot|gbc_bios)\.bin$", false, false),
        new("mastersystem", "Sega - Master System - Mark III", "Master System BIOS", @"^bios(_[EUJ])?\.sms$", false, false),
        new("gamegear", "Sega - Game Gear", "Game Gear BIOS", @"^bios\.gg$", false, false),
        new("32x", "Sega - 32X", "32X BIOS", @"^32X_[GMS]_BIOS\.bin$", false, false),
        new("pce", "NEC - PC Engine - TurboGrafx 16 - SuperGrafx", "PC Engine CD system card", @"^syscard3\.pce$", false, false,
            "Only needed for CD-ROM games."),
        new("jaguar", "Atari - Jaguar", "Jaguar boot ROM", @"^jagboot\.rom$", false, false),
        new("pcecd", "NEC - PC Engine - TurboGrafx 16 - SuperGrafx", "PC Engine CD system card", @"^syscard3\.pce$", true, true,
            "Every CD game needs the Super CD-ROM system card, version 3."),
        new("neogeocd", "SNK - NeoGeo CD", "Neo Geo CD BIOS", @"^neocd/(neocd_s?z\.rom|neocd\.bin|front-sp1\.bin|neocd_s?[ft]\.rom)$", true, true,
            "Any one works. It goes in a folder named neocd, and the core also wants 000-lo.lo beside it."),
        new("3do", "3DO Company, The - 3DO", "3DO BIOS", @"^(panafz10|panafz1|panafz10-norsa|panafz1j|goldstar|sanyotry)\.bin$", true, true,
            "Any one console's BIOS works; panafz10.bin is the usual choice."),
        new("atarist", "Atari - ST", "Atari ST TOS", @"^tos\.img$", true, true,
            "Hatari needs a TOS image named tos.img; TOS 1.02 or 1.04 suits most games."),
        new("colecovision", "Coleco - ColecoVision", "ColecoVision BIOS", @"^colecovision\.rom$", true, true),
        new("intellivision", "Mattel - Intellivision", "Intellivision Executive and graphics ROMs", @"^(exec|grom)\.bin$", true, true,
            "Both files are needed."),
        new("odyssey2", "Magnavox - Odyssey2", "Odyssey 2 BIOS", @"^o2rom\.bin$", true, true),
        new("channelf", "Fairchild Channel F", "Channel F BIOS", @"^(sl31253|sl31254)\.bin$", true, true,
            "Both files are needed."),
        new("x68000", "Sharp - X68000", "X68000 system ROMs", @"^keropi/(iplrom|cgrom)\.dat$", true, true,
            "Both files are needed, in a folder named keropi."),
        new("atari5200", "Atari - 5200", "Atari 5200 BIOS", @"^5200\.rom$", false, false,
            "The core has a built-in replacement; the real BIOS runs more games."),
        new("atari7800", "Atari - 7800", "Atari 7800 BIOS", @"^7800 BIOS \([EU]\)\.rom$", false, false,
            "Only shows the start-up logo; games run without it."),
        new("atari800", "Atari - 400-800", "Atari 8-bit system ROMs", @"^(ATARIXL|ATARIBAS|ATARIOSB)\.ROM$", false, false,
            "The core has a built-in replacement; the real ROMs run more games."),
        new("pokemini", "Nintendo - Pokemon Mini", "Pokémon Mini BIOS", @"^bios\.min$", false, false,
            "The core has a free replacement."),
    ];

    [GeneratedRegex("""rom \( name (?:"(?<q>[^"]+)"|(?<n>\S+)) size (?<size>\d+) crc \S+ md5 (?<md5>[0-9a-fA-F]{32})""")]
    private static partial Regex RomLine();

    [GeneratedRegex("""^\s*comment "(?<c>[^"]+)"\s*$""")]
    private static partial Regex CommentLine();

    /// <summary>Builds the groups from System.dat's text.</summary>
    public static IReadOnlyList<BiosGroup> Parse(string systemDat)
    {
        var sections = new Dictionary<string, List<BiosFile>>(StringComparer.Ordinal);
        List<BiosFile>? current = null;
        foreach (var line in systemDat.Split('\n'))
        {
            if (CommentLine().Match(line) is { Success: true } c)
            {
                current = [];
                sections[c.Groups["c"].Value] = current;
                continue;
            }
            if (current is not null && RomLine().Match(line) is { Success: true } m)
            {
                var name = m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["n"].Value;
                current.Add(new BiosFile(name, long.Parse(m.Groups["size"].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups["md5"].Value.ToLowerInvariant()));
            }
        }

        var groups = new List<BiosGroup>();
        foreach (var spec in Specs)
        {
            if (!sections.TryGetValue(spec.Section, out var files))
                continue;
            var re = new Regex(spec.Pattern, RegexOptions.IgnoreCase);
            var matched = files.Where(f => re.IsMatch(f.Name)).ToList();
            if (matched.Count > 0)
                groups.Add(new BiosGroup(spec.PlatformId, spec.Label, matched, spec.Required, spec.Blocking, spec.Note));
        }
        return groups;
    }

    /// <summary>Groups where every listed file is needed rather than any one of them.</summary>
    public static bool NeedsAll(BiosGroup group) => group.PlatformId is "cd32" or "intellivision" or "channelf" or "x68000";
}

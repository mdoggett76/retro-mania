using System.Text;

namespace RetroMania.Core.Emulators;

/// <summary>Something a program needs that isn't on this PC: what it is, the files that showed it, and where to get it.</summary>
public sealed record MissingPart(string Name, IReadOnlyList<string> Files, string? DownloadUrl);

/// <summary>
/// Reads which Windows libraries (DLLs) a program asks for when it starts, and finds the ones that are neither
/// beside it nor part of Windows. Old games often leave out a runtime they were built with; Windows then shows
/// one error box for each missing file. Checking first lets Retro Mania say what is needed in one message.
/// </summary>
public static class ProgramNeeds
{
    /// <summary>The libraries a program file asks for at start-up, and whether it is a 64-bit program. Null when the file isn't a Windows program.</summary>
    public static (bool Is64Bit, IReadOnlyList<string> Libraries)? Read(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var r = new BinaryReader(file);
            if (file.Length < 0x40 || r.ReadUInt16() != 0x5A4D)
                return null;
            file.Position = 0x3C;
            var pe = r.ReadUInt32();
            if (pe + 24 > file.Length)
                return null;
            file.Position = pe;
            if (r.ReadUInt32() != 0x00004550)
                return null;
            file.Position = pe + 6;
            var sections = r.ReadUInt16();
            file.Position = pe + 20;
            var optionalSize = r.ReadUInt16();
            var optional = pe + 24;
            file.Position = optional;
            var magic = r.ReadUInt16();
            if (magic is not (0x10B or 0x20B))
                return null;
            var is64 = magic == 0x20B;
            // The table of imports is the second entry of the data directory.
            file.Position = optional + (is64 ? 112 : 96) + 8;
            var importRva = r.ReadUInt32();
            if (importRva == 0)
                return (is64, []);

            var table = new List<(uint Rva, uint Size, uint Raw)>();
            file.Position = optional + optionalSize;
            for (var i = 0; i < sections && file.Position + 40 <= file.Length; i++)
            {
                file.Position += 8;
                var virtualSize = r.ReadUInt32();
                var rva = r.ReadUInt32();
                var rawSize = r.ReadUInt32();
                var raw = r.ReadUInt32();
                file.Position += 16;
                table.Add((rva, Math.Max(virtualSize, rawSize), raw));
            }
            long? Offset(uint rva)
            {
                foreach (var s in table)
                {
                    if (rva >= s.Rva && rva < s.Rva + s.Size)
                        return rva - s.Rva + s.Raw;
                }
                return null;
            }

            var names = new List<string>();
            if (Offset(importRva) is not { } at)
                return (is64, names);
            for (var i = 0; i < 512; i++)
            {
                file.Position = at + i * 20L + 12;
                if (file.Position + 8 > file.Length)
                    break;
                var nameRva = r.ReadUInt32();
                if (nameRva == 0)
                    break;
                if (Offset(nameRva) is not { } nameAt || nameAt >= file.Length)
                    continue;
                file.Position = nameAt;
                var bytes = new List<byte>();
                for (int b; bytes.Count < 260 && (b = file.ReadByte()) > 0;)
                    bytes.Add((byte)b);
                if (bytes.Count > 0)
                    names.Add(Encoding.ASCII.GetString([.. bytes]));
            }
            return (is64, names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>The folders Windows looks in for a program's libraries, after the program's own folder.</summary>
    private static IReadOnlyList<string> WindowsFolders(bool is64)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length == 0)
            return [];
        // A 32-bit program on 64-bit Windows is given SysWOW64 in place of System32.
        var system = !is64 && Environment.Is64BitOperatingSystem ? "SysWOW64" : "System32";
        // Then the folders on the PATH, where some runtimes put themselves.
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [Path.Combine(windows, system), windows, .. path];
    }

    /// <summary>
    /// The Visual C++ 2005 and 2008 runtimes are kept in Windows' side-by-side store and found through the
    /// program's manifest, not by looking in folders, so their absence can't be told this way.
    /// </summary>
    private static bool IsSideBySide(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        return VisualCPrefixes.Any(p => stem.StartsWith(p, StringComparison.Ordinal) && stem[p.Length..] is var rest
            && (rest.StartsWith("80", StringComparison.Ordinal) || rest.StartsWith("90", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The library files a program asks for that can't be found: beside it, or in Windows. Libraries beside the
    /// program are followed too, since one of them may ask for another that is missing.
    /// </summary>
    public static IReadOnlyList<string> MissingFiles(string program) =>
        MissingFiles(program, null);

    /// <summary>
    /// More missing files: ones asked for by libraries that sit beside the program but that it doesn't name at
    /// start-up. Games load such libraries when they need them (a picture loader, say), so these may or may not
    /// stop the game; they are worth naming once something is known to be missing.
    /// </summary>
    public static IReadOnlyList<string> MissingForLibrariesBeside(string program)
    {
        if (Read(program) is not { } main)
            return [];
        var folder = Path.GetDirectoryName(Path.GetFullPath(program))!;
        try
        {
            var beside = Directory.EnumerateFiles(folder, "*.dll").Take(200)
                .Where(f => Read(f) is { } library && library.Is64Bit == main.Is64Bit).Select(Path.GetFileName).OfType<string>();
            return Missing(folder, beside, WindowsFolders(main.Is64Bit));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<string> MissingFiles(string program, IReadOnlyList<string>? windowsFolders)
    {
        if (Read(program) is not { } main)
            return [];
        return Missing(Path.GetDirectoryName(Path.GetFullPath(program))!, main.Libraries, windowsFolders ?? WindowsFolders(main.Is64Bit));
    }

    private static IReadOnlyList<string> Missing(string folder, IEnumerable<string> libraries, IReadOnlyList<string> system)
    {
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(libraries);
        while (queue.Count > 0 && seen.Count < 400)
        {
            var name = queue.Dequeue();
            // Names that Windows answers itself, wherever a file of that name may be.
            if (!seen.Add(name) || name.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase) || name.Contains('\\') || name.Contains('/')
                || IsSideBySide(name))
                continue;
            var beside = Path.Combine(folder, name);
            if (File.Exists(beside))
            {
                foreach (var next in Read(beside)?.Libraries ?? [])
                    queue.Enqueue(next);
                continue;
            }
            if (!system.Any(s => File.Exists(Path.Combine(s, name))))
                missing.Add(name);
        }
        return missing;
    }

    private static readonly string[] VisualCPrefixes = ["msvcr", "msvcp", "vcruntime", "vccorlib", "vcomp", "mfc", "concrt", "atl"];

    /// <summary>Groups missing files by what supplies them, with where to get each: "msvcr120.dll" is Microsoft's Visual C++ 2013 runtime.</summary>
    public static IReadOnlyList<MissingPart> Explain(IReadOnlyList<string> missingFiles, bool is64)
    {
        var bits = is64 ? "64-bit" : "32-bit";
        var arch = is64 ? "x64" : "x86";
        (string Name, string? Url)? Supplier(string file)
        {
            var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (VisualCPrefixes.FirstOrDefault(p => stem.StartsWith(p, StringComparison.Ordinal)) is { } prefix)
            {
                var digits = new string(stem[prefix.Length..].TakeWhile(char.IsDigit).ToArray());
                const string All = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist";
                return digits switch
                {
                    "140" => ($"Microsoft's Visual C++ 2015 to 2022 runtime ({bits})", $"https://aka.ms/vs/17/release/vc_redist.{arch}.exe"),
                    "120" => ($"Microsoft's Visual C++ 2013 runtime ({bits})", $"https://aka.ms/highdpimfc2013{arch}enu"),
                    "110" => ($"Microsoft's Visual C++ 2012 runtime ({bits})", All),
                    "100" => ($"Microsoft's Visual C++ 2010 runtime ({bits})", All),
                    _ => null,
                };
            }
            if (stem.StartsWith("d3dx", StringComparison.Ordinal) || stem.StartsWith("d3dcompiler_4", StringComparison.Ordinal)
                || stem.StartsWith("xinput1_", StringComparison.Ordinal) || stem.StartsWith("xaudio2_", StringComparison.Ordinal)
                || stem.StartsWith("x3daudio1_", StringComparison.Ordinal) || stem.StartsWith("xactengine", StringComparison.Ordinal))
                return ("Microsoft's DirectX End-User Runtime (June 2010)", "https://www.microsoft.com/download/details.aspx?id=35");
            if (stem is "openal32")
                return ("OpenAL", "https://www.openal.org/downloads/");
            return null;
        }

        var parts = new List<MissingPart>();
        var own = new List<string>();
        foreach (var group in missingFiles.Select(f => (File: f, Supplier: Supplier(f))).GroupBy(x => x.Supplier))
        {
            if (group.Key is { } supplier)
                parts.Add(new MissingPart(supplier.Name, group.Select(x => x.File).ToList(), supplier.Url));
            else
                own.AddRange(group.Select(x => x.File));
        }
        // Anything else should have come in the game's own download.
        if (own.Count > 0)
            parts.Add(new MissingPart("Files that should have come with the game", own, null));
        return parts;
    }
}

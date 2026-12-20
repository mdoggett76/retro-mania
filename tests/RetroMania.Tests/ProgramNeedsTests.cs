using RetroMania.Core.Emulators;

namespace RetroMania.Tests;

public class ProgramNeedsTests
{
    /// <summary>A smallest Windows program file that asks for the libraries named.</summary>
    private static byte[] Program(bool is64, params string[] libraries)
    {
        var file = new byte[0x400 + 0x400];
        using var w = new BinaryWriter(new MemoryStream(file));
        w.Write((ushort)0x5A4D);
        w.Seek(0x3C, SeekOrigin.Begin);
        w.Write(0x80u);
        w.Seek(0x80, SeekOrigin.Begin);
        w.Write(0x00004550u);
        w.Write((ushort)(is64 ? 0x8664 : 0x14C));
        w.Write((ushort)1); // one section
        w.Seek(0x80 + 20, SeekOrigin.Begin);
        var optionalSize = (ushort)(is64 ? 240 : 224);
        w.Write(optionalSize);
        w.Seek(0x80 + 24, SeekOrigin.Begin);
        w.Write((ushort)(is64 ? 0x20B : 0x10B));
        // The import table's address, in the second data directory.
        w.Seek(0x80 + 24 + (is64 ? 112 : 96) + 8, SeekOrigin.Begin);
        w.Write(0x1000u);
        // The section: at 0x1000 in memory, 0x400 in the file.
        w.Seek(0x80 + 24 + optionalSize + 8, SeekOrigin.Begin);
        w.Write(0x400u);
        w.Write(0x1000u);
        w.Write(0x400u);
        w.Write(0x400u);
        var names = 0x200u;
        for (var i = 0; i < libraries.Length; i++)
        {
            w.Seek(0x400 + i * 20 + 12, SeekOrigin.Begin);
            w.Write(0x1000u + names);
            w.Seek((int)(0x400 + names), SeekOrigin.Begin);
            w.Write(System.Text.Encoding.ASCII.GetBytes(libraries[i] + "\0"));
            names += (uint)libraries[i].Length + 1;
        }
        return file;
    }

    [Fact]
    public void Reads_the_libraries_a_program_asks_for()
    {
        using var tmp = new TempDir();
        var exe = tmp.Write("game.exe", Program(true, "KERNEL32.dll", "MSVCR120.dll", "SDL2.dll"));
        Assert.True(ProgramNeeds.Read(exe)!.Value.Is64Bit);
        Assert.Equal(["KERNEL32.dll", "MSVCR120.dll", "SDL2.dll"], ProgramNeeds.Read(exe)!.Value.Libraries);
        Assert.False(ProgramNeeds.Read(tmp.Write("old.exe", Program(false, "USER32.dll")))!.Value.Is64Bit);
        Assert.Null(ProgramNeeds.Read(tmp.Write("notes.txt", "hello"u8.ToArray())));
        Assert.Null(ProgramNeeds.Read(Path.Combine(tmp.Path, "absent.exe")));
        Assert.Empty(ProgramNeeds.MissingFiles(tmp.Write("run.bat", "echo"u8.ToArray())));
    }

    [Fact]
    public void Finds_what_is_neither_beside_the_program_nor_in_windows()
    {
        using var tmp = new TempDir();
        var windows = Path.Combine(tmp.Path, "win");
        tmp.Write(@"win\KERNEL32.dll", Program(true));
        var exe = tmp.Write(@"game\game.exe", Program(true, "KERNEL32.dll", "MSVCR120.dll", "MSVCP120.dll", "SDL2.dll", "api-ms-win-crt-runtime-l1-1-0.dll", "MSVCR90.dll"));
        // SDL2 is beside the game, and asks for something that is nowhere.
        tmp.Write(@"game\SDL2.dll", Program(true, "KERNEL32.dll", "zlib1.dll"));
        var missing = ProgramNeeds.MissingFiles(exe, [windows]);
        Assert.Equal(["MSVCR120.dll", "MSVCP120.dll", "zlib1.dll"], missing);

        var parts = ProgramNeeds.Explain(missing, is64: true);
        Assert.Equal(2, parts.Count);
        Assert.Equal(("Microsoft's Visual C++ 2013 runtime (64-bit)", "https://aka.ms/highdpimfc2013x64enu"), (parts[0].Name, parts[0].DownloadUrl));
        Assert.Equal(["MSVCR120.dll", "MSVCP120.dll"], parts[0].Files);
        Assert.Equal(["zlib1.dll"], parts[1].Files);
        Assert.Null(parts[1].DownloadUrl);

        var problem = new MissingPartsException("Transball GL", parts);
        Assert.Equal("Transball GL can't start: it needs Microsoft's Visual C++ 2013 runtime (64-bit), which isn't on this PC, "
            + "and zlib1.dll (a file that should have come with the game).", problem.Message);
        Assert.Same(parts[0], problem.Fixable);

        Assert.Equal("https://aka.ms/vs/17/release/vc_redist.x86.exe", ProgramNeeds.Explain(["VCRUNTIME140.dll"], is64: false)[0].DownloadUrl);
        Assert.Contains("DirectX", ProgramNeeds.Explain(["d3dx9_43.dll", "XINPUT1_3.dll"], true).Single().Name);

        // With everything in place nothing is missing.
        tmp.Write(@"game\MSVCR120.dll", Program(true));
        tmp.Write(@"game\MSVCP120.dll", Program(true));
        tmp.Write(@"game\zlib1.dll", Program(true));
        Assert.Empty(ProgramNeeds.MissingFiles(exe, [windows]));
    }
}

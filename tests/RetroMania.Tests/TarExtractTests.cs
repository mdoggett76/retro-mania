using System.IO.Compression;
using RetroMania.Core.Emulators;

namespace RetroMania.Tests;

public class TarExtractTests
{
    [Fact]
    public void Tar_unpacks_into_the_folder_dropping_one_wrapping_folder_and_keeping_other_files()
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "tar.exe")))
            return;
        var root = Path.Combine(Path.GetTempPath(), "rm-tar-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var archive = Path.Combine(root, "emu.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                Write(zip, "Emu-Win64/emu.exe", "new");
                Write(zip, "Emu-Win64/assets/a.png", "picture");
            }
            var target = Path.Combine(root, "Emu");
            Directory.CreateDirectory(Path.Combine(target, "assets"));
            File.WriteAllText(Path.Combine(target, "emu.exe"), "old");
            File.WriteAllText(Path.Combine(target, "assets", "mine.cfg"), "kept");

            Assert.True(EmulatorInstaller.ExtractWithTar(archive, target));

            Assert.Equal("new", File.ReadAllText(Path.Combine(target, "emu.exe")));
            Assert.Equal("picture", File.ReadAllText(Path.Combine(target, "assets", "a.png")));
            Assert.Equal("kept", File.ReadAllText(Path.Combine(target, "assets", "mine.cfg")));
            Assert.False(Directory.Exists(target + ".unpacking"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Tar_reports_failure_on_a_file_that_is_not_an_archive()
    {
        var root = Path.Combine(Path.GetTempPath(), "rm-tar-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var archive = Path.Combine(root, "bad.7z");
            File.WriteAllText(archive, "not an archive");
            var target = Path.Combine(root, "Emu");

            Assert.False(EmulatorInstaller.ExtractWithTar(archive, target));
            Assert.False(Directory.Exists(target + ".unpacking"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write(text);
    }
}

using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class UninstallKeepTests
{
    private static string NewInstall(out string parent)
    {
        parent = Path.Combine(Path.GetTempPath(), "rm-keep-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "Retro Mania");
        Directory.CreateDirectory(Path.Combine(root, "current"));
        Directory.CreateDirectory(Path.Combine(root, "packages"));
        File.WriteAllText(Path.Combine(root, "Update.exe"), "");
        File.WriteAllText(Path.Combine(root, "Retro Mania.exe"), "");
        Directory.CreateDirectory(Path.Combine(root, "Retro Mania Library"));
        File.WriteAllText(Path.Combine(root, "Retro Mania Library", "library.db"), "db");
        Directory.CreateDirectory(Path.Combine(root, "Local Media", "Arcade"));
        File.WriteAllText(Path.Combine(root, "Local Media", "Arcade", "a.png"), "pic");
        return root;
    }

    [Fact]
    public void Folders_that_are_not_the_program_are_moved_beside_the_install_folder()
    {
        var root = NewInstall(out var parent);
        try
        {
            var result = AppPaths.KeepUserFilesOnUninstall(root, TimeSpan.Zero);

            var kept = Path.Combine(parent, "Retro Mania kept files");
            Assert.True(result.Ok);
            Assert.Equal(kept, result.KeptIn);
            Assert.Equal("db", File.ReadAllText(Path.Combine(kept, "Retro Mania Library", "library.db")));
            Assert.Equal("pic", File.ReadAllText(Path.Combine(kept, "Local Media", "Arcade", "a.png")));
            Assert.Equal(["current", "packages"], Directory.GetDirectories(root).Select(Path.GetFileName).Order());
            Assert.True(File.Exists(Path.Combine(root, "Update.exe")));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void A_folder_in_use_puts_everything_back_and_names_the_folder()
    {
        var root = NewInstall(out var parent);
        try
        {
            KeepResultHolder holder;
            using (File.Open(Path.Combine(root, "Retro Mania Library", "library.db"), FileMode.Open, FileAccess.Read, FileShare.None))
                holder = new(AppPaths.KeepUserFilesOnUninstall(root, TimeSpan.Zero));

            Assert.False(holder.Result.Ok);
            Assert.Equal("Retro Mania Library", holder.Result.Blocked);
            Assert.True(File.Exists(Path.Combine(root, "Local Media", "Arcade", "a.png")));
            Assert.True(File.Exists(Path.Combine(root, "Retro Mania Library", "library.db")));
            Assert.False(Directory.Exists(Path.Combine(parent, "Retro Mania kept files")));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void An_install_with_nothing_of_the_users_makes_no_folder()
    {
        var root = NewInstall(out var parent);
        try
        {
            Directory.Delete(Path.Combine(root, "Retro Mania Library"), recursive: true);
            Directory.Delete(Path.Combine(root, "Local Media"), recursive: true);

            Assert.True(AppPaths.KeepUserFilesOnUninstall(root, TimeSpan.Zero).Ok);
            Assert.False(Directory.Exists(Path.Combine(parent, "Retro Mania kept files")));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    private sealed record KeepResultHolder(AppPaths.KeepResult Result);
}

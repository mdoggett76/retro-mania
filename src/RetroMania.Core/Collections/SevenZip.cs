using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RetroMania.Core.Collections;

/// <summary>Unpacks .7z archives with 7-Zip's command-line program, reporting progress as it goes.</summary>
public static partial class SevenZip
{
    /// <summary>7-Zip's program: the copy Retro Mania keeps, else an installed 7-Zip. Null when there is neither.</summary>
    public static string? Find(string? ownFolder)
    {
        var candidates = new List<string>();
        if (ownFolder is not null)
            candidates.AddRange([Path.Combine(ownFolder, "7z.exe"), Path.Combine(ownFolder, "7za.exe"), Path.Combine(ownFolder, "7zr.exe")]);
        foreach (var pf in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            candidates.Add(Path.Combine(Environment.GetFolderPath(pf), "7-Zip", "7z.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Extracts the named paths (folders end in "\*") from an archive into a folder, keeping their structure.
    /// Reports 0 to 1. Throws <see cref="IOException"/> when 7-Zip reports an error.
    /// </summary>
    public static async Task ExtractAsync(string sevenZip, string archive, string destination, IReadOnlyList<string> include,
        IReadOnlyList<string> exclude, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destination);
        var start = new ProcessStartInfo(sevenZip)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "x", "-y", "-bsp1", "-bso0", "-sccUTF-8", "-o" + destination, archive })
            start.ArgumentList.Add(a);
        foreach (var i in include)
            start.ArgumentList.Add(i);
        foreach (var x in exclude)
            start.ArgumentList.Add("-x!" + x);

        using var process = Process.Start(start) ?? throw new IOException("7-Zip did not start.");
        using var cancel = ct.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        });
        var errors = process.StandardError.ReadToEndAsync(ct);
        var buffer = new char[4096];
        var text = new StringBuilder();
        int read;
        while ((read = await process.StandardOutput.ReadAsync(buffer, ct)) > 0)
        {
            text.Append(buffer, 0, read);
            var matches = Percent().Matches(text.ToString());
            if (matches.Count > 0)
            {
                progress?.Report(int.Parse(matches[^1].Groups[1].Value, CultureInfo.InvariantCulture) / 100.0);
                text.Clear();
            }
            else if (text.Length > 8192)
            {
                text.Clear();
            }
        }
        await process.WaitForExitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (process.ExitCode > 1)
        {
            var message = (await errors).Trim();
            throw new IOException($"7-Zip could not unpack {Path.GetFileName(archive)}: {(message.Length > 0 ? message : $"error {process.ExitCode}")}");
        }
        progress?.Report(1);
    }

    [GeneratedRegex(@"(\d{1,3})%")]
    private static partial Regex Percent();
}

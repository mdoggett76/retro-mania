using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace RetroMania.App.Services;

/// <summary>
/// Checks GitHub Releases for a newer Retro Mania build, downloads and applies it. The splash screen
/// does this at start-up.
/// </summary>
public sealed class UpdateService
{
    public const string RepositoryUrl = "https://github.com/mdoggett76/retro-mania";

    private readonly UpdateManager _manager;
    private UpdateInfo? _pending;

    public UpdateService(string? accessToken = null, bool includePrereleases = false)
    {
        // The repository is public, so no token is needed; one can still be supplied for testing forks.
        accessToken ??= Environment.GetEnvironmentVariable("RETROMANIA_GITHUB_TOKEN");
        _manager = new UpdateManager(new GithubSource(RepositoryUrl, accessToken, includePrereleases));
    }

    /// <summary>False when running from Visual Studio or a plain build rather than an installed copy.</summary>
    public bool IsInstalled => _manager.IsInstalled;

    public string? CurrentVersion => _manager.CurrentVersion?.ToString();

    /// <summary>Returns the newer version on GitHub, or null when this one is the latest.</summary>
    public async Task<string?> CheckAsync()
    {
        if (!_manager.IsInstalled)
            return null;
        _pending = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
        return _pending?.TargetFullRelease.Version.ToString();
    }

    /// <summary>Downloads the update found by <see cref="CheckAsync"/>, reporting 0-100.</summary>
    public Task DownloadAsync(Action<int>? progress = null) =>
        _pending is null ? Task.CompletedTask : _manager.DownloadUpdatesAsync(_pending, progress);

    public void ApplyAndRestart()
    {
        if (_pending is not null)
            _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
    }
}

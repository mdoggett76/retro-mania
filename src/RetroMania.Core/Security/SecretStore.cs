using Mania.Common.Ai;

namespace RetroMania.Core.Security;

/// <summary>
/// Encrypts passwords and API secrets with Windows DPAPI for the current user, so the copies kept in
/// library.db can't be read on another account or another PC.
/// </summary>
public static class SecretStore
{
    private static readonly Secrets Library = new("RetroMania secrets v1");

    public static string? Protect(string? plain) => Library.Protect(plain);

    public static string? Unprotect(string? stored) => Library.Unprotect(stored);
}

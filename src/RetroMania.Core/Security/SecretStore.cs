using System.Security.Cryptography;
using System.Text;

namespace RetroMania.Core.Security;

/// <summary>
/// Encrypts passwords and API secrets with Windows DPAPI for the current user, so the copies kept in
/// library.db can't be read on another account or another PC.
/// </summary>
public static class SecretStore
{
    private const string Prefix = "dpapi:";
    private static readonly byte[] Entropy = "RetroMania secrets v1"u8.ToArray();

    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain))
            return null;
        if (!OperatingSystem.IsWindows())
            return plain;
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(data);
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
            return null;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal) || !OperatingSystem.IsWindows())
            return stored;
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(stored[Prefix.Length..]), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null; // made on another account or PC: the user enters it again
        }
    }
}

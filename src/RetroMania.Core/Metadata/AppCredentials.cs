using System.Text;

namespace RetroMania.Core.Metadata;

/// <summary>
/// The app's own API credentials, the same for every install: the IGDB (Twitch) client ID and secret
/// and the ScreenScraper developer ID and password. They are compiled in by the release build from
/// GitHub Actions secrets (see build/AppCredentials.targets) and are empty in builds made without them.
/// </summary>
internal static partial class AppCredentials
{
    private static readonly byte[] Key = "RetroMania/Neon-Arcade"u8.ToArray();

    public static string? IgdbClientId => Unscramble(IgdbClientIdData);
    public static string? IgdbClientSecret => Unscramble(IgdbClientSecretData);
    public static string? ScreenScraperDevId => Unscramble(ScreenScraperDevIdData);
    public static string? ScreenScraperDevPassword => Unscramble(ScreenScraperDevPasswordData);

    private static string? Unscramble(string data)
    {
        if (data.Length == 0)
            return null;
        var bytes = Convert.FromBase64String(data);
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] ^= Key[i % Key.Length];
        var value = Encoding.UTF8.GetString(bytes).Trim();
        // Placeholders such as "TBD" stand in for values that haven't arrived yet.
        return value.Length < 4 || value.Equals("TBD", StringComparison.OrdinalIgnoreCase) ? null : value;
    }
}

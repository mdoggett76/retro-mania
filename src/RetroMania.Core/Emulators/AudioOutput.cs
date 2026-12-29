using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace RetroMania.Core.Emulators;

/// <summary>What Windows says about the sound device games play through.</summary>
public static class AudioOutput
{
    /// <summary>
    /// How many channels the default sound device mixes: 2 for ordinary stereo, 6 or 8 for surround, which
    /// virtual-surround headset software often sets. Null when it can't be read.
    /// </summary>
    public static int? DefaultChannels()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            using var client = device.CreateAudioClient();
            return client.MixFormat.Channels;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}

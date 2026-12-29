using System.Runtime.InteropServices;
using RetroMania.Core.Emulators;

namespace RetroMania.Core.Doctor;

/// <summary>Reads the few facts about the PC that explain a game's speed and sound.</summary>
public static class PcInfo
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int IcmMethod;
        public int IcmIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? device, int mode, ref DevMode devMode);

    private const int CurrentSettings = -1;

    /// <summary>The main screen's refresh rate in Hz, or null when Windows won't say.</summary>
    public static int? ScreenHz()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            return EnumDisplaySettings(null, CurrentSettings, ref mode) && mode.DisplayFrequency > 1 ? mode.DisplayFrequency : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
    }

    public static PcFacts Now() => new(ScreenHz(), AudioOutput.DefaultChannels());
}

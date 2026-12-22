using System.Runtime.InteropServices;
using avgstef.Core.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Gaming;

/// <summary>
/// Connected displays with their resolution, refresh rates and HDR state, read through Windows' display
/// configuration API. Refresh rate changes are tested with Windows first (CDS_TEST) and only then applied.
/// </summary>
public sealed class WindowsDisplayService : IDisplayService
{
    private const uint OnlyActivePaths = 2;
    private const int ErrorInsufficientBuffer = 122;
    private const int GetSourceName = 1;
    private const int GetTargetName = 2;
    private const int GetAdvancedColorInfo = 9;
    private const int EnumCurrentSettings = -1;
    private const uint DisplayFrequencyField = 0x400000;
    private const uint ChangeTest = 0x2;
    private const uint ChangeUpdateRegistry = 0x1;

    private readonly ILogger<WindowsDisplayService> _logger;

    public WindowsDisplayService(ILogger<WindowsDisplayService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<DisplayInfo> List()
    {
        var displays = new List<DisplayInfo>();
        try
        {
            foreach (var path in ActivePaths())
            {
                var source = new SourceDeviceName { Header = Header(GetSourceName, Marshal.SizeOf<SourceDeviceName>(), path.SourceInfo.AdapterId, path.SourceInfo.Id) };
                if (DisplayConfigGetDeviceInfo(ref source) != 0 || string.IsNullOrEmpty(source.ViewGdiDeviceName))
                {
                    continue;
                }

                var target = new TargetDeviceName { Header = Header(GetTargetName, Marshal.SizeOf<TargetDeviceName>(), path.TargetInfo.AdapterId, path.TargetInfo.Id) };
                var friendly = DisplayConfigGetDeviceInfo(ref target) == 0 && !string.IsNullOrWhiteSpace(target.MonitorFriendlyDeviceName)
                    ? target.MonitorFriendlyDeviceName
                    : (path.TargetInfo.OutputTechnology == int.MinValue ? "Built-in display" : "Display");

                bool? hdrSupported = null, hdrEnabled = null;
                int? bits = null;
                var color = new AdvancedColorInfo { Header = Header(GetAdvancedColorInfo, Marshal.SizeOf<AdvancedColorInfo>(), path.TargetInfo.AdapterId, path.TargetInfo.Id) };
                if (DisplayConfigGetDeviceInfo(ref color) == 0)
                {
                    hdrSupported = (color.Value & 0x1) != 0;
                    hdrEnabled = (color.Value & 0x2) != 0;
                    bits = color.BitsPerColorChannel is > 0 and <= 16 ? (int)color.BitsPerColorChannel : null;
                }

                if (Describe(source.ViewGdiDeviceName, friendly, hdrSupported, hdrEnabled, bits) is { } display)
                {
                    displays.Add(display);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            _logger.LogWarning(ex, "The display configuration API is not available");
        }

        return displays
            .GroupBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(d => d.IsPrimary)
            .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public GameSettingsResult SetRefreshRate(string deviceName, int refreshRate) => Change(deviceName, refreshRate, ChangeUpdateRegistry);

    public GameSettingsResult SetTemporaryRefreshRate(string deviceName, int refreshRate) => Change(deviceName, refreshRate, 0);

    private GameSettingsResult Change(string deviceName, int refreshRate, uint flags)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);
        if (refreshRate is < 24 or > 1000)
        {
            return new GameSettingsResult(false, "That refresh rate is outside what avgstef will set.");
        }

        var mode = NewDevMode();
        if (!EnumDisplaySettings(deviceName, EnumCurrentSettings, ref mode))
        {
            return new GameSettingsResult(false, "Windows did not report this display's current mode.");
        }

        if (mode.DisplayFrequency == refreshRate)
        {
            return new GameSettingsResult(true, $"The display already runs at {refreshRate} Hz.");
        }

        if (!AvailableRates(deviceName, mode).Contains(refreshRate))
        {
            return new GameSettingsResult(false, $"{refreshRate} Hz is not offered at {mode.PelsWidth} × {mode.PelsHeight}.");
        }

        mode.DisplayFrequency = (uint)refreshRate;
        mode.Fields = DisplayFrequencyField;
        var test = ChangeDisplaySettingsEx(deviceName, ref mode, IntPtr.Zero, ChangeTest, IntPtr.Zero);
        if (test != 0)
        {
            return new GameSettingsResult(false, $"Windows rejected {refreshRate} Hz for this display (code {test}). Check the cable: HDMI 1.4 and some DisplayPort cables limit the refresh rate.");
        }

        var applied = ChangeDisplaySettingsEx(deviceName, ref mode, IntPtr.Zero, flags, IntPtr.Zero);
        _logger.LogInformation("Refresh rate of {Device} set to {Rate} Hz (result {Result})", deviceName, refreshRate, applied);
        return applied switch
        {
            0 => new GameSettingsResult(true, $"Now running at {refreshRate} Hz."),
            1 => new GameSettingsResult(true, $"{refreshRate} Hz is saved and takes effect after a restart (avgstef never restarts for you)."),
            _ => new GameSettingsResult(false, $"Windows could not change the refresh rate (code {applied})."),
        };
    }

    private DisplayInfo? Describe(string deviceName, string friendly, bool? hdrSupported, bool? hdrEnabled, int? bits)
    {
        var current = NewDevMode();
        if (!EnumDisplaySettings(deviceName, EnumCurrentSettings, ref current) || current.PelsWidth == 0)
        {
            return null;
        }

        var rates = AvailableRates(deviceName, current);
        return new DisplayInfo(
            deviceName,
            friendly,
            current.PositionX == 0 && current.PositionY == 0,
            (int)current.PelsWidth,
            (int)current.PelsHeight,
            (int)current.DisplayFrequency,
            rates,
            hdrSupported,
            hdrEnabled,
            bits);
    }

    /// <summary>Refresh rates Windows offers at the current resolution and colour depth.</summary>
    private static IReadOnlyList<int> AvailableRates(string deviceName, DevMode current)
    {
        var rates = new SortedSet<int>();
        var mode = NewDevMode();
        for (var i = 0; i < 4000 && EnumDisplaySettings(deviceName, i, ref mode); i++)
        {
            if (mode.PelsWidth == current.PelsWidth && mode.PelsHeight == current.PelsHeight && mode.DisplayFrequency > 1
                && (mode.BitsPerPel == current.BitsPerPel || current.BitsPerPel == 0))
            {
                rates.Add((int)mode.DisplayFrequency);
            }

            mode = NewDevMode();
        }

        return rates.ToList();
    }

    private static PathInfo[] ActivePaths()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0)
            {
                return [];
            }

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            var result = QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (result == 0)
            {
                return paths.Take((int)pathCount).ToArray();
            }

            if (result != ErrorInsufficientBuffer)
            {
                return [];
            }
        }

        return [];
    }

    private static DevMode NewDevMode() => new() { Size = (ushort)Marshal.SizeOf<DevMode>(), DeviceName = string.Empty, FormName = string.Empty };

    private static DeviceInfoHeader Header(int type, int size, Luid adapter, uint id)
        => new() { Type = type, Size = (uint)size, AdapterId = adapter, Id = id };

    // ------------------------------------------------------------------ Native definitions (wingdi.h)

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public int OutputTechnology;
        public int Rotation;
        public int Scaling;
        public Rational RefreshRate;
        public int ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public PathSourceInfo SourceInfo;
        public PathTargetInfo TargetInfo;
        public uint Flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO is 64 bytes; avgstef only needs it as a buffer.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        public int InfoType;
        public uint Id;
        public Luid AdapterId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public int OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string MonitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo
    {
        public DeviceInfoHeader Header;
        public uint Value;
        public int ColorEncoding;
        public uint BitsPerColorChannel;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo request);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsEx(string deviceName, ref DevMode mode, IntPtr window, uint flags, IntPtr parameter);
}

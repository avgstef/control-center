using System.Runtime.InteropServices;

namespace avgstef.WindowsIntegration.Sound;

/// <summary>The microphone Windows uses for calls.</summary>
public interface IMicrophone
{
    /// <summary>Null when there is none or Windows does not answer.</summary>
    bool? IsMuted();

    bool Unmute();
}

public sealed class Microphone : IMicrophone
{
    private const int Capture = 1;
    private const int Communications = 2;
    private const uint AllContexts = 0x17;

    public bool? IsMuted()
    {
        try
        {
            using var volume = Open();
            return volume?.Value.GetMute(out var muted) == 0 ? muted : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    public bool Unmute()
    {
        try
        {
            using var volume = Open();
            return volume?.Value.SetMute(false, Guid.Empty) >= 0 && IsMuted() == false;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static Opened? Open()
    {
        var enumerator = (IDeviceEnumerator)new DeviceEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(Capture, Communications, out var device) != 0 || device is null)
            {
                return null;
            }

            var id = typeof(IEndpointVolume).GUID;
            var result = device.Activate(ref id, AllContexts, IntPtr.Zero, out var volume);
            Marshal.ReleaseComObject(device);
            return result == 0 && volume is IEndpointVolume endpoint ? new Opened(endpoint) : null;
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private sealed class Opened(IEndpointVolume value) : IDisposable
    {
        public IEndpointVolume Value { get; } = value;

        public void Dispose() => Marshal.ReleaseComObject(Value);
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class DeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int flow, int states, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int flow, int role, out IDevice? device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig]
        int Activate(ref Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? result);
    }

    /// <summary>The order of the methods is that of Windows; only the last two are used.</summary>
    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IntPtr client);

        [PreserveSig]
        int UnregisterControlChangeNotify(IntPtr client);

        [PreserveSig]
        int GetChannelCount(out uint count);

        [PreserveSig]
        int SetMasterVolumeLevel(float level, in Guid context);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float level, in Guid context);

        [PreserveSig]
        int GetMasterVolumeLevel(out float level);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float level);

        [PreserveSig]
        int SetChannelVolumeLevel(uint channel, float level, in Guid context);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint channel, float level, in Guid context);

        [PreserveSig]
        int GetChannelVolumeLevel(uint channel, out float level);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint channel, out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid context);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}

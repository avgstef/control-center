using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Performance;

/// <summary>
/// NVIDIA's management library, installed with the graphics driver (nvidia-smi uses it). Every function is looked up by
/// name, because older drivers do not have all of them. Used from one thread at a time.
/// </summary>
internal sealed class Nvml : IDisposable
{
    public const int Success = 0;
    public const int NoPermission = 4;
    private const int FunctionMissing = 13;

    private readonly Dictionary<string, Delegate?> _functions = new(StringComparer.Ordinal);
    private readonly IntPtr _library;

    private Nvml(IntPtr library, IntPtr device)
    {
        _library = library;
        Device = device;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Plain();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ByIndex(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Text(IntPtr device, byte[] text, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetOne(IntPtr device, out uint value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetLong(IntPtr device, out ulong value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTwo(IntPtr device, out uint first, out uint second);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetThree(IntPtr device, out ulong first, out ulong second, out ulong third);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetKind(IntPtr device, uint kind, out uint value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetOne(IntPtr device, uint value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetTwo(IntPtr device, uint first, uint second);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetSigned(IntPtr device, int value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetSigned(IntPtr device, out int value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetSignedRange(IntPtr device, out int lowest, out int highest);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Memory(IntPtr device, out MemoryInfo memory);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Offset(IntPtr device, ref ClockOffset offset);

    public IntPtr Device { get; }

    public static Nvml? Open(ILogger logger)
    {
        string[] places =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
        ];
        foreach (var path in places)
        {
            if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out var library))
            {
                continue;
            }

            var probe = new Nvml(library, IntPtr.Zero);
            if (probe.Function<Plain>("nvmlInit_v2") is { } init && init() == Success)
            {
                if (probe.Function<ByIndex>("nvmlDeviceGetHandleByIndex_v2") is { } find && find(0, out var device) == Success)
                {
                    return new Nvml(library, device);
                }

                probe.Function<Plain>("nvmlShutdown")?.Invoke();
            }

            logger.LogInformation("The NVIDIA management library found no graphics card");
        }

        return null;
    }

    public string Name
    {
        get
        {
            var text = new byte[96];
            return Function<Text>("nvmlDeviceGetName")?.Invoke(Device, text, (uint)text.Length) == Success
                ? Encoding.ASCII.GetString(text, 0, Math.Max(0, Array.IndexOf(text, (byte)0)))
                : "NVIDIA graphics card";
        }
    }

    public uint? Get(string name) => Function<GetOne>(name) is { } get && get(Device, out var value) == Success ? value : null;

    public ulong? GetFlags(string name) => Function<GetLong>(name) is { } get && get(Device, out var value) == Success ? value : null;

    public uint? Get(string name, uint kind) => Function<GetKind>(name) is { } get && get(Device, kind, out var value) == Success ? value : null;

    public (uint First, uint Second)? GetPair(string name) => Function<GetTwo>(name) is { } get && get(Device, out var a, out var b) == Success ? (a, b) : null;

    public (int Lowest, int Highest)? GetRange(string name) => Function<GetSignedRange>(name) is { } get && get(Device, out var a, out var b) == Success ? (a, b) : null;

    public int? GetSignedValue(string name) => Function<GetSigned>(name) is { } get && get(Device, out var value) == Success ? value : null;

    /// <summary>The part of the card's memory the processor reaches at once. The structure has the same three numbers.</summary>
    public ulong? ReadWindow() => Function<Memory>("nvmlDeviceGetBAR1MemoryInfo") is { } get && get(Device, out var window) == Success ? window.Total : null;

    public MemoryInfo? ReadMemory() => Function<Memory>("nvmlDeviceGetMemoryInfo") is { } get && get(Device, out var memory) == Success ? memory : null;

    public bool Has(string name) => NativeLibrary.TryGetExport(_library, name, out _);

    public int Set(string name, uint value) => Function<SetOne>(name)?.Invoke(Device, value) ?? FunctionMissing;

    public int Set(string name, uint first, uint second) => Function<SetTwo>(name)?.Invoke(Device, first, second) ?? FunctionMissing;

    public int SetSignedValue(string name, int value) => Function<SetSigned>(name)?.Invoke(Device, value) ?? FunctionMissing;

    /// <summary>The newer way to move a clock, for drivers without the older one. Kind 0 = core, 2 = memory.</summary>
    public int SetOffset(uint kind, int megahertz)
    {
        var offset = new ClockOffset { Version = (uint)Marshal.SizeOf<ClockOffset>() | (1u << 24), Type = kind, PowerState = 0, Offset = megahertz };
        return Function<Offset>("nvmlDeviceSetClockOffsets")?.Invoke(Device, ref offset) ?? FunctionMissing;
    }

    public (int Offset, int Lowest, int Highest)? GetOffset(uint kind)
    {
        var offset = new ClockOffset { Version = (uint)Marshal.SizeOf<ClockOffset>() | (1u << 24), Type = kind, PowerState = 0 };
        return Function<Offset>("nvmlDeviceGetClockOffsets") is { } get && get(Device, ref offset) == Success ? (offset.Offset, offset.Lowest, offset.Highest) : null;
    }

    public static string Explain(int code) => code switch
    {
        NoPermission => "This needs administrator rights.",
        3 => "This graphics card does not allow that.",
        2 => "The driver did not accept this value.",
        FunctionMissing => "This NVIDIA driver is too old for that.",
        15 => "The graphics card does not answer.",
        _ => $"The NVIDIA driver refused it (code {code}).",
    };

    public void Dispose() => Function<Plain>("nvmlShutdown")?.Invoke();

    private T? Function<T>(string name)
        where T : Delegate
    {
        if (!_functions.TryGetValue(name, out var known))
        {
            known = NativeLibrary.TryGetExport(_library, name, out var address) ? Marshal.GetDelegateForFunctionPointer<T>(address) : null;
            _functions[name] = known;
        }

        return known as T;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryInfo
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClockOffset
    {
        public uint Version;
        public uint Type;
        public uint PowerState;
        public int Offset;
        public int Lowest;
        public int Highest;
    }
}

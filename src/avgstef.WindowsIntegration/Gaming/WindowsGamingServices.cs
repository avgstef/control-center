using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using avgstef.Core.Gaming;
using avgstef.Core.Software;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Gaming;

/// <summary>Running processes with their full paths, read with the least access Windows offers (query-limited).</summary>
public sealed class WindowsRunningProcesses : IRunningProcesses
{
    private const uint QueryLimitedInformation = 0x1000;

    private readonly ILogger<WindowsRunningProcesses> _logger;
    private readonly Dictionary<int, (DateTime Seen, string? Path, string Name)> _cache = new();
    private readonly object _gate = new();

    public WindowsRunningProcesses(ILogger<WindowsRunningProcesses> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<RunningProcess> Snapshot()
    {
        var processes = Process.GetProcesses();
        var result = new List<RunningProcess>(processes.Length);
        lock (_gate)
        {
            var alive = new HashSet<int>();
            foreach (var process in processes)
            {
                using (process)
                {
                    int id;
                    string name;
                    try
                    {
                        id = process.Id;
                        name = process.ProcessName;
                    }
                    catch (InvalidOperationException)
                    {
                        continue; // exited meanwhile
                    }

                    alive.Add(id);
                    if (!_cache.TryGetValue(id, out var cached) || !string.Equals(cached.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        cached = (DateTime.UtcNow, id <= 4 ? null : QueryPath(id), name);
                        _cache[id] = cached;
                    }

                    result.Add(new RunningProcess(id, name, cached.Path));
                }
            }

            foreach (var gone in _cache.Keys.Where(k => !alive.Contains(k)).ToList())
            {
                _cache.Remove(gone);
            }
        }

        return result;
    }

    public int RequestClose(string processName)
    {
        var name = GamingRules.CleanProcessName(processName);
        if (name is null || GamingRules.IsProtectedProcess(name))
        {
            return 0;
        }

        var asked = 0;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    // Like clicking the window's X: the app can save its work or ask. Nothing is force-killed.
                    if (process.MainWindowHandle != IntPtr.Zero && process.CloseMainWindow())
                    {
                        asked++;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    _logger.LogDebug(ex, "Could not ask {Process} to close", name);
                }
            }
        }

        return asked;
    }

    private static string? QueryPath(int id)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, id);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>Switches power plans with powercfg from System32.</summary>
public sealed class WindowsPowerPlans : IPowerPlanSwitcher
{
    private static readonly Regex GuidPattern = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IProcessRunner _runner;

    public WindowsPowerPlans(IProcessRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public async Task<Guid?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await RunAsync(["/getactivescheme"], cancellationToken).ConfigureAwait(false);
            var match = GuidPattern.Match(result.Output);
            return result.ExitCode == 0 && match.Success && Guid.TryParse(match.Value, out var id) ? id : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    public async Task<string?> ActivateAsync(BoostPowerPlan plan, CancellationToken cancellationToken = default)
    {
        switch (plan)
        {
            case BoostPowerPlan.KeepCurrent:
                return null;
            case BoostPowerPlan.HighPerformance:
            {
                var error = await ActivateAsync(Guid.Parse(PowerPlanIds.HighPerformance), cancellationToken).ConfigureAwait(false);
                return error is null ? null : "This PC has no High performance plan (common on laptops with Modern Standby). Choose Ultimate Performance or keep the current plan.";
            }

            default:
                try
                {
                    var list = await RunAsync(["/list"], cancellationToken).ConfigureAwait(false);
                    if (!list.Output.Contains(PowerPlanIds.UltimateCopy, StringComparison.OrdinalIgnoreCase))
                    {
                        var copy = await RunAsync(["/duplicatescheme", PowerPlanIds.UltimateTemplate, PowerPlanIds.UltimateCopy], cancellationToken).ConfigureAwait(false);
                        if (copy.ExitCode != 0)
                        {
                            return "Windows could not create the Ultimate Performance plan on this PC.";
                        }
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
                {
                    return ex.Message;
                }

                return await ActivateAsync(Guid.Parse(PowerPlanIds.UltimateCopy), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<string?> ActivateAsync(Guid plan, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await RunAsync(["/setactive", plan.ToString("D")], cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? null : $"powercfg exit code {result.ExitCode}";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return ex.Message;
        }
    }

    private Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => _runner.RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "powercfg.exe"), arguments, null, cancellationToken);
}

/// <summary>
/// NVIDIA graphics card temperature through NVML, the library the NVIDIA driver installs (nvidia-smi uses it).
/// Returns null on PCs without it; avgstef never estimates temperatures.
/// </summary>
public sealed class NvmlGpuTemperature : IGpuTemperatureSource, IDisposable
{
    private const int Success = 0;

    private readonly ILogger<NvmlGpuTemperature> _logger;
    private readonly object _gate = new();
    private bool _initialised;
    private bool _unavailable;
    private IntPtr _library;
    private IntPtr _device;
    private GetTemperature? _getTemperature;
    private Shutdown? _shutdown;

    public NvmlGpuTemperature(ILogger<NvmlGpuTemperature> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Init();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetHandle(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTemperature(IntPtr device, int sensor, out uint celsius);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Shutdown();

    public double? Sample()
    {
        lock (_gate)
        {
            if (!EnsureInitialised() || _getTemperature is null)
            {
                return null;
            }

            try
            {
                return _getTemperature(_device, 0, out var celsius) == Success && celsius is > 0 and < 130 ? celsius : null;
            }
            catch (Exception ex) when (ex is SEHException or AccessViolationException or EntryPointNotFoundException)
            {
                _logger.LogDebug(ex, "NVML temperature read failed");
                _unavailable = true;
                return null;
            }
        }
    }

    private bool EnsureInitialised()
    {
        if (_initialised || _unavailable)
        {
            return _initialised && !_unavailable;
        }

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
        ];
        foreach (var path in candidates)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out _library))
            {
                break;
            }
        }

        if (_library == IntPtr.Zero
            || !NativeLibrary.TryGetExport(_library, "nvmlInit_v2", out var init)
            || !NativeLibrary.TryGetExport(_library, "nvmlDeviceGetHandleByIndex_v2", out var handle)
            || !NativeLibrary.TryGetExport(_library, "nvmlDeviceGetTemperature", out var temperature)
            || !NativeLibrary.TryGetExport(_library, "nvmlShutdown", out var shutdown))
        {
            _unavailable = true;
            return false;
        }

        try
        {
            if (Marshal.GetDelegateForFunctionPointer<Init>(init)() != Success
                || Marshal.GetDelegateForFunctionPointer<GetHandle>(handle)(0, out _device) != Success)
            {
                _unavailable = true;
                return false;
            }

            _getTemperature = Marshal.GetDelegateForFunctionPointer<GetTemperature>(temperature);
            _shutdown = Marshal.GetDelegateForFunctionPointer<Shutdown>(shutdown);
            _initialised = true;
            _logger.LogInformation("NVIDIA temperature readings available through NVML");
            return true;
        }
        catch (Exception ex) when (ex is SEHException or AccessViolationException or MarshalDirectiveException)
        {
            _logger.LogDebug(ex, "NVML could not be initialised");
            _unavailable = true;
            return false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_initialised && _shutdown is not null)
            {
                try
                {
                    _shutdown();
                }
                catch (SEHException)
                {
                    // Ignore: the process is ending anyway.
                }
            }

            _initialised = false;
            _unavailable = true;
        }
    }
}

/// <summary>Xbox-compatible controllers through XInput (built into Windows).</summary>
public sealed class XInputGamepadReader : IGamepadReader
{
    private const uint Success = 0;
    private bool _unavailable;

    public GamepadState? Read(int index)
    {
        if (_unavailable || index is < 0 or > 3)
        {
            return null;
        }

        try
        {
            if (XInputGetState((uint)index, out var state) != Success)
            {
                return null;
            }

            var pad = state.Gamepad;
            return new GamepadState(index, pad.Buttons,
                Stick(pad.ThumbLX), Stick(pad.ThumbLY), Stick(pad.ThumbRX), Stick(pad.ThumbRY),
                pad.LeftTrigger / 255.0, pad.RightTrigger / 255.0, state.PacketNumber);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
            return null;
        }
    }

    public bool Vibrate(int index, double left, double right)
    {
        if (_unavailable || index is < 0 or > 3)
        {
            return false;
        }

        try
        {
            var vibration = new XInputVibration
            {
                LeftMotor = (ushort)(Math.Clamp(left, 0, 1) * ushort.MaxValue),
                RightMotor = (ushort)(Math.Clamp(right, 0, 1) * ushort.MaxValue),
            };
            return XInputSetState((uint)index, ref vibration) == Success;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
            return false;
        }
    }

    private static double Stick(short value) => Math.Clamp(value / 32767.0, -1, 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration
    {
        public ushort LeftMotor;
        public ushort RightMotor;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
    private static extern uint XInputSetState(uint userIndex, ref XInputVibration vibration);
}

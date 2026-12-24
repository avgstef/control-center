using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using avgstef.Core.Performance;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.Performance;

/// <summary>
/// Motherboard fans and the processor's temperature through LibreHardwareMonitor. Reading them needs PawnIO, a signed
/// driver that is installed only when the user asks for it.
/// </summary>
public sealed class MotherboardFans : IMotherboardFans, IDisposable
{
    private const string InstallerHash = "A3A46226C5E2824F4CDD42BE0EECBABFC672C86F7889710F5AB1E6AD385B47A0";

    private readonly ILogger<MotherboardFans> _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, (IHardware Hardware, ISensor Sensor)> _controls = new(StringComparer.OrdinalIgnoreCase);
    private Computer? _computer;
    private string? _problem;

    public MotherboardFans(ILogger<MotherboardFans> logger) => _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public bool IsDriverInstalled
    {
        get
        {
            using var machine = RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return key is not null;
        }
    }

    public double? ProcessorTemperature { get; private set; }

    public string? Open()
    {
        lock (_gate)
        {
            if (_computer is not null)
            {
                return _problem;
            }

            if (!IsDriverInstalled)
            {
                return "The driver is not installed.";
            }

            if (!Environment.IsPrivilegedProcess)
            {
                return "This needs administrator rights.";
            }

            try
            {
                _computer = new Computer { IsMotherboardEnabled = true, IsCpuEnabled = true, IsControllerEnabled = true };
                _computer.Open();
                foreach (var hardware in All(_computer))
                {
                    hardware.Update();
                    foreach (var sensor in hardware.Sensors.Where(s => s.Control is not null))
                    {
                        _controls[sensor.Identifier.ToString()] = (hardware, sensor);
                    }
                }

                _problem = _controls.Count == 0 ? "This motherboard does not offer its fans, or a security program blocks the driver." : null;
                _logger.LogInformation("Motherboard fans: {Count} controls, driver {Version}", _controls.Count, PawnIo.Version);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning(ex, "The motherboard could not be opened");
                _problem = "The motherboard could not be read: " + ex.Message;
            }

            return _problem;
        }
    }

    public IReadOnlyList<FanReading> Read()
    {
        lock (_gate)
        {
            if (_computer is null)
            {
                return [];
            }

            foreach (var hardware in All(_computer))
            {
                hardware.Update();
            }

            ProcessorTemperature = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Cpu).SelectMany(h => h.Sensors)
                .Where(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 130)
                .OrderByDescending(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault()?.Value;
            return _controls.Select(c =>
            {
                var (hardware, sensor) = c.Value;
                var fan = hardware.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan && s.Index == sensor.Index);
                return new FanReading(c.Key, fan?.Name ?? sensor.Name, fan?.Value, sensor.Value, true);
            }).ToList();
        }
    }

    public string? Set(string id, double? speed)
    {
        lock (_gate)
        {
            if (!_controls.TryGetValue(id, out var found) || found.Sensor.Control is not { } control)
            {
                return "This fan was not found.";
            }

            if (speed is { } percent)
            {
                control.SetSoftware((float)Math.Clamp(percent, control.MinSoftwareValue, control.MaxSoftwareValue));
            }
            else if (control.ControlMode == ControlMode.Software)
            {
                control.SetDefault();
            }

            return null;
        }
    }

    public string? Reset()
    {
        lock (_gate)
        {
            string? error = null;
            foreach (var id in _controls.Keys)
            {
                try
                {
                    Set(id, null);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // One fan that does not answer must not keep the others from going back.
                    _logger.LogWarning(ex, "The fan {Fan} could not be given back to the BIOS", id);
                    error = ex.Message;
                }
            }

            return error;
        }
    }

    public async Task<string?> ChangeDriverAsync(bool install, CancellationToken cancellationToken = default)
    {
        Close();
        var folder = Path.Combine(Path.GetTempPath(), "avgstef driver " + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "PawnIO_setup.exe");
            await using (var source = typeof(MotherboardFans).Assembly.GetManifestResourceStream("PawnIO_setup.exe") ?? throw new InvalidOperationException("The driver's setup is missing."))
            await using (var target = File.Create(path))
            {
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            // Keep the file open for reading, so nobody can swap it between the check and the start.
            await using var guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(guard, cancellationToken).ConfigureAwait(false)), InstallerHash, StringComparison.OrdinalIgnoreCase))
            {
                return "The driver's setup is damaged, so it was not started.";
            }

            var start = new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            start.ArgumentList.Add(install ? "-install" : "-uninstall");
            start.ArgumentList.Add("-silent");
            using var process = Process.Start(start);
            if (process is null)
            {
                return "The setup could not be started.";
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("PawnIO setup ({Action}) ended with {Code}", install ? "install" : "uninstall", process.ExitCode);
            return IsDriverInstalled == install ? null : $"The setup ended without success (code {process.ExitCode}).";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Windows was not allowed to start the setup.";
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "The driver could not be changed");
            return ex.Message;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "The temporary folder stays until Windows cleans up");
            }
        }
    }

    public void Dispose() => Close();

    private void Close()
    {
        lock (_gate)
        {
            Reset();
            _computer?.Close();
            _computer = null;
            _controls.Clear();
            _problem = null;
            ProcessorTemperature = null;
        }
    }

    private static IEnumerable<IHardware> All(Computer computer) => computer.Hardware.SelectMany(h => h.SubHardware.Prepend(h));
}

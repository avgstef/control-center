using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

public interface IElevationService
{
    bool IsElevated { get; }

    /// <summary>Starts a new avgstef with administrator rights (Windows shows its UAC prompt) and closes this one.</summary>
    OperationResult RestartElevated();
}

/// <summary>avgstef never elevates on its own; this runs only when the user presses "Restart as administrator".</summary>
public sealed class ElevationService : IElevationService
{
    private const int ErrorCancelled = 1223;

    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<ElevationService> _logger;

    public ElevationService(ISystemInfoProvider systemInfo, ILogger<ElevationService> logger)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsElevated => _systemInfo.IsProcessElevated();

    public OperationResult RestartElevated()
    {
        if (Demo.DemoMode.IsOn)
        {
            return OperationResult.Failure("The demo does not ask for administrator rights.");
        }

        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path))
        {
            return OperationResult.Failure("avgstef could not find its own executable to restart.");
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(path, SingleInstance.TakeOverArgument) { UseShellExecute = true, Verb = "runas" });
            _logger.LogInformation("Restarting avgstef with administrator rights at the user's request");
            Application.Current?.Shutdown();
            return OperationResult.Success("Restarting as administrator…");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return OperationResult.Failure("The administrator prompt was cancelled; avgstef keeps running with standard rights.", ex);
        }
        catch (Win32Exception ex)
        {
            _logger.LogError(ex, "Elevated restart failed");
            return OperationResult.Failure($"avgstef could not restart as administrator: {PlainError.Explain(ex)}", ex);
        }
    }
}

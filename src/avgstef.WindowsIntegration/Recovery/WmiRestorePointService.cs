using avgstef.Core.Formatting;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using avgstef.Core.Recovery;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Recovery;

/// <summary>System Restore through WMI (<c>root\default:SystemRestore</c>).</summary>
public sealed class WmiRestorePointService : IRestorePointService
{
    private const string Scope = @"\\.\root\default";
    private const int ModifySettings = 12;
    private const int BeginSystemChange = 100;

    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<WmiRestorePointService> _logger;

    public WmiRestorePointService(ISystemInfoProvider systemInfo, ILogger<WmiRestorePointService> logger)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<RestorePointStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_systemInfo.IsProcessElevated())
        {
            return Task.FromResult(new RestorePointStatus(false, "Run avgstef as administrator to see and create restore points.", []));
        }

        return Task.Run(() =>
        {
            try
            {
                var points = ReadPoints();
                return new RestorePointStatus(true,
                    points.Count == 0 ? "No restore points exist. System Protection may be turned off for the system drive." : $"{Amount.Of(points.Count, "restore point")} on this PC.",
                    points);
            }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not read restore points");
                return new RestorePointStatus(false, IsMissing(ex) ? NoSystemRestore : $"Windows did not list the restore points. System Protection may be turned off. {PlainError.Explain(ex)}", []);
            }
        }, cancellationToken);
    }

    public Task<OperationResult> CreateAsync(string description, CancellationToken cancellationToken = default)
    {
        if (!_systemInfo.IsProcessElevated())
        {
            return Task.FromResult(OperationResult.Failure("Creating a restore point needs administrator rights."));
        }

        var text = string.IsNullOrWhiteSpace(description) ? "avgstef" : description.Trim();
        if (text.Length > 60)
        {
            text = text[..60];
        }

        return Task.Run(() =>
        {
            try
            {
                var before = ReadPoints().FirstOrDefault()?.SequenceNumber ?? 0;
                using var restore = new ManagementClass(new ManagementScope(Scope), new ManagementPath("SystemRestore"), null);
                using var input = restore.GetMethodParameters("CreateRestorePoint");
                input["Description"] = text;
                input["RestorePointType"] = ModifySettings;
                input["EventType"] = BeginSystemChange;
                using var output = restore.InvokeMethod("CreateRestorePoint", input, null);
                var code = Convert.ToUInt32(output?["ReturnValue"] ?? 1u, CultureInfo.InvariantCulture);
                if (code != 0)
                {
                    return OperationResult.Failure($"Windows could not create a restore point (code {code}). Check that System Protection is turned on for the system drive.");
                }

                var latest = ReadPoints().FirstOrDefault();
                if (latest is null || latest.SequenceNumber <= before)
                {
                    var when = latest?.Created?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "unknown";
                    return OperationResult.Failure($"Windows did not create a new restore point. By default it creates at most one every 24 hours; the latest is from {when}.");
                }

                _logger.LogInformation("Created restore point {Sequence}: {Description}", latest.SequenceNumber, text);
                return OperationResult.Success($"Restore point created: “{text}”.");
            }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Creating a restore point failed");
                return OperationResult.Failure(IsMissing(ex) ? NoSystemRestore : $"Windows could not create a restore point. {PlainError.Explain(ex)}", ex);
            }
        }, cancellationToken);
    }

    private const string NoSystemRestore = "This Windows has no System Restore. avgstef's own undo for tweaks and settings works without it.";

    private static bool IsMissing(Exception ex)
        => ex is ManagementException { ErrorCode: ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace or ManagementStatus.ProviderLoadFailure or ManagementStatus.ProviderFailure };

    private static List<RestorePoint> ReadPoints()
    {
        var points = new List<RestorePoint>();
        using var searcher = new ManagementObjectSearcher(Scope, "SELECT SequenceNumber, Description, CreationTime FROM SystemRestore");
        using var results = searcher.Get();
        foreach (var item in results)
        {
            using (item)
            {
                DateTimeOffset? created = null;
                if (item["CreationTime"] is string time)
                {
                    try
                    {
                        created = new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(time));
                    }
                    catch (ArgumentException)
                    {
                    }
                }

                points.Add(new RestorePoint(
                    Convert.ToInt64(item["SequenceNumber"] ?? 0, CultureInfo.InvariantCulture),
                    item["Description"]?.ToString() ?? "Restore point",
                    created));
            }
        }

        return points.OrderByDescending(p => p.SequenceNumber).ToList();
    }
}

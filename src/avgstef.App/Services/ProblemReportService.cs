using System.Globalization;
using System.IO;
using avgstef.Core.Configuration;
using avgstef.Core.Performance;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Logging;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>Writes a report for people who help. It stays on the PC until the user shares it.</summary>
public sealed class ProblemReportService
{
    private readonly IAppPaths _paths;
    private readonly ISystemInfoProvider _system;
    private readonly IGraphicsCard _card;
    private readonly PerformanceConfigStore _performance;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<ProblemReportService> _logger;

    public ProblemReportService(IAppPaths paths, ISystemInfoProvider system, IGraphicsCard card, PerformanceConfigStore performance, ISettingsService settings, TimeProvider time, ILogger<ProblemReportService> logger)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _system = system ?? throw new ArgumentNullException(nameof(system));
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string Folder => Path.Combine(_paths.ConfigurationDirectory, "reports");

    /// <summary>Returns the path of the report, or why it could not be written.</summary>
    public Task<OperationResult> WriteAsync() => Task.Run(() =>
    {
        try
        {
            var now = _time.GetLocalNow();
            var path = Path.Combine(Folder, $"avgstef report {now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)}.txt");
            Directory.CreateDirectory(Folder);
            File.WriteAllText(path, ProblemReport.Build(Facts(), RecentLog(), now));
            return OperationResult.Success(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The problem report could not be written");
            return OperationResult.Failure(PlainError.Explain(ex), ex);
        }
    });

    private IEnumerable<string> Facts()
    {
        var windows = _system.GetOperatingSystem();
        yield return $"avgstef: {AppInfo.Version} ({AppInfo.RuntimeDescription})";
        yield return $"Windows: {windows.ProductName} {windows.DisplayVersion} (build {windows.BuildNumber})";
        yield return $"Processor: {_system.GetProcessor().Name}";
        yield return $"Graphics: {_card.Limits?.ToString() ?? "none that avgstef can control"}";
        yield return $"Administrator rights: {(_system.IsProcessElevated() ? "yes" : "no")}";
        var performance = _performance.Current;
        yield return $"Profile: {(performance.Current.IsBuiltIn ? performance.Current.Name : "own")}, fan {performance.Current.Fan.Mode}, power {performance.Current.Graphics.Power}%, clocks {performance.Current.Graphics.Core}/{performance.Current.Graphics.Memory} MHz, board fans with a rule: {performance.Fans.Count}";
        yield return $"Starts with Windows: {(_settings.Current.StartWithWindows ? "yes" : "no")}";
    }

    /// <summary>Today's log and the one before.</summary>
    private IEnumerable<string> RecentLog()
    {
        if (!Directory.Exists(_paths.LogDirectory))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(_paths.LogDirectory, JsonLinesFileLoggerProvider.FilePrefix + "*.log").Order(StringComparer.Ordinal).TakeLast(2))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                yield return line;
            }
        }
    }
}

using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using avgstef.Infrastructure.Networking;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Looks once a day whether GitHub has a newer avgstef, and says so once for every version. Nothing is downloaded or
/// installed by itself: the user opens the release page and decides.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    private const long LargestAnswer = 2 * 1024 * 1024;
    private static readonly string[] Hosts = ["api.github.com"];
    private static readonly Uri Latest = new("https://api.github.com/repos/avgstef/control-center/releases/latest");
    private static readonly TimeSpan Often = TimeSpan.FromHours(24);

    private readonly CheckedDownloads _downloads;
    private readonly ISettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly IShellLauncher _shell;
    private readonly TimeProvider _time;
    private readonly ILogger<AppUpdateService> _logger;
    private readonly string _version;
    private DispatcherTimer? _timer;

    public AppUpdateService(CheckedDownloads downloads, ISettingsService settings, INotificationService notifications, IShellLauncher shell, TimeProvider time, ILogger<AppUpdateService> logger, string? version = null)
    {
        _downloads = downloads ?? throw new ArgumentNullException(nameof(downloads));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _version = version ?? AppInfo.Version;
    }

    public event EventHandler? Changed;

    /// <summary>The newer version, or null.</summary>
    public AppRelease? Available { get; private set; }

    public void Start()
    {
        // A minute after the start, so it never slows avgstef down, and then every hour to see whether a day has passed.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            await CheckIfDueAsync();
        };
        _timer.Start();
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer = null;
    }

    internal async Task CheckIfDueAsync()
    {
        var settings = _settings.Current;
        if (settings.CheckForNewVersion && !(_time.GetUtcNow() - settings.LastVersionCheck < Often))
        {
            await CheckAsync();
        }
    }

    /// <summary>Asks GitHub now. The answer is a sentence for the user.</summary>
    public async Task<OperationResult> CheckAsync()
    {
        try
        {
            var answer = await _downloads.GetAsync(Latest, Hosts, LargestAnswer);
            var release = answer is null ? null : AppRelease.Parse(Encoding.UTF8.GetString(answer));
            var settings = _settings.Current;
            settings.LastVersionCheck = _time.GetUtcNow();
            Available = release is not null && release.IsNewerThan(_version) ? release : null;
            var isNews = Available is { } found && settings.NotifiedVersion != found.Version.ToString();
            if (isNews)
            {
                settings.NotifiedVersion = Available!.Version.ToString();
            }

            await _settings.SaveAsync(settings);
            if (isNews)
            {
                _notifications.Post(NotificationSeverity.Info, $"{Available!.Name} is out", "Open Settings, About avgstef to see what is new and to get it.");
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return release is null
                ? OperationResult.Failure("GitHub has no answer about new versions right now.")
                : OperationResult.Success(Available is { } newer ? $"{newer.Name} is out." : "This is the newest version.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogInformation("Looking for a new avgstef failed: {Reason}", ex.Message);
            return OperationResult.Failure(PlainError.Explain(ex), ex);
        }
    }

    public OperationResult OpenPage() => _shell.OpenUri(Available?.Page.AbsoluteUri ?? AppRelease.Repository + "/releases");
}

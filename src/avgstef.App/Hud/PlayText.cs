using System.Globalization;
using avgstef.Core.Gaming;

namespace avgstef.App.Hud;

/// <summary>Short sentences about when a game was played.</summary>
public static class PlayText
{
    public static string LastPlayed(GameSessionReport report, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(report);
        var days = (now.LocalDateTime.Date - report.Started.LocalDateTime.Date).Days;
        var when = days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            < 7 => "on " + report.Started.LocalDateTime.ToString("dddd", CultureInfo.InvariantCulture),
            _ => "on " + report.Started.LocalDateTime.ToString("d MMMM", CultureInfo.InvariantCulture),
        };
        return $"Last played {when}, {Services.GameBoostService.FormatDuration(report.Duration)}";
    }
}

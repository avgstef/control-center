using avgstef.Core.Configuration;
using Microsoft.Win32;

namespace avgstef.App.Services;

/// <summary>
/// The setup asks what avgstef may look up on the internet. It cannot write anybody's settings, so it leaves the answers in
/// the registry, and avgstef follows them when it makes the first settings of a user. Later only Settings counts.
/// </summary>
public static class SetupChoices
{
    private const string Key = @"Software\avgstef";

    /// <summary>Reads one answer of the setup: false for "no", null when it was never asked.</summary>
    public static bool? Read(string name)
    {
        try
        {
            foreach (var root in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                using var hive = RegistryKey.OpenBaseKey(root, RegistryView.Registry64);
                using var key = hive.OpenSubKey(Key);
                if (key?.GetValue(name) is int answer)
                {
                    return answer != 0;
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Then the normal values apply, and Settings has a switch for each.
        }

        return null;
    }

    /// <summary>Returns true when an answer changed something.</summary>
    public static bool Apply(AppSettings settings, Func<string, bool?> answer)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(answer);
        var changed = false;
        if (answer("OnlinePictures") == false)
        {
            settings.ShowGameFootage = settings.DownloadAppIcons = false;
            changed = true;
        }

        if (answer("CheckNewVersion") == false)
        {
            settings.CheckForNewVersion = false;
            changed = true;
        }

        if (answer("CheckAppUpdates") == false)
        {
            settings.UpdateCheckIntervalHours = 0;
            changed = true;
        }

        return changed;
    }
}

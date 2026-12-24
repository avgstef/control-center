using System.Text.RegularExpressions;
using avgstef.Core.Formatting;
using avgstef.Core.Optimization;

namespace avgstef.Modules.Optimization;

public enum TextVerdict
{
    /// <summary>avgstef has the same change, with a review, a check and an undo.</summary>
    Offered,

    /// <summary>It does something, but not for speed.</summary>
    Taste,

    /// <summary>It sets what Windows uses anyway.</summary>
    Default,

    /// <summary>It does nothing on Windows 11, or nothing anybody could measure.</summary>
    Placebo,

    /// <summary>avgstef does not know it. That is not the same as safe.</summary>
    Unknown,

    /// <summary>It takes protection, stability or speed away.</summary>
    Harmful,

    /// <summary>A comment or a title.</summary>
    Nothing,
}

/// <param name="Text">What the line does, in plain words.</param>
/// <param name="Tweak">avgstef's own tweak with the same change, or null.</param>
public sealed record TranslatedLine(TextLine Line, TextVerdict Verdict, string Text, TweakDefinition? Tweak = null);

/// <summary>
/// Says what the lines of a tweak from Reddit or YouTube do. It compares them with avgstef's own catalog and with a list of
/// well-known ones; the text is never run. What is on neither list is called unknown.
/// </summary>
public static class TweakTranslator
{
    private const TextVerdict Bad = TextVerdict.Harmful;
    private const TextVerdict Nil = TextVerdict.Placebo;
    private const TextVerdict Own = TextVerdict.Taste;

    /// <summary>Values that are often passed around and are not in the catalog. The key is only compared when the name alone is not enough.</summary>
    private static readonly (string Name, string? Key, string? Value, TextVerdict Verdict, string Text)[] Values =
    [
        ("DisableAntiSpyware", null, "1", Bad, "Tries to switch Microsoft Defender off. Windows 11 ignores it, and programs that set it are treated as malware."),
        ("DisableAntiVirus", null, "1", Bad, "Tries to switch Microsoft Defender off. Windows 11 ignores it, and programs that set it are treated as malware."),
        ("DisableRealtimeMonitoring", null, "1", Bad, "Switches off the protection that checks files while you use them."),
        ("DisableBehaviorMonitoring", null, "1", Bad, "Switches off a part of Microsoft Defender."),
        ("DisableIOAVProtection", null, "1", Bad, "Stops the check of downloaded files."),
        ("DisableOnAccessProtection", null, "1", Bad, "Switches off a part of Microsoft Defender."),
        ("TamperProtection", null, null, Bad, "Tries to weaken the lock that keeps malware from switching Defender off. Windows refuses it."),
        ("EnableLUA", null, "0", Bad, "Switches User Account Control off, so every program runs with full rights without asking. Store apps stop working, and nothing gets faster."),
        ("ConsentPromptBehaviorAdmin", null, "0", Bad, "Lets every program take administrator rights without asking you."),
        ("PromptOnSecureDesktop", null, "0", Bad, "Lets other programs click on the question for administrator rights."),
        ("EnableFirewall", null, "0", Bad, "Switches the firewall off. It costs no frames."),
        ("HypervisorEnforcedCodeIntegrity", null, null, Bad, "Changes Memory Integrity, which keeps malware out of the core of Windows. Some anti-cheats need it."),
        ("Enabled", "HypervisorEnforcedCodeIntegrity", "0", Bad, "Switches Memory Integrity off, which keeps malware out of the core of Windows. It can cost a few percent of speed, and some anti-cheats need it."),
        ("RequirePlatformSecurityFeatures", null, "0", Bad, "Takes protection of the core of Windows away."),
        ("LsaCfgFlags", null, "0", Bad, "Takes the protection of your saved sign-ins away."),
        ("RunAsPPL", null, "0", Bad, "Takes the protection of your saved sign-ins away."),
        ("DisableTaskOffload", null, "1", Bad, "Makes the processor do work that the network card does better."),
        ("PagingFiles", null, null, Bad, "Changes the page file. Without one, games and Windows crash as soon as the memory is full, even with 32 GB."),
        ("ClearPageFileAtShutdown", null, "1", Bad, "Makes every shutdown take minutes and wears the drive. It was made for computers with secret data."),
        ("AlwaysUnloadDLL", null, "1", Nil, "Windows has not read this value since Windows 2000."),
        ("IoPageLockLimit", null, null, Nil, "Windows has not read this value since Windows Vista."),
        ("SecondLevelDataCache", null, null, Nil, "Only for processors from before 1997. Every newer one tells Windows its cache itself."),
        ("ThirdLevelDataCache", null, null, Nil, "Windows has never read this value."),
        ("SystemPages", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("PoolUsageMaximum", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("PagedPoolSize", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("NonPagedPoolSize", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("SessionPoolSize", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("SessionViewSize", null, null, Nil, "Sizes a part of the memory that is plentiful on 64-bit Windows, so games gain nothing."),
        ("DefaultTTL", null, null, Nil, "Says how many routers a packet may pass. It has nothing to do with ping."),
        ("TcpMaxDupAcks", null, null, Nil, "Only matters on lines that lose packets, and Windows handles those better by itself."),
        ("MaxUserPort", null, null, Nil, "Windows has not read this value since Windows Vista."),
        ("GlobalMaxTcpWindowSize", null, null, Nil, "Windows has not read this value since Windows Vista; it sizes the window itself."),
        ("TcpWindowSize", null, null, Nil, "Windows has not read this value since Windows Vista; it sizes the window itself."),
        ("SackOpts", null, null, Nil, "Windows uses this anyway."),
        ("NonBestEffortLimit", null, null, Nil, "The famous “reserved 20% of bandwidth”. Windows never held it back for games; it only gives it to programs that ask."),
        ("TcpAckFrequency", null, "1", Own, "Sends the answer to every packet at once instead of waiting a moment. It can help the few games that use TCP. Most shooters use UDP, where it does nothing."),
        ("TCPNoDelay", null, "1", Own, "Sends small packets at once. It can help the few games that use TCP. Most shooters use UDP, where it does nothing."),
        ("TcpDelAckTicks", null, null, Own, "Belongs to TcpAckFrequency: how long Windows waits with an answer. It only matters for the few games that use TCP."),
        ("MouseDataQueueSize", null, null, Bad, "Makes the list of waiting mouse movements shorter. Movements get lost with fast mice, and the delay stays the same."),
        ("KeyboardDataQueueSize", null, null, Bad, "Makes the list of waiting key presses shorter. Presses can get lost, and the delay stays the same."),
        ("SmoothMouseXCurve", null, null, Own, "Changes the curve of “Enhance pointer precision”. It has no effect when that is off, which is better for games."),
        ("SmoothMouseYCurve", null, null, Own, "Changes the curve of “Enhance pointer precision”. It has no effect when that is off, which is better for games."),
        ("MouseSensitivity", null, null, Own, "Sets the pointer speed. 10 is the middle, where every movement counts once."),
        ("ThreadPriority", @"Services\", null, Nil, "Meant to give a driver priority. Nobody has shown a difference in games."),
        ("NoLazyMode", null, null, Nil, "Keeps the multimedia scheduler awake. Nobody has shown a difference in games."),
        ("AlwaysOn", "Multimedia", null, Nil, "Keeps the multimedia scheduler awake. Nobody has shown a difference in games."),
        ("LazyModeTimeout", null, null, Nil, "Belongs to a value that shows no difference in games."),
        ("EnergyEstimationEnabled", null, null, Nil, "Only decides whether Windows guesses how much power apps use."),
        ("CsEnabled", null, null, Own, "Changes how the PC sleeps. Newer Windows versions ignore it."),
        ("PlatformAoAcOverride", null, null, Own, "Changes how the PC sleeps. It can keep a laptop from waking up."),
        ("CoreParkingDisabled", null, null, Nil, "Windows does not read this value."),
        ("TdrLevel", null, "0", Bad, "Stops Windows from restarting a graphics driver that hangs. The PC freezes for good instead."),
        ("TdrDelay", null, null, Own, "Waits longer before a hanging graphics driver is restarted. It can help programs that calculate on the card; games do not get faster."),
        ("PP_ThermalAutoThrottlingEnable", null, "0", Bad, "Stops the graphics card from slowing down when it gets too hot. It can be damaged."),
        ("DisableDynamicPstate", null, "1", Own, "Keeps an NVIDIA card at full clock all the time. It gets warmer and louder on the desktop, and games already use the full clock."),
        ("PerfLevelSrc", null, null, Own, "Keeps an NVIDIA card at a fixed clock. It gets warmer and louder on the desktop, and games already use the full clock."),
        ("RmGpsPsEnablePerCpuCoreDpc", null, null, Nil, "A value of NVIDIA’s driver that NVIDIA does not describe. Nobody has shown a difference."),
        ("MSISupported", null, "1", Own, "Lets a device use a newer way to call the processor. Graphics cards from the last years use it anyway; for some other devices Windows no longer starts with it."),
        ("DevicePriority", "Interrupt", null, Nil, "Meant to give a device priority. Measurements show no difference that holds."),
        ("DisplayPostProcessing", null, null, Nil, "Windows does not read this value for games."),
        ("GPU Priority", "Tasks", "18", Nil, "The highest value Windows knows here is 31, and no game has shown a difference between them."),
        ("EnableULPS", null, "0", Own, "Keeps the second card of an old AMD pair awake. It means nothing for one card."),
        ("AppsUseLightTheme", null, null, Own, "Chooses the light or the dark look of apps. You find it under Tune, Windows look."),
        ("SystemUsesLightTheme", null, null, Own, "Chooses the light or the dark look of Windows. You find it under Tune, Windows look."),
        ("Hidden", @"Explorer\Advanced", null, Own, "Shows or hides hidden files."),
        ("LaunchTo", null, null, Own, "Chooses what File Explorer opens first."),
        ("TaskbarAl", null, null, Own, "Moves the taskbar icons to the left or the middle. You find it under Tune, Windows look."),
        ("ShowTaskViewButton", null, null, Own, "Shows or hides a button on the taskbar."),
        ("TaskbarMn", null, null, Own, "Shows or hides a button on the taskbar."),
        ("TaskbarDa", null, null, Own, "Shows or hides the widgets button."),
        ("SearchboxTaskbarMode", null, null, Own, "Changes the search field on the taskbar."),
        ("VisualFXSetting", null, null, Own, "Chooses which effects Windows shows. It helps slow PCs on the desktop, not in games."),
        ("UserPreferencesMask", null, null, Own, "Chooses which effects Windows shows. It helps slow PCs on the desktop, not in games."),
        ("ListviewShadow", null, null, Own, "The shadow under the names of desktop icons."),
        ("DragFullWindows", null, null, Own, "Shows the content of a window while you move it."),
        ("FontSmoothing", null, null, Own, "Smooth edges of letters. Text is hard to read without it."),
        ("EnableAeroPeek", null, null, Own, "Shows the desktop when the mouse rests in the corner."),
        ("OverlayTestMode", null, "5", Own, "Switches multi-plane overlay off. It can stop flicker with some NVIDIA drivers, and it can add delay in windowed games."),
    ];

    /// <summary>Services whose start type is often changed. The catalog has the ones that are safe to switch off.</summary>
    private static readonly Dictionary<string, (TextVerdict Verdict, string Text)> Services = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WinDefend"] = (Bad, "Switches Microsoft Defender off."),
        ["WdNisSvc"] = (Bad, "Switches a part of Microsoft Defender off."),
        ["Sense"] = (Bad, "Switches a part of Microsoft Defender off."),
        ["SecurityHealthService"] = (Bad, "Switches Windows Security off, so warnings no longer reach you."),
        ["wscsvc"] = (Bad, "Switches Windows Security off, so warnings no longer reach you."),
        ["mpssvc"] = (Bad, "Switches the firewall off. Store apps and parts of the network stop working too."),
        ["BFE"] = (Bad, "Switches off what the firewall and VPNs stand on. The internet can stop working."),
        ["Dnscache"] = (Bad, "Every address is looked up again each time, so the internet gets slower."),
        ["Dhcp"] = (Bad, "Without it the PC gets no address, and the internet stops working."),
        ["NlaSvc"] = (Bad, "Windows no longer knows whether it is online; some apps refuse to work."),
        ["Themes"] = (Own, "Windows loses its look. Games do not get faster."),
        ["AudioSrv"] = (Bad, "Switches all sound off."),
        ["CryptSvc"] = (Bad, "Updates and signed programs stop working."),
        ["BITS"] = (Bad, "Windows and the Store can no longer download anything."),
        ["TrustedInstaller"] = (Bad, "Windows can no longer install updates."),
        ["EventLog"] = (Bad, "Windows no longer writes down what goes wrong, and several other services stop."),
        ["Schedule"] = (Bad, "Many parts of Windows need the task scheduler and break without it."),
        ["TabletInputService"] = (Own, "Switches the touch keyboard off. On some versions the Start menu search needs it."),
        ["SysMain"] = (Own, "Loads apps you often use in advance. Without it apps start a little slower; on an SSD the difference is small."),
        ["VSS"] = (Bad, "Restore points and backups stop working."),
        ["swprv"] = (Bad, "Restore points and backups stop working."),
        ["FontCache"] = (Own, "Fonts are read again each time, so apps start slower."),
    };

    private static readonly (Regex Pattern, TextVerdict Verdict, string Text)[] Programs =
    [
        (Rule(@"-e(?:nc|ncodedcommand|c)?\s+[A-Za-z0-9+/=]{20,}|FromBase64String|[A-Za-z0-9+/]{200,}"), Bad, "The real command is hidden in unreadable text. Nobody hides something harmless."),
        (Rule(@"\b(?:iex|invoke-expression)\b|DownloadString|DownloadFile|\b(?:iwr|irm|invoke-webrequest|invoke-restmethod|bitsadmin|certutil\s+.*-urlcache|curl|wget|start-bitstransfer)\b"), Bad, "Loads something from the internet and often runs it. It can be something else tomorrow than today."),
        (Rule(@"\b(?:set|add)-mppreference\b"), Bad, "Changes Microsoft Defender, for example so that it no longer looks at some files."),
        (Rule(@"\bnetsh\s+(?:advfirewall|firewall)\b.*\b(?:off|disable)\b|set-netfirewallprofile.*false"), Bad, "Switches the firewall off. It costs no frames."),
        (Rule(@"^(?:takeown|icacls|cacls)\b"), Bad, "Takes files or settings away from Windows, usually to change or delete something that is protected."),
        (Rule(@"^(?:format|diskpart|cipher)\b"), Bad, "Works on whole drives. A mistake here deletes everything."),
        (Rule(@"^(?:vssadmin|wmic\s+shadowcopy|wbadmin)\b.*\bdelete\b|disable-computerrestore"), Bad, "Deletes restore points, so there is no way back."),
        (Rule(@"^(?:rd|rmdir|del|erase|remove-item|rm|ri)\b.*(?:system32|\\windows\\(?!temp|prefetch|softwaredistribution)|winsxs)"), Bad, "Deletes files of Windows."),
        (Rule(@"^(?:rd|rmdir|del|erase|remove-item|rm|ri)\b.*(?:prefetch)"), Nil, "Deletes what Windows learned about starting your apps. They start slower until it has learned again."),
        (Rule(@"^(?:rd|rmdir|del|erase|remove-item|rm|ri)\b.*(?:temp|cache|softwaredistribution)"), Own, "Deletes temporary files. Care, Clean up does the same, shows them first and leaves alone what is in use."),
        (Rule(@"^(?:rd|rmdir|del|erase|remove-item|rm|ri)\b"), TextVerdict.Unknown, "Deletes files. avgstef cannot tell what is lost."),
        (Rule(@"\bremove-appx(?:provisioned)?package\b"), Own, "Removes preinstalled apps. Tune, Preinstalled apps does the same one by one, protects what Windows needs and can bring them back."),
        (Rule(@"^powercfg\b.*(?:-h|/h|hibernate)\s+off"), Own, "Switches hibernation and fast start-up off, and frees some space. avgstef has the same under Turn off hibernation."),
        (Rule(@"^powercfg\b.*duplicatescheme\s+e9a42b02"), Own, "Adds the Ultimate Performance plan. avgstef has the same in Tune."),
        (Rule(@"^powercfg\b"), Own, "Changes the power plan. avgstef changes the parts that matter in Tune and on the Processor page."),
        (Rule(@"^netsh\s+int(?:erface)?\s+tcp\s+set\b.*autotuning(?:level)?=disabled"), Bad, "Stops Windows from adjusting to your line. Downloads get much slower on fast connections."),
        (Rule(@"^netsh\s+int(?:erface)?\s+tcp\s+set\b.*(?:chimney|dca|netdma)"), Nil, "Windows 10 and 11 no longer have this part."),
        (Rule(@"^netsh\s+int(?:erface)?\s+tcp\s+set\b"), Nil, "Changes how TCP works. Most games use UDP, so ping stays the same."),
        (Rule(@"^netsh\s+(?:winsock|int(?:erface)?\s+ip)\s+reset\b|^ipconfig\s+/(?:flushdns|release|renew)"), Own, "Resets a part of the network. It repairs a broken connection and does nothing for a working one."),
        (Rule(@"^(?:sfc|dism)\b"), Own, "Checks and repairs the files of Windows. Useful when something is broken; it makes nothing faster."),
        (Rule(@"^schtasks\b.*/(?:delete|change)\b|disable-scheduledtask|unregister-scheduledtask"), TextVerdict.Unknown, "Switches off a task that Windows or a program runs on a schedule. avgstef does not know this one."),
        (Rule(@"^(?:net\s+stop|stop-service|sc\s+stop)\b"), Own, "Stops a service until the next start of the PC."),
        (Rule(@"^sc\s+delete\b"), Bad, "Deletes a service for good. Windows has no way to bring it back."),
        (Rule(@"^(?:taskkill|stop-process|kill)\b"), Own, "Closes a program. Nothing stays changed."),
        (Rule(@"\bemptystandbylist\b|\bRAMMap\b.*-E"), Nil, "Empties memory that Windows gives to a game at once anyway. The next loading screen gets longer."),
        (Rule(@"^fsutil\s+behavior\s+set\s+disabledeletenotify\s+1"), Bad, "Stops Windows from telling the SSD what is free. It gets slower over time."),
        (Rule(@"^fsutil\b"), Own, "Changes how Windows keeps files. Games do not get faster."),
        (Rule(@"^wmic\s+process\b.*setpriority"), Nil, "Gives a program priority until it closes. It rarely helps and can make sound and mouse stutter."),
        (Rule(@"^bcdedit\b"), TextVerdict.Unknown, "Changes how Windows starts. A wrong value can keep it from starting."),
        (Rule(@"^(?:regedit|reg\s+import|regini)\b"), TextVerdict.Unknown, "Brings in another registry file. Open that file here to see what it does."),
    ];

    private static readonly Dictionary<string, (TextVerdict Verdict, string Text)> BootSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["useplatformclock"] = (Bad, "Forces a slow clock of the mainboard. It lowers frame rates, and often shows up in lists that promise the opposite."),
        ["useplatformtick"] = (Nil, "Changes which clock wakes Windows. Differences in games have not been shown."),
        ["disabledynamictick"] = (Nil, "Keeps the clock running when nothing happens. Differences in games have not been shown, and laptops lose battery."),
        ["tscsyncpolicy"] = (Nil, "Says how the clocks of the processor cores are compared. Every processor of the last ten years does this itself."),
        ["nx"] = (Bad, "Changes a protection against malware in memory. Games do not get faster."),
        ["hypervisorlaunchtype"] = (Bad, "Switches off the base of Memory Integrity, of virtual machines and of WSL. Some anti-cheats need it."),
        ["testsigning"] = (Bad, "Lets drivers without a signature load. Most anti-cheats refuse to start then."),
        ["nointegritychecks"] = (Bad, "Lets changed drivers load. Most anti-cheats refuse to start then."),
        ["loadoptions"] = (Bad, "Is used to switch protection off at the start of Windows."),
        ["bootux"] = (Own, "Hides the picture while Windows starts."),
        ["quietboot"] = (Own, "Hides the picture while Windows starts."),
        ["bootmenupolicy"] = (Own, "Chooses the look of the start menu for repairs."),
        ["numproc"] = (Bad, "Limits how many processor cores Windows may use. Without it all are used; the line can only take some away."),
        ["maxmem"] = (Bad, "Limits how much memory Windows may use."),
        ["removememory"] = (Bad, "Takes memory away from Windows."),
        ["increaseuserva"] = (Nil, "Only had a meaning on 32-bit Windows."),
        ["pae"] = (Nil, "Only had a meaning on 32-bit Windows."),
        ["x2apicpolicy"] = (Nil, "Changes how the processor cores call each other. Windows chooses the right way itself."),
        ["timeout"] = (Own, "Sets how long the list of systems is shown at the start."),
    };

    public static IReadOnlyList<TranslatedLine> Translate(string text) => TweakText.Read(text).Select(Translate).ToList();

    public static TranslatedLine Translate(TextLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Action switch
        {
            NoEffect => new TranslatedLine(line, TextVerdict.Nothing, string.Empty),
            SetValue set => Set(line, set),
            DeleteValue delete => Delete(line, delete),
            SetBoot boot => Boot(line, boot),
            RunCommand command => Command(line, command),
            _ => Unknown(line),
        };
    }

    private static TranslatedLine Unknown(TextLine line) => new(line, TextVerdict.Unknown, "avgstef does not know this line. That does not mean that it is safe.");

    private static TranslatedLine Set(TextLine line, SetValue set)
    {
        if (set.Hive is { } hive)
        {
            var same = Find(hive, set.Key, set.Name).ToList();
            if (same.FirstOrDefault(f => RegistryValueFormat.AreEqual(f.Change.Value, set.Value)) is { Tweak: { } tweak })
            {
                return Same(line, tweak);
            }

            if (same.FirstOrDefault() is { Tweak: { } other } found && set.Value is not null)
            {
                if (string.Equals(found.Change.WindowsDefault, RegistryValueFormat.Format(set.Value), StringComparison.OrdinalIgnoreCase))
                {
                    return new TranslatedLine(line, TextVerdict.Default, "Sets what Windows uses anyway.");
                }

                // The name alone can be on the list of known values with something more exact to say.
                return Known(line, set) ?? new TranslatedLine(line, TextVerdict.Unknown, $"The same setting as avgstef’s “{other.Name}”, but with {RegistryValueFormat.Format(set.Value)} instead of {found.Change.ValueText}. avgstef does not know what this value does.");
            }
        }

        if (ServiceOf(set.Key) is { } service && set.Name.Equals("Start", StringComparison.OrdinalIgnoreCase))
        {
            return Service(line, service, set.Value);
        }

        return Known(line, set) ?? Unknown(line);
    }

    private static TranslatedLine Same(TextLine line, TweakDefinition tweak) => tweak.RetiredBecause is { } reason
        ? new TranslatedLine(line, TextVerdict.Harmful, reason)
        : new TranslatedLine(line, TextVerdict.Offered, $"{tweak.Benefit} {(tweak.HasCaution ? tweak.Caution : tweak.Drawbacks)}".Trim(), tweak);

    private static TranslatedLine? Known(TextLine line, SetValue set)
    {
        foreach (var known in Values)
        {
            if (known.Name.Equals(set.Name, StringComparison.OrdinalIgnoreCase)
                && (known.Key is null || set.Key.Contains(known.Key, StringComparison.OrdinalIgnoreCase))
                && (known.Value is null || known.Value == RegistryValueFormat.Format(set.Value)))
            {
                return new TranslatedLine(line, known.Verdict, known.Text);
            }
        }

        return null;
    }

    private static TranslatedLine Service(TextLine line, string service, object? start)
    {
        if (start is not 4)
        {
            return new TranslatedLine(line, TextVerdict.Unknown, $"Changes how the service {service} starts, without switching it off.");
        }

        return Services.TryGetValue(service, out var known) ? new TranslatedLine(line, known.Verdict, known.Text)
            : new TranslatedLine(line, TextVerdict.Unknown, $"Switches the service {service} off. avgstef does not know what stops working then.");
    }

    private static TranslatedLine Delete(TextLine line, DeleteValue delete)
    {
        if (delete.Name is null)
        {
            return new TranslatedLine(line, delete.Key.Split('\\').Length <= 3 ? TextVerdict.Harmful : TextVerdict.Unknown, "Deletes a whole branch of the registry with everything in it. A registry file cannot bring it back.");
        }

        return delete.Hive is { } hive && Find(hive, delete.Key, delete.Name).Any(f => f.Change.WindowsDefault is "not set")
            ? new TranslatedLine(line, TextVerdict.Default, "Removes a setting, so Windows uses its own value again.")
            : new TranslatedLine(line, TextVerdict.Unknown, "Deletes a value. avgstef does not know what Windows does without it.");
    }

    private static TranslatedLine Boot(TextLine line, SetBoot boot)
    {
        var tweak = TweakCatalog.All.FirstOrDefault(t => t.SystemActions.Any(a => a.Kind == SystemActionKind.BootSetting
            && string.Equals(a.Target, boot.Target, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Value, boot.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase)));
        if (tweak is not null)
        {
            return Same(line, tweak);
        }

        return boot.Value is null ? new TranslatedLine(line, TextVerdict.Default, "Removes a start setting, so Windows uses its own value again.")
            : BootSettings.TryGetValue(boot.Target, out var known) ? new TranslatedLine(line, known.Verdict, known.Text)
            : new TranslatedLine(line, TextVerdict.Unknown, "Changes how Windows starts. A wrong value can keep it from starting.");
    }

    private static TranslatedLine Command(TextLine line, RunCommand command)
    {
        var text = $"{command.Program} {command.Arguments}".Trim();
        try
        {
            foreach (var (pattern, verdict, explanation) in Programs)
            {
                if (pattern.IsMatch(text))
                {
                    return new TranslatedLine(line, verdict, explanation);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return new TranslatedLine(line, TextVerdict.Unknown, "This line is too long to be read. Be careful with it.");
        }

        return Unknown(line);
    }

    private static IEnumerable<(TweakDefinition Tweak, RegistryChange Change)> Find(RegistryHive hive, string key, string name)
    {
        var parts = key.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return TweakCatalog.All.SelectMany(t => t.Changes, (tweak, change) => (tweak, change)).Where(p => p.change.Hive == hive
            && string.Equals(p.change.ValueName, name, StringComparison.OrdinalIgnoreCase)
            && p.change.KeyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries) is var pattern
            && pattern.Length == parts.Length
            && pattern.Zip(parts).All(z => z.First == "*" || string.Equals(z.First, z.Second, StringComparison.OrdinalIgnoreCase)));
    }

    private static string? ServiceOf(string key)
    {
        const string root = @"SYSTEM\CurrentControlSet\Services\";
        return key.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !key[root.Length..].Contains('\\') ? key[root.Length..] : null;
    }

    /// <summary>One sentence about the whole text. The worst comes first.</summary>
    public static string Summary(IReadOnlyList<TranslatedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int Count(TextVerdict verdict) => lines.Count(l => l.Verdict == verdict);
        var parts = new List<string>();
        void Add(int count, string one, string many)
        {
            if (count > 0)
            {
                parts.Add($"{Amount.Of(count, "line")} {(count == 1 ? one : many)}");
            }
        }

        Add(Count(TextVerdict.Harmful), "does harm", "do harm");
        Add(Count(TextVerdict.Unknown), "avgstef does not know", "avgstef does not know");
        Add(Count(TextVerdict.Placebo) + Count(TextVerdict.Default), "does nothing", "do nothing");
        Add(Count(TextVerdict.Taste), "is not about speed", "are not about speed");
        Add(Count(TextVerdict.Offered), "avgstef can do with an undo", "avgstef can do with an undo");
        return parts.Count == 0 ? "Nothing in this text changes the PC." : string.Join(", ", parts) + ".";
    }

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
}

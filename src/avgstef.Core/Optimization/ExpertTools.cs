namespace avgstef.Core.Optimization;

/// <summary>A one-time expert action (it has no on/off state to show), such as flushing DNS or resetting Winsock.</summary>
/// <param name="Caution">Shown next to the action and in the confirmation; empty for harmless actions.</param>
/// <param name="UndoHint">How to reverse the action, when it can be reversed.</param>
public sealed record ExpertTool(
    string Id,
    string Name,
    string Category,
    string Description,
    string Caution,
    string ButtonText,
    bool RequiresAdministrator,
    bool IsDestructive,
    string? UndoHint = null)
{
    public bool HasCaution => Caution.Length > 0;
}

public interface IExpertToolRunner
{
    IReadOnlyList<ExpertTool> Tools { get; }

    Task<TweakResult> RunAsync(string toolId, CancellationToken cancellationToken = default);
}

/// <summary>The one-time expert actions imported from tweak scripts, each with a plain-language caution.</summary>
public static class ExpertToolCatalog
{
    public static IReadOnlyList<ExpertTool> All { get; } =
    [
        new("net.flush-dns", "Flush the DNS cache", "Network",
            "Clears cached website addresses (ipconfig /flushdns). Fixes sites that moved or stopped loading after a network change.",
            string.Empty, "Flush", RequiresAdministrator: false, IsDestructive: false),

        new("net.reset-winsock", "Reset Winsock", "Network",
            "Resets Windows' network socket catalog to defaults (netsh winsock reset). Fixes broken connections caused by old VPN or proxy software.",
            "Removes network layers that VPN, proxy or security software added; reinstall that software if it stops working. Needs a restart.",
            "Reset", RequiresAdministrator: true, IsDestructive: true),

        new("power.restore-default-plans", "Restore default power plans", "Power",
            "Brings back Windows' stock power plans with their default settings (powercfg -restoredefaultschemes).",
            "Custom power plans, including ones from avgstef or your PC maker, are removed and every plan setting goes back to default.",
            "Restore", RequiresAdministrator: true, IsDestructive: true),

        new("power.remove-stock-plans", "Remove the stock power plans", "Power",
            "Deletes Windows' Power saver, Balanced and High performance plans so only your own plan is listed. The active plan is always kept.",
            "Windows features and some laptops expect the Balanced plan. Undo with “Restore default power plans”.",
            "Remove", RequiresAdministrator: true, IsDestructive: true,
            UndoHint: "Restore default power plans"),

        new("ifeo.clear", "Clear app execution options", "Security",
            "Deletes every per-app entry under Image File Execution Options, including debugger redirects and per-app exploit mitigations. A .reg backup is saved first.",
            "Removes per-app exploit protection that Windows and security software set. Malware sometimes uses these keys, but so does your antivirus.",
            "Clear", RequiresAdministrator: true, IsDestructive: true,
            UndoHint: "Restore app execution options"),

        new("ifeo.restore", "Restore app execution options", "Security",
            "Imports the newest backup made by “Clear app execution options”.",
            string.Empty, "Restore", RequiresAdministrator: true, IsDestructive: false),

        new("edge.uninstall", "Uninstall Microsoft Edge", "Apps",
            "Runs Microsoft's own Edge uninstaller. The WebView2 runtime that many apps need stays installed.",
            "Links and some Windows features (Widgets, help pages) open in Edge by default; set another default browser first. Outside the EEA, Microsoft may block removal.",
            "Uninstall", RequiresAdministrator: true, IsDestructive: true,
            UndoHint: "Reinstall Microsoft Edge"),

        new("edge.reinstall", "Reinstall Microsoft Edge", "Apps",
            "Opens Microsoft's official Edge download page.",
            string.Empty, "Open download page", RequiresAdministrator: false, IsDestructive: false),
    ];
}

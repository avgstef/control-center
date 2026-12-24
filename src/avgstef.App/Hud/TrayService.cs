using avgstef.App.Services;
using System.Drawing;
using System.IO;
using avgstef.Modules.Gaming;
using Forms = System.Windows.Forms;

namespace avgstef.App.Hud;

/// <summary>The avgstef icon in the notification area: open the window, switch the overlay, or exit.</summary>
public sealed class TrayService : IDisposable
{
    private readonly HudConfigStore _config;
    private readonly OverlayService _overlay;
    private Forms.NotifyIcon? _icon;
    private bool _explained;

    private readonly PerformanceService _performance;
    private readonly PerformanceConfigStore _profiles;
    private readonly CleanMatchService _clean;

    public TrayService(HudConfigStore config, OverlayService overlay, PerformanceService performance, PerformanceConfigStore profiles, CleanMatchService clean)
    {
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _clean = clean ?? throw new ArgumentNullException(nameof(clean));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? ExitRequested;

    public void Start()
    {
        var overlay = new Forms.ToolStripMenuItem("Overlay (Alt+O)", null, (_, _) => _overlay.Toggle());
        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        menu.Items.Add("Open avgstef", null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        var profiles = new Forms.ToolStripMenuItem("Performance profile");
        var clean = new Forms.ToolStripMenuItem("Clean match", null, (_, _) => _clean.Toggle());
        menu.Items.Add(overlay);
        menu.Items.Add(profiles);
        menu.Items.Add(clean);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        menu.Opening += (_, _) =>
        {
            overlay.Checked = _config.Current.Overlay.Enabled;
            clean.Checked = _clean.IsOn;
            profiles.DropDownItems.Clear();
            foreach (var profile in _profiles.Current.Profiles)
            {
                profiles.DropDownItems.Add(new Forms.ToolStripMenuItem(profile.Name, null, (_, _) => _performance.Choose(profile.Id)) { Checked = profile.Id == _performance.Profile.Id });
            }
        };
        _icon = new Forms.NotifyIcon { Text = AppInfo.ProductName, Icon = LoadIcon(), ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    /// <summary>Says once per run where the window went.</summary>
    public void ExplainHiding()
    {
        if (!_explained && _icon is not null)
        {
            _explained = true;
            _icon.ShowBalloonTip(5000, "avgstef is still running", "Your overlay and widgets stay on. Click the icon to open avgstef, or right-click it to exit.", Forms.ToolTipIcon.None);
        }
    }

    public void Dispose()
    {
        if (_icon is not null)
        {
            _icon.Visible = false;
            _icon.ContextMenuStrip?.Dispose();
            _icon.Dispose();
            _icon = null;
        }
    }

    private static Icon LoadIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } path && Icon.ExtractAssociatedIcon(path) is { } icon)
            {
                return icon;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }

        return SystemIcons.Application;
    }
}

using System.Drawing;
using Breeze.Models;
using Breeze.Services;

namespace Breeze.UI;

public sealed class TrayAppContext : ApplicationContext
{
    private readonly BreezeController _controller;
    private readonly NotifyIcon _trayIcon;
    private readonly PopoverForm _popover;
    private readonly DashboardForm _dashboard;
    private readonly Icon _iconActive;
    private readonly Icon _iconInactive;
    private readonly ToolStripMenuItem _powerMenuItem;
    private readonly ToolStripMenuItem _startupMenuItem;
    private readonly SynchronizationContext _uiSync;
    private bool _authDialogOpen;

    public TrayAppContext(bool startMinimized)
    {
        _uiSync = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _controller = new BreezeController();

        _iconActive = TrayIconFactory.CreateBreezeIcon(active: true);
        _iconInactive = TrayIconFactory.CreateBreezeIcon(active: false);

        _popover = new PopoverForm(_controller);
        _dashboard = new DashboardForm(_controller, _iconActive);

        // Pre-warm popover handle so first tray click is instantaneous
        _ = _popover.Handle;

        _powerMenuItem = new ToolStripMenuItem("Matikan AC", null, async (_, _) => await _controller.TogglePowerQuickAsync());
        _startupMenuItem = new ToolStripMenuItem("Jalankan saat Windows dimulai", null, (_, _) => ToggleStartup())
        {
            Checked = _controller.CurrentSettings.LaunchAtStartup
        };

        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false
        };
        menu.Items.Add("Buka Kontrol Cepat", null, (_, _) => ShowPopoverFromTray());
        menu.Items.Add("Buka Dashboard Suhu & Energi", null, (_, _) => OpenDashboard());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_powerMenuItem);
        menu.Items.Add("Refresh Status", null, async (_, _) => await _controller.RefreshStatusAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupMenuItem);
        menu.Items.Add("Keluar dari Breeze", null, (_, _) => QuitApp());

        _trayIcon = new NotifyIcon
        {
            Icon = _iconActive,
            Text = "Breeze · Panasonic CS-HU10CKJ",
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_popover.Visible)
                {
                    _popover.HidePopover();
                }
                else if (!_popover.WasJustHidden)
                {
                    ShowPopoverFromTray();
                }
            }
        };

        _trayIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _popover.HidePopover();
                OpenDashboard();
            }
        };

        _controller.StateBroadcast += OnStateBroadcast;
        _controller.HistoryBroadcast += OnHistoryBroadcast;
        _controller.RequestOpenDashboard += () => _uiSync.Post(_ => OpenDashboard(), null);
        _controller.RequestOpenAuthLogin += () => _uiSync.Post(_ => OpenAuthLogin(), null);
        _controller.RequestQuitApp += () => _uiSync.Post(_ => QuitApp(), null);
        _controller.RequestToast += (msg, kind) => _uiSync.Post(_ => BroadcastToast(msg, kind), null);

        UpdateTrayMetadata(_controller.CurrentStatus);

        if (!startMinimized)
        {
            var initialPos = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            _popover.ShowAtCursor(new Point(initialPos.Right - 40, initialPos.Bottom));
        }
    }

    private void ShowPopoverFromTray()
    {
        _popover.ShowAtCursor(Cursor.Position);
    }

    private void OpenDashboard()
    {
        _popover.HidePopover();
        _dashboard.ShowAndFocus();
    }

    private async void OpenAuthLogin()
    {
        if (_authDialogOpen) return;
        _authDialogOpen = true;
        _popover.SuppressAutoHide = true;

        try
        {
            var (authUrl, verifier) = _controller.StartBrowserLogin();
            using var loginForm = new AuthLoginForm(authUrl, _iconActive);
            var res = loginForm.ShowDialog();
            if (res == DialogResult.OK && !string.IsNullOrWhiteSpace(loginForm.CapturedRedirectUrl))
            {
                BroadcastToast("Menghubungkan ke Panasonic Comfort Cloud...", "info");
                await _controller.CompleteBrowserLoginAsync(loginForm.CapturedRedirectUrl, verifier);
            }
        }
        catch (Exception ex)
        {
            BroadcastToast($"Login gagal: {ex.Message}", "error");
        }
        finally
        {
            _popover.SuppressAutoHide = false;
            _authDialogOpen = false;
        }
    }

    private void ToggleStartup()
    {
        var next = !_startupMenuItem.Checked;
        _startupMenuItem.Checked = next;
        Native.Win32Helper.SetLaunchAtStartup(next);
        _controller.CurrentSettings.LaunchAtStartup = next;
    }

    private void OnStateBroadcast(AppStateEnvelope envelope)
    {
        _uiSync.Post(_ =>
        {
            UpdateTrayMetadata(envelope.Status);
            _popover.PushEvent("state", envelope);
            _dashboard.PushEvent("state", envelope);
        }, null);
    }

    private void OnHistoryBroadcast(HistoryResponseModel history)
    {
        _uiSync.Post(_ => _dashboard.PushEvent("history", history), null);
    }

    private void BroadcastToast(string message, string kind)
    {
        var payload = new { message, kind };
        _popover.PushEvent("toast", payload);
        _dashboard.PushEvent("toast", payload);
    }

    private void UpdateTrayMetadata(AcStatusModel st)
    {
        _trayIcon.Icon = st.Power ? _iconActive : _iconInactive;
        _powerMenuItem.Text = st.Power ? "Matikan AC" : "Nyalakan AC";
        _startupMenuItem.Checked = _controller.CurrentSettings.LaunchAtStartup;

        var stateText = st.Power ? $"{st.TargetTemp:0.#}°C · {st.Mode}" : "AC Mati";
        var tooltip = $"Breeze · {st.DeviceModel} ({stateText})";
        _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    private void QuitApp()
    {
        _trayIcon.Visible = false;
        _dashboard.ForceClose();
        _popover.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _popover.Dispose();
            _dashboard.Dispose();
            _controller.Dispose();
            _iconActive.Dispose();
            _iconInactive.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(10, 11, 10);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(255, 255, 255);
        public override Color MenuBorder => Color.FromArgb(199, 212, 196);
        public override Color MenuItemBorder => Color.FromArgb(25, 231, 110);
        public override Color MenuItemSelected => Color.FromArgb(236, 246, 234);
        public override Color SeparatorDark => Color.FromArgb(227, 234, 225);
        public override Color SeparatorLight => Color.FromArgb(227, 234, 225);
    }
}

using System.Drawing;
using System.Text.Json;
using Breeze.Native;
using Breeze.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Breeze.UI;

public sealed class PopoverForm : Form
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const int LogicalWidth = 392;
    private const int LogicalHeight = 674;

    private readonly BreezeController _controller;
    private readonly WebView2 _webView;
    private readonly System.Windows.Forms.Timer _animTimer;
    private bool _isWebReady;
    private bool _suppressAutoHide;
    private DateTime _lastHiddenAt = DateTime.MinValue;
    private int _targetY;
    private double _animProgress;
    private double _pendingZoomFactor = 1.0;

    public bool SuppressAutoHide
    {
        get => _suppressAutoHide;
        set => _suppressAutoHide = value;
    }

    public bool WasJustHidden => (DateTime.UtcNow - _lastHiddenAt).TotalMilliseconds < 260;

    public PopoverForm(BreezeController controller)
    {
        _controller = controller;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(255, 255, 255);
        ApplyDpiScaledSize(Cursor.Position);
        Opacity = 0;

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(255, 255, 255)
        };
        Controls.Add(_webView);

        _animTimer = new System.Windows.Forms.Timer { Interval = 12 };
        _animTimer.Tick += OnAnimTick;

        Load += async (_, _) =>
        {
            ApplyDpiScaledSize(Cursor.Position);
            Win32Helper.ApplyRoundedCorners(Handle, Color.FromArgb(199, 212, 196));
            await InitWebViewAsync();
        };

        DpiChanged += (_, _) => ApplyDpiScaledSize(Location);

        Deactivate += (_, _) =>
        {
            if (!_suppressAutoHide && Visible)
            {
                HidePopover();
            }
        };
    }

    private void ApplyDpiScaledSize(Point anchorPoint)
    {
        var screen = Screen.FromPoint(anchorPoint);
        var scale = Win32Helper.GetScaleForPoint(anchorPoint, DeviceDpi);
        int margin = (int)Math.Round(16 * scale);
        int maxH = Math.Max(420, screen.WorkingArea.Height - margin * 2);
        int maxW = Math.Max(320, screen.WorkingArea.Width - margin * 2);

        double desiredW = LogicalWidth * scale;
        double desiredH = LogicalHeight * scale;
        double fitRatio = Math.Min(1.0, Math.Min(maxW / desiredW, maxH / desiredH));

        int finalW = (int)Math.Round(desiredW * fitRatio);
        int finalH = (int)Math.Round(desiredH * fitRatio);

        if (ClientSize.Width != finalW || ClientSize.Height != finalH)
        {
            ClientSize = new Size(finalW, finalH);
        }

        _pendingZoomFactor = Math.Clamp(fitRatio, 0.72, 1.0);
        if (_webView is not null && _webView.CoreWebView2 is not null && !IsDisposed)
        {
            _webView.ZoomFactor = _pendingZoomFactor;
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle = Win32Helper.AddToolWindowStyle(cp.ExStyle);
            return cp;
        }
    }

    public void ShowAtCursor(Point cursorPos)
    {
        ApplyDpiScaledSize(cursorPos);
        var pos = Win32Helper.CalculateTrayPopoverPosition(Size, cursorPos);
        _targetY = pos.Y;
        Location = new Point(pos.X, pos.Y + 14);
        Opacity = 0;
        _animProgress = 0;

        Show();
        ApplyDpiScaledSize(cursorPos);
        Win32Helper.ApplyRoundedCorners(Handle, Color.FromArgb(199, 212, 196));
        Win32Helper.BringToFrontForce(Handle);
        Activate();

        _animTimer.Start();
        if (_isWebReady)
        {
            PushEvent("popoverShown", new { });
        }
    }

    public void HidePopover()
    {
        _animTimer.Stop();
        _lastHiddenAt = DateTime.UtcNow;
        Hide();
    }

    public void PushEvent(string type, object data)
    {
        if (!_isWebReady || _webView.CoreWebView2 is null || IsDisposed) return;

        void Send()
        {
            if (IsDisposed || _webView.CoreWebView2 is null) return;
            var json = JsonSerializer.Serialize(new { type, data }, JsonOpts);
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }

        if (InvokeRequired) BeginInvoke(Send);
        else Send();
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        _animProgress = Math.Min(1.0, _animProgress + 0.14);
        // Smooth cubic ease-out
        var eased = 1.0 - Math.Pow(1.0 - _animProgress, 3);
        Opacity = eased;
        Top = _targetY + (int)Math.Round(14 * (1.0 - eased));

        if (_animProgress >= 1.0)
        {
            _animTimer.Stop();
            Opacity = 1.0;
            Top = _targetY;
        }
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Breeze", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await _webView.EnsureCoreWebView2Async(env);
            _webView.ZoomFactor = _pendingZoomFactor;

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            core.SetVirtualHostNameToFolderMapping("breeze.local", wwwroot, CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += async (_, args) =>
            {
                var response = await _controller.HandleBridgeMessageAsync(args.WebMessageAsJson);
                if (!IsDisposed && _webView.CoreWebView2 is not null)
                {
                    BeginInvoke(() => _webView.CoreWebView2?.PostWebMessageAsJson(response));
                }
            };

            core.NavigationCompleted += (_, _) =>
            {
                _isWebReady = true;
                PushEvent("state", _controller.GetEnvelope());
            };

            core.Navigate("https://breeze.local/popover.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Microsoft Edge WebView2 Runtime diperlukan untuk menjalankan Breeze.\n\nDetail: {ex.Message}",
                "Breeze",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Dispose();
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}

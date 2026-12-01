using System.Drawing;
using System.Text.Json;
using Breeze.Native;
using Breeze.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Breeze.UI;

public sealed class DashboardForm : Form
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly BreezeController _controller;
    private readonly WebView2 _webView;
    private bool _isWebReady;
    private bool _allowRealClose;

    public DashboardForm(BreezeController controller, Icon appIcon)
    {
        _controller = controller;

        Text = "Breeze · Suhu & Energi";
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        var scale = Win32Helper.GetScaleForPoint(Cursor.Position, DeviceDpi);
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = new Size(
            Math.Min((int)Math.Round(860 * scale), workArea.Width - 40),
            Math.Min((int)Math.Round(580 * scale), workArea.Height - 40));
        ClientSize = new Size(
            Math.Min((int)Math.Round(1140 * scale), (int)(workArea.Width * 0.92)),
            Math.Min((int)Math.Round(780 * scale), (int)(workArea.Height * 0.90)));
        BackColor = Color.FromArgb(245, 248, 244);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(245, 248, 244)
        };
        Controls.Add(_webView);

        Load += async (_, _) =>
        {
            await InitWebViewAsync();
        };

        FormClosing += (_, e) =>
        {
            if (!_allowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                // Keep Breeze running cleanly in the System Tray
                e.Cancel = true;
                Hide();
            }
        };
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        Close();
    }

    public void ShowAndFocus()
    {
        if (!Visible)
        {
            Show();
        }
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        BringToFront();
        Activate();
        if (_isWebReady)
        {
            PushEvent("state", _controller.GetEnvelope());
        }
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

    private async Task InitWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Breeze", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = true;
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

            core.Navigate("https://breeze.local/dashboard.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Gagal memuat Dashboard Breeze.\n\nDetail: {ex.Message}",
                "Breeze",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}

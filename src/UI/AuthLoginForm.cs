using System.Drawing;
using Breeze.Native;
using Breeze.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Breeze.UI;

/// <summary>
/// Opens Panasonic's official hosted Auth0 login page inside a clean native WebView2 window
/// and intercepts the <c>panasonic-iot-cfc://</c> OAuth2 PKCE redirect automatically.
/// Supports password, 2FA/MFA, Guardian, and social login without fragile HTML scraping.
/// </summary>
public sealed class AuthLoginForm : Form
{
    private readonly string _authorizationUrl;
    private readonly WebView2 _webView;

    public string? CapturedRedirectUrl { get; private set; }

    public AuthLoginForm(string authorizationUrl, Icon appIcon)
    {
        _authorizationUrl = authorizationUrl;

        Text = "Login Panasonic ID · Breeze";
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        var scale = Win32Helper.GetScaleForPoint(Cursor.Position, DeviceDpi);
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(
            Math.Min((int)Math.Round(460 * scale), workArea.Width - 40),
            Math.Min((int)Math.Round(680 * scale), (int)(workArea.Height * 0.90)));
        MinimumSize = new Size(
            Math.Min((int)Math.Round(400 * scale), workArea.Width - 40),
            Math.Min((int)Math.Round(520 * scale), workArea.Height - 40));
        BackColor = Color.FromArgb(11, 19, 27);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(11, 19, 27)
        };
        Controls.Add(_webView);

        Load += async (_, _) =>
        {
            Win32Helper.ApplyDarkTitleBar(Handle);
            await InitAuthWebViewAsync();
        };
    }

    private async Task InitAuthWebViewAsync()
    {
        var userDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Breeze", "WebView2Auth");
        var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
        await _webView.EnsureCoreWebView2Async(env);

        var core = _webView.CoreWebView2;
        core.Settings.UserAgent = "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36";
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;

        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith(PanasonicCloudClient.RedirectUri, StringComparison.OrdinalIgnoreCase) ||
                e.Uri.StartsWith("panasonic-iot-cfc://", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                CapturedRedirectUrl = e.Uri;
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        core.Navigate(_authorizationUrl);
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

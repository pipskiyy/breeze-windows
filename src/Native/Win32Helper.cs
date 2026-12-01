using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Breeze.Native;

internal static class Win32Helper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;

    private const int DWMWCP_ROUND = 2;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    public static double GetScaleForWindow(IntPtr handle, double fallbackDpi = 96.0)
    {
        try
        {
            if (handle != IntPtr.Zero)
            {
                var dpi = GetDpiForWindow(handle);
                if (dpi >= 72 && dpi <= 480) return dpi / 96.0;
            }
        }
        catch { }
        return Math.Max(1.0, fallbackDpi / 96.0);
    }

    public static double GetScaleForPoint(Point pt, double fallbackDpi = 96.0)
    {
        try
        {
            var hMon = MonitorFromPoint(new POINT { X = pt.X, Y = pt.Y }, MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX >= 72 && dpiX <= 480)
            {
                return dpiX / 96.0;
            }
        }
        catch { }
        return Math.Max(1.0, fallbackDpi / 96.0);
    }

    public static void ApplyDarkTitleBar(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        try
        {
            int useDark = 1;
            _ = DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch
        {
            // Older Windows 10 builds may ignore this attribute safely.
        }
    }

    public static void ApplyRoundedCorners(IntPtr handle, Color? borderColor = null)
    {
        if (handle == IntPtr.Zero) return;
        try
        {
            int cornerPref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            if (borderColor.HasValue)
            {
                var c = borderColor.Value;
                int colorRef = c.R | (c.G << 8) | (c.B << 16);
                _ = DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
            }
        }
        catch
        {
            // Fallback gracefully on Windows 10.
        }
    }

    public static void BringToFrontForce(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            _ = SetForegroundWindow(handle);
        }
    }

    public static int AddToolWindowStyle(int exStyle) => exStyle | WS_EX_TOOLWINDOW;

    private static int SafeClamp(int value, int min, int max) => max < min ? min : Math.Clamp(value, min, max);

    /// <summary>
    /// Computes the optimal position for the tray popover anchored cleanly above
    /// the Windows taskbar (or beside it if taskbar is docked top/left/right).
    /// </summary>
    public static Point CalculateTrayPopoverPosition(Size popoverSize, Point cursorPosition)
    {
        var screen = Screen.FromPoint(cursorPosition);
        var workArea = screen.WorkingArea;
        var bounds = screen.Bounds;
        var scale = GetScaleForPoint(cursorPosition);
        int margin = (int)Math.Round(12 * scale);

        // Detect taskbar edge by comparing WorkingArea against full Bounds.
        bool taskbarBottom = workArea.Bottom < bounds.Bottom;
        bool taskbarTop = workArea.Top > bounds.Top;
        bool taskbarLeft = workArea.Left > bounds.Left;
        bool taskbarRight = workArea.Right < bounds.Right;

        int x;
        int y;

        if (taskbarTop)
        {
            x = SafeClamp(cursorPosition.X - popoverSize.Width / 2, workArea.Left + margin, workArea.Right - popoverSize.Width - margin);
            y = workArea.Top + margin;
        }
        else if (taskbarLeft)
        {
            x = workArea.Left + margin;
            y = SafeClamp(cursorPosition.Y - popoverSize.Height / 2, workArea.Top + margin, workArea.Bottom - popoverSize.Height - margin);
        }
        else if (taskbarRight)
        {
            x = workArea.Right - popoverSize.Width - margin;
            y = SafeClamp(cursorPosition.Y - popoverSize.Height / 2, workArea.Top + margin, workArea.Bottom - popoverSize.Height - margin);
        }
        else
        {
            // Standard bottom taskbar (or auto-hidden taskbar).
            // Anchor near the tray icon, clamped cleanly inside the work area.
            int preferredX = taskbarBottom
                ? cursorPosition.X - popoverSize.Width / 2
                : workArea.Right - popoverSize.Width - margin;
            x = SafeClamp(preferredX, workArea.Left + margin, workArea.Right - popoverSize.Width - margin);
            y = Math.Max(workArea.Top + margin, workArea.Bottom - popoverSize.Height - margin);
        }

        return new Point(x, y);
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunValueName = "BreezePanasonicAC";

    public static bool IsLaunchAtStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppRunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetLaunchAtStartup(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppRunValueName, $"\"{exePath}\" --tray");
                }
            }
            else
            {
                key.DeleteValue(AppRunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission errors cleanly.
        }
    }
}

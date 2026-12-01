using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Breeze.UI;

internal static class TrayIconFactory
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>
    /// Renders a crisp anti-aliased Breeze wind-wave icon for the Windows System Tray and window chrome.
    /// </summary>
    public static Icon CreateBreezeIcon(bool active)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        var primary = active ? Color.FromArgb(25, 231, 110) : Color.FromArgb(123, 133, 120);
        var accent = active ? Color.FromArgb(0, 151, 53) : Color.FromArgb(162, 174, 157);

        using var penPrimary = new Pen(primary, 2.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        using var penAccent = new Pen(accent, 2.4f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        // Top wind curl
        using (var path1 = new GraphicsPath())
        {
            path1.AddLine(4, 11, 20, 11);
            path1.AddArc(16, 4.5f, 6.5f, 6.5f, 90, -250);
            g.DrawPath(penPrimary, path1);
        }

        // Middle long breeze stream
        using (var path2 = new GraphicsPath())
        {
            path2.AddLine(3, 17, 24, 17);
            path2.AddArc(20.5f, 11.5f, 5.5f, 5.5f, 90, -230);
            g.DrawPath(penAccent, path2);
        }

        // Bottom curl
        using (var path3 = new GraphicsPath())
        {
            path3.AddLine(6, 22.5f, 19, 22.5f);
            path3.AddArc(15.5f, 22.5f, 5.5f, 5.5f, 270, 230);
            g.DrawPath(penPrimary, path3);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            _ = DestroyIcon(hIcon);
        }
    }
}

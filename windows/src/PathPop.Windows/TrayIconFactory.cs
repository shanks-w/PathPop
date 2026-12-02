using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PathPop.Windows;

/// <summary>
/// Generates a clean, high-DPI tray icon at runtime (folder + magnifier badge).
/// </summary>
internal static class TrayIconFactory
{
    public static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Folder tab & body
            using var folderBrush = new SolidBrush(Color.FromArgb(255, 245, 190, 65));
            using var folderPen = new Pen(Color.FromArgb(255, 196, 136, 20), 1.5f);
            using var tabPath = CreateRoundedRect(new RectangleF(3, 6, 11, 6), 2.5f);
            using var bodyPath = CreateRoundedRect(new RectangleF(3, 9, 22, 16), 3f);

            g.FillPath(folderBrush, tabPath);
            g.DrawPath(folderPen, tabPath);
            g.FillPath(folderBrush, bodyPath);
            g.DrawPath(folderPen, bodyPath);

            // Magnifier badge
            using var lensBg = new SolidBrush(Color.FromArgb(255, 32, 118, 224));
            using var lensRing = new Pen(Color.White, 2f);
            using var handlePen = new Pen(Color.FromArgb(255, 22, 84, 170), 2.6f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };

            g.DrawLine(handlePen, 24.5f, 24.5f, 29f, 29f);
            g.FillEllipse(lensBg, 15, 15, 12, 12);
            g.DrawEllipse(lensRing, 15.5f, 15.5f, 11, 11);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);
}

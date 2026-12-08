using System.Drawing;
using System.Drawing.Drawing2D;

namespace WorldDesk.Assets;

/// <summary>
/// Generates the WorldDesk globe icon at runtime.
/// No .ico file needed; GDI+ draws it.
/// </summary>
public static class AppIcon
{

    /// <summary>
    /// Returns a 32×32 globe icon: blue circle, white lat/long grid.
    /// Caller owns the returned Icon and must dispose it.
    /// </summary>
    public static Icon Create()
    {
        const int S = 32;
        using var bmp = new Bitmap(S, S);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode   = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Background: ocean blue circle.
            using var bg = new SolidBrush(Color.FromArgb(28, 108, 172));
            g.FillEllipse(bg, 1, 1, S - 2, S - 2);

            using var pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1.3f);

            // Outer rim.
            g.DrawEllipse(pen, 1, 1, S - 2, S - 2);

            // Equator (horizontal mid line).
            g.DrawLine(pen, 2, S / 2, S - 2, S / 2);

            // Prime meridian (vertical mid line).
            g.DrawLine(pen, S / 2, 2, S / 2, S - 2);

            // Upper latitude ellipse.
            g.DrawArc(pen, 4, 5, S - 8, S / 2 - 2, 0, 180);

            // Lower latitude ellipse.
            g.DrawArc(pen, 4, S / 2 + 2, S - 8, S / 2 - 4, 180, 180);
        }

        // Return directly from the handle without cloning or destroying.
        // Icon.FromHandle does not take ownership, so the HICON stays valid
        // for the app's lifetime (acceptable one-HICON leak for a tray icon).
        return Icon.FromHandle(bmp.GetHicon());
    }
}

using System.Drawing;
using System.Drawing.Drawing2D;

namespace WorldDesk.Assets;

/// <summary>
/// Generates the WorldDesk logo icon at runtime using GDI+.
/// Matches Branding/logo-icon.svg: dark rounded-rect tile,
/// indigo radial-gradient sphere, lat/lon grid, specular highlight.
/// </summary>
public static class AppIcon
{
    /// <summary>
    /// Returns a 32×32 icon for the tray and window title bar.
    /// Caller owns the Icon and must dispose it.
    /// </summary>
    public static Icon Create() => Icon.FromHandle(CreateBitmap(32).GetHicon());

    /// <summary>Renders the icon square at any size as a Bitmap.</summary>
    public static Bitmap CreateBitmap(int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        DrawIcon(g, size, size);
        return bmp;
    }

    // ── drawing ─────────────────────────────────────────────────────

    static void DrawIcon(Graphics g, int w, int h)
    {
        float sz  = Math.Min(w, h);
        float pad = sz * 0.06f;

        // Dark rounded-rect tile background
        float corner = sz * 0.20f;
        using (var bgPath   = RoundedRect(pad, pad, sz - pad * 2, sz - pad * 2, corner))
        using (var bgBrush  = new SolidBrush(Color.FromArgb(0x12, 0x12, 0x2a)))
            g.FillPath(bgBrush, bgPath);

        // Sphere, slightly inset from tile
        float spad = sz * 0.18f;
        float sr   = sz - spad * 2;
        DrawSphere(g, spad, spad, sr);
    }

    static void DrawSphere(Graphics g, float x, float y, float size)
    {
        float r  = size / 2f;
        float cx = x + r;
        float cy = y + r;

        // Base: deep indigo fill
        using (var b = new SolidBrush(Color.FromArgb(0x1e, 0x1b, 0x4b)))
            g.FillEllipse(b, x, y, size, size);

        // Radial gradient overlay: bright indigo at top-left → transparent at edge
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(x, y, size, size);
            using var pgb = new PathGradientBrush(path);
            pgb.CenterPoint    = new PointF(cx - r * 0.24f, cy - r * 0.36f);
            pgb.CenterColor    = Color.FromArgb(215, 0x81, 0x8c, 0xf8);
            pgb.SurroundColors = new[] { Color.FromArgb(0, 0x1e, 0x1b, 0x4b) };
            g.FillPath(pgb, path);
        }

        // Grid lines — clipped to sphere
        using (var clipPath = new GraphicsPath())
        {
            clipPath.AddEllipse(x, y, size, size);
            g.SetClip(clipPath);

            float gw = Math.Max(0.5f, size / 44f);
            using var gp = new Pen(Color.FromArgb(75, 0xa5, 0xb4, 0xfc), gw);

            // Latitude ellipses
            float ew1 = r * 0.60f;
            float ew2 = r * 1.20f;
            g.DrawEllipse(gp, x,  cy - ew1 / 2f, size, ew1);   // equator band
            g.DrawEllipse(gp, x,  cy - ew2 / 2f, size, ew2);   // mid-latitude band

            // Prime meridian + equatorial line
            g.DrawLine(gp, cx, y,  cx, y + size);
            g.DrawLine(gp, x,  cy, x + size, cy);

            // Longitude ellipses
            g.DrawEllipse(gp, cx - r * 0.50f, y, r,       size);
            g.DrawEllipse(gp, cx - r * 0.87f, y, r * 1.74f, size);

            g.ResetClip();
        }

        // Specular highlight (white ellipse, top-left)
        using (var specPath = new GraphicsPath())
        {
            specPath.AddEllipse(cx - r * 0.60f, cy - r * 0.65f, r * 0.88f, r * 0.58f);
            using var sb = new PathGradientBrush(specPath);
            sb.CenterColor    = Color.FromArgb(26, 255, 255, 255);
            sb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
            g.FillPath(sb, specPath);
        }
    }

    static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x,             y,             r * 2, r * 2, 180, 90);
        p.AddArc(x + w - r * 2, y,             r * 2, r * 2, 270, 90);
        p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2,   0, 90);
        p.AddArc(x,             y + h - r * 2, r * 2, r * 2,  90, 90);
        p.CloseFigure();
        return p;
    }
}

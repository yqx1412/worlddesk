using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// ── drawing helpers ──────────────────────────────────────────────────────────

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

static void DrawSphere(Graphics g, float x, float y, float size)
{
    float r  = size / 2f;
    float cx = x + r;
    float cy = y + r;

    // Base: deep indigo
    using (var b = new SolidBrush(Color.FromArgb(0x1e, 0x1b, 0x4b)))
        g.FillEllipse(b, x, y, size, size);

    // Radial gradient: bright indigo at top-left focus → transparent edge
    using (var path = new GraphicsPath())
    {
        path.AddEllipse(x, y, size, size);
        using var pgb = new PathGradientBrush(path);
        pgb.CenterPoint    = new PointF(cx - r * 0.24f, cy - r * 0.36f);
        pgb.CenterColor    = Color.FromArgb(215, 0x81, 0x8c, 0xf8);
        pgb.SurroundColors = new[] { Color.FromArgb(0, 0x1e, 0x1b, 0x4b) };
        g.FillPath(pgb, path);
    }

    // Grid lines (clipped to sphere)
    using (var clipPath = new GraphicsPath())
    {
        clipPath.AddEllipse(x, y, size, size);
        g.SetClip(clipPath);

        float gw = Math.Max(0.6f, size / 44f);
        using var gp = new Pen(Color.FromArgb(75, 0xa5, 0xb4, 0xfc), gw);

        float ew1 = r * 0.60f;
        float ew2 = r * 1.20f;
        g.DrawEllipse(gp, x, cy - ew1 / 2f, size, ew1);
        g.DrawEllipse(gp, x, cy - ew2 / 2f, size, ew2);
        g.DrawLine(gp, cx, y, cx, y + size);
        g.DrawLine(gp, x, cy, x + size, cy);
        g.DrawEllipse(gp, cx - r * 0.50f, y, r,         size);
        g.DrawEllipse(gp, cx - r * 0.87f, y, r * 1.74f, size);

        g.ResetClip();
    }

    // Specular highlight
    using (var specPath = new GraphicsPath())
    {
        specPath.AddEllipse(cx - r * 0.60f, cy - r * 0.65f, r * 0.88f, r * 0.58f);
        using var sb = new PathGradientBrush(specPath);
        sb.CenterColor    = Color.FromArgb(26, 255, 255, 255);
        sb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
        g.FillPath(sb, specPath);
    }
}

/// <summary>Square tile: dark rounded-rect background + sphere.</summary>
static void DrawIcon(Graphics g, int w, int h)
{
    g.SmoothingMode     = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;

    float sz  = Math.Min(w, h);
    float pad = sz * 0.06f;

    g.Clear(Color.Transparent);

    // Dark tile background
    float corner = sz * 0.20f;
    using (var bgPath  = RoundedRect(pad, pad, sz - pad * 2, sz - pad * 2, corner))
    using (var bgBrush = new SolidBrush(Color.FromArgb(0x12, 0x12, 0x2a)))
        g.FillPath(bgBrush, bgPath);

    float spad = sz * 0.18f;
    DrawSphere(g, spad, spad, sz - spad * 2);
}

/// <summary>Wide tile: sphere on left, stacked "World / Desk" wordmark on right.</summary>
static void DrawWide(Graphics g, int w, int h)
{
    g.SmoothingMode     = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

    // Dark background
    using (var bg = new SolidBrush(Color.FromArgb(0x09, 0x09, 0x1a)))
        g.FillRectangle(bg, 0, 0, w, h);

    // Sphere
    float sz = h * 0.62f;
    float sx = h * 0.18f;
    float sy = (h - sz) / 2f;
    DrawSphere(g, sx, sy, sz);

    // Stacked wordmark
    float tx   = sx + sz + h * 0.10f;
    float fSz  = h * 0.25f;
    using var fontW = new Font("Segoe UI", fSz, FontStyle.Bold, GraphicsUnit.Pixel);
    using var fontD = new Font("Segoe UI", fSz, FontStyle.Bold, GraphicsUnit.Pixel);
    using var white = new SolidBrush(Color.FromArgb(0xe2, 0xe8, 0xf0));
    using var indigo = new SolidBrush(Color.FromArgb(0x81, 0x8c, 0xf8));
    g.DrawString("World", fontW, white,  tx, h * 0.17f);
    g.DrawString("Desk",  fontD, indigo, tx, h * 0.53f);
}

/// <summary>Splash screen: centred sphere with desk line and wordmark below.</summary>
static void DrawSplash(Graphics g, int w, int h)
{
    g.SmoothingMode     = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

    using (var bg = new SolidBrush(Color.FromArgb(0x09, 0x09, 0x1a)))
        g.FillRectangle(bg, 0, 0, w, h);

    float cx  = w / 2f;
    float sz  = h * 0.56f;
    float sx  = cx - sz / 2f;
    float sy  = h * 0.06f;
    DrawSphere(g, sx, sy, sz);

    // Desk stem + line
    float stemTop = sy + sz;
    float deskY   = sy + sz + h * 0.06f;
    float deskHalf = w * 0.26f;
    using var deskPen = new Pen(Color.FromArgb(160, 0x63, 0x66, 0xf1), Math.Max(1.5f, h * 0.012f));
    deskPen.StartCap = LineCap.Round;
    deskPen.EndCap   = LineCap.Round;
    g.DrawLine(deskPen, cx, stemTop, cx, deskY);
    g.DrawLine(deskPen, cx - deskHalf, deskY, cx + deskHalf, deskY);

    // Wordmark
    float fSz = h * 0.11f;
    using var font = new Font("Segoe UI", fSz, FontStyle.Bold, GraphicsUnit.Pixel);
    using var brush = new SolidBrush(Color.FromArgb(0xc7, 0xd2, 0xfe));
    var sf = new StringFormat { Alignment = StringAlignment.Center };
    g.DrawString("WORLDDESK", font, brush, cx, deskY + h * 0.03f, sf);
}

// ── entry point ──────────────────────────────────────────────────────────────

string assets = Path.GetFullPath(
    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "Assets"));
Console.WriteLine($"Writing to: {assets}");

void Save(string name, int w, int h, Action<Graphics, int, int> draw)
{
    string path = Path.Combine(assets, name);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using var g   = Graphics.FromImage(bmp);
    draw(g, w, h);
    bmp.Save(path, ImageFormat.Png);
    Console.WriteLine($"  {w,4}×{h,-4} {name}");
}

// Square tiles
var squares = new (string name, int sz)[]
{
    ("Square44x44Logo.png",                   44),
    ("Square44x44Logo.scale-125.png",         55),
    ("Square44x44Logo.scale-150.png",         66),
    ("Square44x44Logo.scale-200.png",         88),
    ("Square44x44Logo.scale-400.png",        176),
    ("Square150x150Logo.png",                150),
    ("Square150x150Logo.scale-125.png",      188),
    ("Square150x150Logo.scale-150.png",      225),
    ("Square150x150Logo.scale-200.png",      300),
    ("Square150x150Logo.scale-400.png",      600),
    ("Square310x310Logo.png",                310),
    ("Square310x310Logo.scale-150.png",      465),
    ("Square310x310Logo.scale-200.png",      620),
    ("StoreLogo.png",                         50),
    ("StoreLogo.scale-125.png",               63),
    ("StoreLogo.scale-150.png",               75),
    ("StoreLogo.scale-200.png",              100),
};
foreach (var (name, sz) in squares)
    Save(name, sz, sz, DrawIcon);

// Wide tiles
var wides = new (string name, int w, int h)[]
{
    ("Wide310x150Logo.png",         310, 150),
    ("Wide310x150Logo.scale-125.png", 388, 188),
    ("Wide310x150Logo.scale-150.png", 465, 225),
    ("Wide310x150Logo.scale-200.png", 620, 300),
};
foreach (var (name, w, h) in wides)
    Save(name, w, h, DrawWide);

// Splash screens
Save("SplashScreen.png",           620, 300, DrawSplash);
Save("SplashScreen.scale-150.png", 930, 450, DrawSplash);

Console.WriteLine("Done.");

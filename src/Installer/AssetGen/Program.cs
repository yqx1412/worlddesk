using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static void DrawGlobe(Graphics g, int w, int h, bool padded = true)
{
    g.SmoothingMode     = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;

    float pad  = padded ? w * 0.08f : 0;
    float size = Math.Min(w, h) - pad * 2;
    float cx   = w / 2f;
    float cy   = h / 2f;
    float r    = size / 2f;

    using var bg = new SolidBrush(Color.FromArgb(13, 13, 20));
    g.FillRectangle(bg, 0, 0, w, h);

    using var fill = new LinearGradientBrush(
        new PointF(cx - r, cy - r), new PointF(cx + r, cy + r),
        Color.FromArgb(30, 50, 140), Color.FromArgb(10, 20, 80));
    g.FillEllipse(fill, cx - r, cy - r, size, size);

    int lines = 6;
    var gridColor = Color.FromArgb(100, 160, 220, 255);
    float gw = Math.Max(1f, size / 60f);
    for (int i = 1; i < lines; i++)
    {
        float yPos  = cy - r + size / lines * i;
        float halfW = (float)Math.Sqrt(Math.Max(0, r * r - (yPos - cy) * (yPos - cy)));
        using var arcPen = new Pen(Color.FromArgb(80, 160, 220, 255), gw);
        if (halfW > gw)
            g.DrawArc(arcPen, cx - halfW, yPos - gw / 2f, halfW * 2, gw, 0, 180);

        float xPos  = cx - r + size / lines * i;
        float halfH = (float)Math.Sqrt(Math.Max(0, r * r - (xPos - cx) * (xPos - cx)));
        if (halfH > gw)
            g.DrawArc(arcPen, xPos - gw / 2f, cy - halfH, gw, halfH * 2, 90, 180);
    }

    using var gridPen = new Pen(gridColor, gw);
    g.DrawEllipse(gridPen, cx - r, cy - r, size, size);
    if (size > 20)
        g.DrawEllipse(gridPen, cx - r, cy - size / 4f, size, size / 2f);

    using var rim = new Pen(Color.FromArgb(160, 120, 180, 255), Math.Max(1f, size / 28f));
    g.DrawEllipse(rim, cx - r, cy - r, size, size);
}

static void Save(string path, int w, int h, bool padded = true)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using var g   = Graphics.FromImage(bmp);
    DrawGlobe(g, w, h, padded);
    bmp.Save(path, ImageFormat.Png);
    Console.WriteLine($"  {w,4}x{h,-4} {Path.GetFileName(path)}");
}

string assets = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "Assets"));
Console.WriteLine($"Writing to: {assets}");

var specs = new (string name, int w, int h, bool pad)[]
{
    ("Square44x44Logo.png",                    44,  44, true),
    ("Square44x44Logo.scale-125.png",          55,  55, true),
    ("Square44x44Logo.scale-150.png",          66,  66, true),
    ("Square44x44Logo.scale-200.png",          88,  88, true),
    ("Square44x44Logo.scale-400.png",         176, 176, true),
    ("Square150x150Logo.png",                 150, 150, true),
    ("Square150x150Logo.scale-125.png",       188, 188, true),
    ("Square150x150Logo.scale-150.png",       225, 225, true),
    ("Square150x150Logo.scale-200.png",       300, 300, true),
    ("Square150x150Logo.scale-400.png",       600, 600, true),
    ("Wide310x150Logo.png",                   310, 150, false),
    ("Wide310x150Logo.scale-125.png",         388, 188, false),
    ("Wide310x150Logo.scale-150.png",         465, 225, false),
    ("Wide310x150Logo.scale-200.png",         620, 300, false),
    ("Square310x310Logo.png",                 310, 310, true),
    ("Square310x310Logo.scale-150.png",       465, 465, true),
    ("Square310x310Logo.scale-200.png",       620, 620, true),
    ("StoreLogo.png",                          50,  50, true),
    ("StoreLogo.scale-125.png",                63,  63, true),
    ("StoreLogo.scale-150.png",                75,  75, true),
    ("StoreLogo.scale-200.png",               100, 100, true),
    ("SplashScreen.png",                      620, 300, false),
    ("SplashScreen.scale-150.png",            930, 450, false),
};

foreach (var (name, w, h, pad) in specs)
    Save(Path.Combine(assets, name), w, h, pad);

Console.WriteLine("Done.");

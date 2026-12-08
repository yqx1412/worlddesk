// Run with: dotnet-script GenerateAssets.csx
// Or compile + run as a standalone C# program.
// Generates all required MSIX logo PNGs into ./Assets/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static void DrawGlobe(Graphics g, int w, int h, bool padded = true)
{
    g.SmoothingMode      = SmoothingMode.AntiAlias;
    g.InterpolationMode  = InterpolationMode.HighQualityBicubic;

    float pad  = padded ? w * 0.08f : 0;
    float size = Math.Min(w, h) - pad * 2;
    float cx   = w / 2f;
    float cy   = h / 2f;
    float r    = size / 2f;

    // Background
    using var bg = new SolidBrush(Color.FromArgb(13, 13, 20));
    g.FillRectangle(bg, 0, 0, w, h);

    // Globe fill
    using var fill = new LinearGradientBrush(
        new PointF(cx - r, cy - r), new PointF(cx + r, cy + r),
        Color.FromArgb(30, 50, 140), Color.FromArgb(10, 20, 80));
    g.FillEllipse(fill, cx - r, cy - r, size, size);

    // Grid lines
    using var gridPen = new Pen(Color.FromArgb(100, 160, 220, 255), Math.Max(1, size / 60f));
    int lines = 6;
    for (int i = 1; i < lines; i++)
    {
        // Latitudes
        float yPos   = cy - r + (size / lines * i);
        float halfW  = (float)Math.Sqrt(Math.Max(0, r * r - (yPos - cy) * (yPos - cy)));
        g.DrawArc(new Pen(Color.FromArgb(80, 160, 220, 255), gridPen.Width),
                  cx - halfW, yPos - gridPen.Width / 2, halfW * 2, gridPen.Width, 0, 180);

        // Longitudes (vertical arcs)
        float xPos   = cx - r + (size / lines * i);
        float halfH  = (float)Math.Sqrt(Math.Max(0, r * r - (xPos - cx) * (xPos - cx)));
        g.DrawArc(new Pen(Color.FromArgb(80, 160, 220, 255), gridPen.Width),
                  xPos - gridPen.Width / 2, cy - halfH, gridPen.Width, halfH * 2, 90, 180);
    }
    // Equator and prime meridian
    g.DrawEllipse(gridPen, cx - r, cy - r, size, size);
    g.DrawEllipse(gridPen, cx - r, cy, size, size / 2);    // equator (ellipse)

    // Rim highlight
    using var rim = new Pen(Color.FromArgb(140, 100, 160, 255), Math.Max(1, size / 30f));
    g.DrawEllipse(rim, cx - r, cy - r, size, size);
}

static void Save(string path, int w, int h, bool padded = true)
{
    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using var g   = Graphics.FromImage(bmp);
    DrawGlobe(g, w, h, padded);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    bmp.Save(path, ImageFormat.Png);
    Console.WriteLine($"  {path} ({w}x{h})");
}

string assets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");

Console.WriteLine("Generating MSIX logo assets...");
Save($"{assets}/Square44x44Logo.png",        44,  44);
Save($"{assets}/Square44x44Logo.scale-125.png", 55, 55);
Save($"{assets}/Square44x44Logo.scale-150.png", 66, 66);
Save($"{assets}/Square44x44Logo.scale-200.png", 88, 88);
Save($"{assets}/Square44x44Logo.scale-400.png",176,176);
Save($"{assets}/Square150x150Logo.png",     150, 150);
Save($"{assets}/Square150x150Logo.scale-125.png",188,188);
Save($"{assets}/Square150x150Logo.scale-150.png",225,225);
Save($"{assets}/Square150x150Logo.scale-200.png",300,300);
Save($"{assets}/Square150x150Logo.scale-400.png",600,600);
Save($"{assets}/Wide310x150Logo.png",       310, 150, false);
Save($"{assets}/Wide310x150Logo.scale-125.png",388,188,false);
Save($"{assets}/Wide310x150Logo.scale-150.png",465,225,false);
Save($"{assets}/Wide310x150Logo.scale-200.png",620,300,false);
Save($"{assets}/Square310x310Logo.png",     310, 310);
Save($"{assets}/Square310x310Logo.scale-150.png",465,465);
Save($"{assets}/Square310x310Logo.scale-200.png",620,620);
Save($"{assets}/StoreLogo.png",              50,  50);
Save($"{assets}/StoreLogo.scale-125.png",    63,  63);
Save($"{assets}/StoreLogo.scale-150.png",    75,  75);
Save($"{assets}/StoreLogo.scale-200.png",   100, 100);
Save($"{assets}/SplashScreen.png",          620, 300, false);
Console.WriteLine("Done.");

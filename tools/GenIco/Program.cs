// GenIco -- generates WorldDesk.ico from the same GDI+ logic as AppIcon.cs
// Output: src/WorldDesk/WorldDesk.ico  (embedded as ApplicationIcon in csproj)
//         src/Installer/SetupIcon.ico  (used as SetupIconFile in Inno Setup)

using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

string outApp     = @"D:\dev\wallpaper\src\WorldDesk\WorldDesk.ico";
string outInstall = @"D:\dev\wallpaper\src\Installer\SetupIcon.ico";

int[] sizes = [256, 48, 32, 16];
var pngs = new List<byte[]>();

foreach (var sz in sizes)
{
    using var bmp = CreateBitmap(sz);
    using var ms  = new MemoryStream();
    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
    pngs.Add(ms.ToArray());
}

byte[] ico = BuildIco(sizes, pngs);
File.WriteAllBytes(outApp, ico);
File.WriteAllBytes(outInstall, ico);
Console.WriteLine($"Written: {outApp}");
Console.WriteLine($"Written: {outInstall}");

// ── ICO builder ──────────────────────────────────────────────────────────────

static byte[] BuildIco(int[] sizes, List<byte[]> pngs)
{
    int n = sizes.Length;
    // Header: 6 bytes; each dir entry: 16 bytes; then PNG data
    int dataOffset = 6 + n * 16;
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms);

    // ICO header
    bw.Write((ushort)0);    // reserved
    bw.Write((ushort)1);    // type: ICO
    bw.Write((ushort)n);    // image count

    // Directory entries
    int offset = dataOffset;
    for (int i = 0; i < n; i++)
    {
        int s = sizes[i];
        bw.Write((byte)(s >= 256 ? 0 : s));  // width  (0 = 256)
        bw.Write((byte)(s >= 256 ? 0 : s));  // height (0 = 256)
        bw.Write((byte)0);                    // color count (0 = no palette)
        bw.Write((byte)0);                    // reserved
        bw.Write((ushort)1);                  // planes
        bw.Write((ushort)32);                 // bit count
        bw.Write((uint)pngs[i].Length);       // data size
        bw.Write((uint)offset);               // data offset
        offset += pngs[i].Length;
    }

    // PNG payloads
    foreach (var png in pngs)
        bw.Write(png);

    return ms.ToArray();
}

// ── Drawing (mirrors AppIcon.cs) ─────────────────────────────────────────────

static Bitmap CreateBitmap(int size)
{
    var bmp = new Bitmap(size, size);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.Clear(Color.Transparent);
    DrawIcon(g, size, size);
    return bmp;
}

static void DrawIcon(Graphics g, int w, int h)
{
    float sz  = Math.Min(w, h);
    float pad = sz * 0.06f;

    float corner = sz * 0.20f;
    using (var bgPath  = RoundedRect(pad, pad, sz - pad * 2, sz - pad * 2, corner))
    using (var bgBrush = new SolidBrush(Color.FromArgb(0x12, 0x12, 0x2a)))
        g.FillPath(bgBrush, bgPath);

    float spad = sz * 0.18f;
    float sr   = sz - spad * 2;
    DrawSphere(g, spad, spad, sr);
}

static void DrawSphere(Graphics g, float x, float y, float size)
{
    float r  = size / 2f;
    float cx = x + r;
    float cy = y + r;

    using (var b = new SolidBrush(Color.FromArgb(0x1e, 0x1b, 0x4b)))
        g.FillEllipse(b, x, y, size, size);

    using (var path = new GraphicsPath())
    {
        path.AddEllipse(x, y, size, size);
        using var pgb = new PathGradientBrush(path);
        pgb.CenterPoint    = new PointF(cx - r * 0.24f, cy - r * 0.36f);
        pgb.CenterColor    = Color.FromArgb(215, 0x81, 0x8c, 0xf8);
        pgb.SurroundColors = [Color.FromArgb(0, 0x1e, 0x1b, 0x4b)];
        g.FillPath(pgb, path);
    }

    using (var clipPath = new GraphicsPath())
    {
        clipPath.AddEllipse(x, y, size, size);
        g.SetClip(clipPath);

        float gw = Math.Max(0.5f, size / 44f);
        using var gp = new Pen(Color.FromArgb(75, 0xa5, 0xb4, 0xfc), gw);

        float ew1 = r * 0.60f;
        float ew2 = r * 1.20f;
        g.DrawEllipse(gp, x, cy - ew1 / 2f, size, ew1);
        g.DrawEllipse(gp, x, cy - ew2 / 2f, size, ew2);
        g.DrawLine(gp, cx, y,  cx, y + size);
        g.DrawLine(gp, x, cy,  x + size, cy);
        g.DrawEllipse(gp, cx - r * 0.50f, y, r,          size);
        g.DrawEllipse(gp, cx - r * 0.87f, y, r * 1.74f,  size);

        g.ResetClip();
    }

    using (var specPath = new GraphicsPath())
    {
        specPath.AddEllipse(cx - r * 0.60f, cy - r * 0.65f, r * 0.88f, r * 0.58f);
        using var sb = new PathGradientBrush(specPath);
        sb.CenterColor    = Color.FromArgb(26, 255, 255, 255);
        sb.SurroundColors = [Color.FromArgb(0, 255, 255, 255)];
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

using System.Text;

namespace StoryMapStudio.Core.Formats;

public enum VtfFormat { DXT1 = 13, DXT5 = 15, BGRA8888 = 12, BGR888 = 3 }

[Flags]
public enum VtfFlags : uint
{
    None = 0,
    PointSample = 0x1,
    Trilinear = 0x2,
    ClampS = 0x4,
    ClampT = 0x8,
    Anisotropic = 0x10,
    Normal = 0x80,
    NoMip = 0x100,
    NoLod = 0x200,
    OneBitAlpha = 0x1000,
    EightBitAlpha = 0x2000,
}

/// <summary>Изображение BGRA32 и простые операции над ним.</summary>
public sealed class Bgra
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public Bgra(int w, int h, byte[]? px = null)
    {
        Width = w;
        Height = h;
        Pixels = px ?? new byte[w * h * 4];
        if (Pixels.Length != w * h * 4) throw new ArgumentException("размер массива пикселей");
    }

    public bool HasAlpha()
    {
        for (int i = 3; i < Pixels.Length; i += 4) if (Pixels[i] < 250) return true;
        return false;
    }

    /// <summary>Билинейное масштабирование.</summary>
    public Bgra Resize(int nw, int nh)
    {
        if (nw == Width && nh == Height) return this;
        var r = new Bgra(nw, nh);
        for (int y = 0; y < nh; y++)
        {
            double sy = Math.Max(0, (y + 0.5) * Height / nh - 0.5);
            int y0 = Math.Min((int)sy, Height - 1), y1 = Math.Min(y0 + 1, Height - 1);
            double fy = sy - y0;
            for (int x = 0; x < nw; x++)
            {
                double sx = Math.Max(0, (x + 0.5) * Width / nw - 0.5);
                int x0 = Math.Min((int)sx, Width - 1), x1 = Math.Min(x0 + 1, Width - 1);
                double fx = sx - x0;
                for (int c = 0; c < 4; c++)
                {
                    double a = Pixels[(y0 * Width + x0) * 4 + c] * (1 - fx) + Pixels[(y0 * Width + x1) * 4 + c] * fx;
                    double b = Pixels[(y1 * Width + x0) * 4 + c] * (1 - fx) + Pixels[(y1 * Width + x1) * 4 + c] * fx;
                    r.Pixels[(y * nw + x) * 4 + c] = (byte)Math.Round(a * (1 - fy) + b * fy);
                }
            }
        }
        return r;
    }

    /// <summary>Уменьшение вдвое усреднением 2×2 (для мип-уровней).</summary>
    public Bgra Half()
    {
        int nw = Math.Max(1, Width / 2), nh = Math.Max(1, Height / 2);
        var r = new Bgra(nw, nh);
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
                for (int c = 0; c < 4; c++)
                {
                    int x0 = Math.Min(x * 2, Width - 1), x1 = Math.Min(x * 2 + 1, Width - 1);
                    int y0 = Math.Min(y * 2, Height - 1), y1 = Math.Min(y * 2 + 1, Height - 1);
                    int s = Pixels[(y0 * Width + x0) * 4 + c] + Pixels[(y0 * Width + x1) * 4 + c] +
                            Pixels[(y1 * Width + x0) * 4 + c] + Pixels[(y1 * Width + x1) * 4 + c];
                    r.Pixels[(y * nw + x) * 4 + c] = (byte)((s + 2) / 4);
                }
        return r;
    }

    public static int FloorPow2(int v)
    {
        int p = 1;
        while (p * 2 <= v) p *= 2;
        return p;
    }

    /// <summary>Ближайшая степень двойки (не больше max).</summary>
    public static int NearestPow2(int v, int max)
    {
        int lo = FloorPow2(Math.Max(1, v)), hi = lo * 2;
        int p = v - lo <= hi - v ? lo : hi;
        return Math.Min(p, max);
    }
}

/// <summary>Запись VTF 7.2 (как VTFEdit): мип-уровни, низкокачественная копия 16×16, сжатие DXT1/DXT5.</summary>
public static class VtfWriter
{
    public static byte[] Write(Bgra image, VtfFormat format, VtfFlags flags, bool mipmaps = true)
    {
        var levels = new List<Bgra> { image };
        if (mipmaps)
            while (levels[^1].Width > 1 || levels[^1].Height > 1) levels.Add(levels[^1].Half());
        else flags |= VtfFlags.NoMip | VtfFlags.NoLod;
        if (format == VtfFormat.DXT5 || (format == VtfFormat.BGRA8888 && image.HasAlpha())) flags |= VtfFlags.EightBitAlpha;

        // Миниатюра для движка: DXT1 не больше 16×16 с сохранением пропорций.
        int lw = image.Width >= image.Height ? 16 : Math.Max(1, 16 * image.Width / image.Height);
        int lh = image.Height >= image.Width ? 16 : Math.Max(1, 16 * image.Height / image.Width);
        lw = Math.Min(lw, image.Width);
        lh = Math.Min(lh, image.Height);
        var low = image.Resize(lw, lh);

        // Средний цвет (reflectivity) в линейном пространстве.
        double r = 0, g = 0, b = 0;
        var small = levels[Math.Min(levels.Count - 1, 4)];
        for (int i = 0; i < small.Pixels.Length; i += 4)
        {
            b += Math.Pow(small.Pixels[i] / 255.0, 2.2);
            g += Math.Pow(small.Pixels[i + 1] / 255.0, 2.2);
            r += Math.Pow(small.Pixels[i + 2] / 255.0, 2.2);
        }
        int n = small.Pixels.Length / 4;

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("VTF\0"));
        w.Write(7u); w.Write(2u); w.Write(80u);
        w.Write((ushort)image.Width); w.Write((ushort)image.Height);
        w.Write((uint)flags);
        w.Write((ushort)1); w.Write((ushort)0); // кадры, первый кадр
        w.Write(new byte[4]);
        w.Write((float)(r / n)); w.Write((float)(g / n)); w.Write((float)(b / n));
        w.Write(new byte[4]);
        w.Write(1.0f); // bumpmap scale
        w.Write((int)format);
        w.Write((byte)levels.Count);
        w.Write((int)VtfFormat.DXT1);
        w.Write((byte)lw); w.Write((byte)lh);
        w.Write((ushort)1); // глубина
        while (ms.Position < 80) w.Write((byte)0);

        w.Write(Encode(low, VtfFormat.DXT1));
        for (int i = levels.Count - 1; i >= 0; i--) w.Write(Encode(levels[i], format));
        return ms.ToArray();
    }

    public static byte[] Encode(Bgra img, VtfFormat f) => f switch
    {
        VtfFormat.DXT1 => Dxt(img, false),
        VtfFormat.DXT5 => Dxt(img, true),
        VtfFormat.BGRA8888 => (byte[])img.Pixels.Clone(),
        VtfFormat.BGR888 => Bgr(img),
        _ => throw new NotSupportedException(f.ToString()),
    };

    private static byte[] Bgr(Bgra img)
    {
        var r = new byte[img.Width * img.Height * 3];
        for (int i = 0, j = 0; i < img.Pixels.Length; i += 4, j += 3)
        {
            r[j] = img.Pixels[i]; r[j + 1] = img.Pixels[i + 1]; r[j + 2] = img.Pixels[i + 2];
        }
        return r;
    }

    // ------------------------------------------------------------ DXT

    private static byte[] Dxt(Bgra img, bool dxt5)
    {
        int bw = Math.Max(1, (img.Width + 3) / 4), bh = Math.Max(1, (img.Height + 3) / 4);
        int bs = dxt5 ? 16 : 8;
        var output = new byte[bw * bh * bs];
        var block = new byte[16 * 4];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                for (int py = 0; py < 4; py++)
                    for (int px = 0; px < 4; px++)
                    {
                        int x = Math.Min(bx * 4 + px, img.Width - 1), y = Math.Min(by * 4 + py, img.Height - 1);
                        Array.Copy(img.Pixels, (y * img.Width + x) * 4, block, (py * 4 + px) * 4, 4);
                    }
                int o = (by * bw + bx) * bs;
                if (dxt5)
                {
                    AlphaBlock(block, output, o);
                    ColorBlock(block, output, o + 8);
                }
                else ColorBlock(block, output, o);
            }
        return output;
    }

    private static ushort To565(int r, int g, int b) => (ushort)(((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255));

    private static (int r, int g, int b) From565(ushort c)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        return ((r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2));
    }

    /// <summary>Цветовой блок: концы по ограничивающему параллелепипеду с небольшим вдавливанием (как stb_dxt).</summary>
    private static void ColorBlock(byte[] px, byte[] outp, int o)
    {
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        for (int i = 0; i < 16; i++)
        {
            int b = px[i * 4], g = px[i * 4 + 1], r = px[i * 4 + 2];
            minR = Math.Min(minR, r); minG = Math.Min(minG, g); minB = Math.Min(minB, b);
            maxR = Math.Max(maxR, r); maxG = Math.Max(maxG, g); maxB = Math.Max(maxB, b);
        }
        // Диагональ параллелепипеда может идти «не в ту сторону» — выбираем знак по ковариации.
        double mr = (minR + maxR) / 2.0, mg = (minG + maxG) / 2.0, mb = (minB + maxB) / 2.0;
        double cRG = 0, cRB = 0, cGB = 0;
        for (int i = 0; i < 16; i++)
        {
            double b = px[i * 4] - mb, g = px[i * 4 + 1] - mg, r = px[i * 4 + 2] - mr;
            cRG += r * g; cRB += r * b; cGB += g * b;
        }
        if (cRG < 0) (minG, maxG) = (maxG, minG);
        if (cRB < 0 && cGB < 0) (minB, maxB) = (maxB, minB);
        else if (cRB < 0) (minB, maxB) = (maxB, minB);

        int inR = (maxR - minR) / 16, inG = (maxG - minG) / 16, inB = (maxB - minB) / 16;
        int r0 = Math.Clamp(maxR - inR, 0, 255), g0 = Math.Clamp(maxG - inG, 0, 255), b0 = Math.Clamp(maxB - inB, 0, 255);
        int r1 = Math.Clamp(minR + inR, 0, 255), g1 = Math.Clamp(minG + inG, 0, 255), b1 = Math.Clamp(minB + inB, 0, 255);
        ushort c0 = To565(r0, g0, b0), c1 = To565(r1, g1, b1);
        if (c0 < c1) (c0, c1) = (c1, c0);

        uint indices = 0;
        if (c0 != c1)
        {
            var p0 = From565(c0);
            var p1 = From565(c1);
            var pal = new (int r, int g, int b)[]
            {
                p0, p1,
                ((2 * p0.r + p1.r) / 3, (2 * p0.g + p1.g) / 3, (2 * p0.b + p1.b) / 3),
                ((p0.r + 2 * p1.r) / 3, (p0.g + 2 * p1.g) / 3, (p0.b + 2 * p1.b) / 3),
            };
            for (int i = 0; i < 16; i++)
            {
                int b = px[i * 4], g = px[i * 4 + 1], r = px[i * 4 + 2];
                int best = 0, bestD = int.MaxValue;
                for (int k = 0; k < 4; k++)
                {
                    int dr = r - pal[k].r, dg = g - pal[k].g, db = b - pal[k].b;
                    int dd = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                    if (dd < bestD) { bestD = dd; best = k; }
                }
                indices |= (uint)best << (i * 2);
            }
        }
        BitConverter.TryWriteBytes(outp.AsSpan(o), c0);
        BitConverter.TryWriteBytes(outp.AsSpan(o + 2), c1);
        BitConverter.TryWriteBytes(outp.AsSpan(o + 4), indices);
    }

    private static void AlphaBlock(byte[] px, byte[] outp, int o)
    {
        int min = 255, max = 0;
        for (int i = 0; i < 16; i++) { min = Math.Min(min, px[i * 4 + 3]); max = Math.Max(max, px[i * 4 + 3]); }
        outp[o] = (byte)max;
        outp[o + 1] = (byte)min;
        var pal = new int[8];
        pal[0] = max;
        pal[1] = min;
        for (int k = 1; k < 7; k++) pal[k + 1] = ((7 - k) * max + k * min) / 7;
        ulong bits = 0;
        if (max != min)
            for (int i = 0; i < 16; i++)
            {
                int a = px[i * 4 + 3], best = 0, bestD = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    int dd = Math.Abs(a - pal[k]);
                    if (dd < bestD) { bestD = dd; best = k; }
                }
                bits |= (ulong)best << (3 * i);
            }
        for (int k = 0; k < 6; k++) outp[o + 2 + k] = (byte)(bits >> (8 * k));
    }
}

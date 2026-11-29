using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Декодер текстур Valve (.vtf) в BGRA32 — для превью в браузере контента.</summary>
public sealed class VtfImage
{
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>Пиксели BGRA, построчно.</summary>
    public byte[] Pixels { get; init; } = Array.Empty<byte>();
    public string Format { get; init; } = "";
    public int FullWidth { get; init; }
    public int FullHeight { get; init; }
    public int Frames { get; init; }
    public uint Flags { get; init; }
    public string Version { get; init; } = "";

    private static readonly string[] FormatNames =
    {
        "RGBA8888", "ABGR8888", "RGB888", "BGR888", "RGB565", "I8", "IA88", "P8", "A8", "RGB888_BLUESCREEN",
        "BGR888_BLUESCREEN", "ARGB8888", "BGRA8888", "DXT1", "DXT3", "DXT5", "BGRX8888", "BGR565", "BGRX5551",
        "BGRA4444", "DXT1_ONEBITALPHA", "BGRA5551", "UV88", "UVWQ8888", "RGBA16161616F", "RGBA16161616", "UVLX8888",
    };

    private static int ImageSize(int fmt, int w, int h) => fmt switch
    {
        13 or 20 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8,
        14 or 15 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16,
        0 or 1 or 11 or 12 or 16 or 23 or 26 => w * h * 4,
        2 or 3 or 9 or 10 => w * h * 3,
        4 or 6 or 17 or 18 or 19 or 21 or 22 => w * h * 2,
        5 or 7 or 8 => w * h,
        24 or 25 => w * h * 8,
        _ => -1,
    };

    /// <summary>Читает VTF и декодирует мип-уровень, ширина которого не больше maxSize.</summary>
    public static VtfImage Decode(byte[] d, int maxSize = 512)
    {
        if (d.Length < 64 || Encoding.ASCII.GetString(d, 0, 3) != "VTF")
            throw new InvalidDataException("это не VTF");
        uint major = BitConverter.ToUInt32(d, 4), minor = BitConverter.ToUInt32(d, 8);
        int headerSize = (int)BitConverter.ToUInt32(d, 12);
        int width = BitConverter.ToUInt16(d, 16), height = BitConverter.ToUInt16(d, 18);
        uint flags = BitConverter.ToUInt32(d, 20);
        int frames = Math.Max(1, (int)BitConverter.ToUInt16(d, 24));
        int firstFrame = BitConverter.ToUInt16(d, 26);
        int fmt = BitConverter.ToInt32(d, 52);
        int mips = Math.Max(1, (int)d[56]);
        int lowFmt = BitConverter.ToInt32(d, 57);
        int lowW = d[61], lowH = d[62];
        int depth = minor >= 2 ? Math.Max(1, (int)BitConverter.ToUInt16(d, 63)) : 1;
        if (major != 7) throw new NotSupportedException($"VTF {major}.{minor} " + L.T("не поддерживается", "is not supported"));
        if (ImageSize(fmt, 1, 1) < 0) throw new NotSupportedException(L.T($"формат {fmt} не поддерживается", $"format {fmt} is not supported"));

        int faces = 1;
        if ((flags & 0x4000) != 0) faces = minor < 5 && firstFrame != 0xFFFF ? 7 : 6;

        long start;
        if (minor >= 3)
        {
            int numRes = BitConverter.ToInt32(d, 68);
            start = -1;
            for (int i = 0; i < numRes; i++)
            {
                int p = 80 + i * 8;
                if (d[p] == 0x30 && d[p + 1] == 0 && d[p + 2] == 0) start = BitConverter.ToUInt32(d, p + 4);
            }
            if (start < 0) throw new InvalidDataException("в VTF нет основного изображения");
        }
        else
        {
            start = headerSize + (lowFmt >= 0 && lowW > 0 ? ImageSize(lowFmt, lowW, lowH) : 0);
        }

        // Выбираем мип: самый крупный, но не шире maxSize.
        int mip = 0;
        while (mip < mips - 1 && Math.Max(width >> mip, height >> mip) > maxSize) mip++;

        long offset = start;
        for (int m = mips - 1; m > mip; m--)
            offset += (long)ImageSize(fmt, Math.Max(1, width >> m), Math.Max(1, height >> m)) * frames * faces * Math.Max(1, depth >> m);
        int w = Math.Max(1, width >> mip), h = Math.Max(1, height >> mip);
        int size = ImageSize(fmt, w, h);
        if (offset + size > d.Length) throw new InvalidDataException("VTF обрезан");

        var px = DecodePixels(d, (int)offset, fmt, w, h);
        return new VtfImage
        {
            Width = w, Height = h, Pixels = px, Format = fmt < FormatNames.Length ? FormatNames[fmt] : fmt.ToString(),
            FullWidth = width, FullHeight = height, Frames = frames, Flags = flags, Version = $"7.{minor}",
        };
    }

    private static byte[] DecodePixels(byte[] d, int o, int fmt, int w, int h)
    {
        var px = new byte[w * h * 4];
        switch (fmt)
        {
            case 13 or 20: DecodeDxt(d, o, w, h, px, 1); break;
            case 14: DecodeDxt(d, o, w, h, px, 3); break;
            case 15: DecodeDxt(d, o, w, h, px, 5); break;
            default:
                for (int i = 0; i < w * h; i++)
                {
                    byte r, g, b, a = 255;
                    switch (fmt)
                    {
                        case 0: r = d[o + i * 4]; g = d[o + i * 4 + 1]; b = d[o + i * 4 + 2]; a = d[o + i * 4 + 3]; break;
                        case 1: a = d[o + i * 4]; b = d[o + i * 4 + 1]; g = d[o + i * 4 + 2]; r = d[o + i * 4 + 3]; break;
                        case 11: a = d[o + i * 4]; r = d[o + i * 4 + 1]; g = d[o + i * 4 + 2]; b = d[o + i * 4 + 3]; break;
                        case 12: b = d[o + i * 4]; g = d[o + i * 4 + 1]; r = d[o + i * 4 + 2]; a = d[o + i * 4 + 3]; break;
                        case 16: b = d[o + i * 4]; g = d[o + i * 4 + 1]; r = d[o + i * 4 + 2]; break;
                        case 23 or 26: r = d[o + i * 4]; g = d[o + i * 4 + 1]; b = d[o + i * 4 + 2]; break;
                        case 2 or 9: r = d[o + i * 3]; g = d[o + i * 3 + 1]; b = d[o + i * 3 + 2]; break;
                        case 3 or 10: b = d[o + i * 3]; g = d[o + i * 3 + 1]; r = d[o + i * 3 + 2]; break;
                        case 5: r = g = b = d[o + i]; break;
                        case 8: r = g = b = 255; a = d[o + i]; break;
                        case 6: r = g = b = d[o + i * 2]; a = d[o + i * 2 + 1]; break;
                        case 22: r = d[o + i * 2]; g = d[o + i * 2 + 1]; b = 128; break;
                        case 4 or 17:
                        {
                            int v = BitConverter.ToUInt16(d, o + i * 2);
                            byte c5(int x) => (byte)((x << 3) | (x >> 2));
                            byte c6(int x) => (byte)((x << 2) | (x >> 4));
                            int hi = (v >> 11) & 31, mid = (v >> 5) & 63, lo = v & 31;
                            if (fmt == 4) { r = c5(lo); g = c6(mid); b = c5(hi); } else { r = c5(hi); g = c6(mid); b = c5(lo); }
                            break;
                        }
                        case 19:
                        {
                            int v = BitConverter.ToUInt16(d, o + i * 2);
                            b = (byte)((v & 15) * 17); g = (byte)(((v >> 4) & 15) * 17); r = (byte)(((v >> 8) & 15) * 17); a = (byte)(((v >> 12) & 15) * 17);
                            break;
                        }
                        case 18 or 21:
                        {
                            int v = BitConverter.ToUInt16(d, o + i * 2);
                            b = (byte)((v & 31) * 255 / 31); g = (byte)(((v >> 5) & 31) * 255 / 31); r = (byte)(((v >> 10) & 31) * 255 / 31);
                            if (fmt == 21) a = (byte)((v >> 15) * 255);
                            break;
                        }
                        case 24:
                        {
                            // HDR float16: простое тональное сжатие.
                            float H(int k) => Math.Clamp((float)BitConverter.ToHalf(d, o + i * 8 + k * 2), 0, 1);
                            r = (byte)(H(0) * 255); g = (byte)(H(1) * 255); b = (byte)(H(2) * 255);
                            break;
                        }
                        case 25:
                            r = d[o + i * 8 + 1]; g = d[o + i * 8 + 3]; b = d[o + i * 8 + 5]; a = d[o + i * 8 + 7];
                            break;
                        default: r = g = b = 255; break;
                    }
                    px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = a;
                }
                break;
        }
        return px;
    }

    private static void DecodeDxt(byte[] d, int o, int w, int h, byte[] px, int kind)
    {
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        int blockSize = kind == 1 ? 8 : 16;
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alphas = stackalloc byte[8];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int bo = o + (by * bw + bx) * blockSize;
                int co = kind == 1 ? bo : bo + 8;
                ushort c0 = BitConverter.ToUInt16(d, co), c1 = BitConverter.ToUInt16(d, co + 2);
                Rgb(c0, colors[..4]);
                Rgb(c1, colors.Slice(4, 4));
                if (c0 > c1 || kind != 1)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        colors[8 + k] = (byte)((2 * colors[k] + colors[4 + k]) / 3);
                        colors[12 + k] = (byte)((colors[k] + 2 * colors[4 + k]) / 3);
                    }
                    colors[11] = colors[15] = 255;
                }
                else
                {
                    for (int k = 0; k < 3; k++) colors[8 + k] = (byte)((colors[k] + colors[4 + k]) / 2);
                    colors[11] = 255;
                    colors[12] = colors[13] = colors[14] = colors[15] = 0; // прозрачный
                }
                uint idx = BitConverter.ToUInt32(d, co + 4);

                if (kind == 5)
                {
                    alphas[0] = d[bo];
                    alphas[1] = d[bo + 1];
                    if (alphas[0] > alphas[1])
                        for (int k = 1; k < 7; k++) alphas[k + 1] = (byte)(((7 - k) * alphas[0] + k * alphas[1]) / 7);
                    else
                    {
                        for (int k = 1; k < 5; k++) alphas[k + 1] = (byte)(((5 - k) * alphas[0] + k * alphas[1]) / 5);
                        alphas[6] = 0;
                        alphas[7] = 255;
                    }
                }
                ulong abits = 0;
                if (kind == 5) for (int k = 0; k < 6; k++) abits |= (ulong)d[bo + 2 + k] << (8 * k);

                for (int py = 0; py < 4; py++)
                    for (int pxl = 0; pxl < 4; pxl++)
                    {
                        int x = bx * 4 + pxl, y = by * 4 + py;
                        if (x >= w || y >= h) continue;
                        int i = py * 4 + pxl;
                        int ci = (int)((idx >> (2 * i)) & 3);
                        int dst = (y * w + x) * 4;
                        px[dst] = colors[ci * 4 + 2]; // B
                        px[dst + 1] = colors[ci * 4 + 1];
                        px[dst + 2] = colors[ci * 4]; // R
                        byte a = colors[ci * 4 + 3];
                        if (kind == 3) a = (byte)(((d[bo + i / 2] >> (4 * (i & 1))) & 15) * 17);
                        else if (kind == 5) a = alphas[(int)((abits >> (3 * i)) & 7)];
                        px[dst + 3] = a;
                    }
            }

        static void Rgb(ushort c, Span<byte> outp)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            outp[0] = (byte)((r << 3) | (r >> 2));
            outp[1] = (byte)((g << 2) | (g >> 4));
            outp[2] = (byte)((b << 3) | (b >> 2));
            outp[3] = 255;
        }
    }
}

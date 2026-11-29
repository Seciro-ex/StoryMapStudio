using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>
/// Декодирует WAV из игры (PCM 8/16/24/32, float, MS ADPCM, IMA ADPCM) в простой 16-битный PCM WAV,
/// который гарантированно проигрывает системный плеер Windows.
/// </summary>
public static class WavDecoder
{
    public sealed record Info(int Format, int Channels, int SampleRate, int Bits, double Duration)
    {
        public string FormatName => Format switch
        {
            1 => "PCM", 2 => "MS ADPCM", 3 => "IEEE float", 0x11 => "IMA ADPCM", 0x55 => "MP3", 0xFFFE => "Extensible", _ => $"0x{Format:X}",
        };
    }

    public static Info? ReadInfo(byte[] d)
    {
        if (!TryParse(d, out var fmt, out var data)) return null;
        int format = BitConverter.ToUInt16(d, fmt), ch = BitConverter.ToUInt16(d, fmt + 2);
        int rate = BitConverter.ToInt32(d, fmt + 4), byteRate = BitConverter.ToInt32(d, fmt + 8);
        int bits = BitConverter.ToUInt16(d, fmt + 14);
        double dur = byteRate > 0 ? (double)data.len / byteRate : 0;
        return new Info(format, ch, rate, bits, dur);
    }

    private static bool TryParse(byte[] d, out int fmtOffset, out (int ofs, int len) data)
    {
        fmtOffset = -1;
        data = (0, 0);
        if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF" || Encoding.ASCII.GetString(d, 8, 4) != "WAVE") return false;
        int pos = 12;
        while (pos + 8 <= d.Length)
        {
            var id = Encoding.ASCII.GetString(d, pos, 4);
            int size = BitConverter.ToInt32(d, pos + 4);
            if (size < 0) break;
            if (id == "fmt ") fmtOffset = pos + 8;
            if (id == "data") data = (pos + 8, Math.Min(size, d.Length - pos - 8));
            pos += 8 + size + (size & 1);
        }
        return fmtOffset >= 0 && data.len > 0;
    }

    /// <summary>Возвращает 16-битный PCM WAV или бросает NotSupportedException.</summary>
    public static byte[] ToPcm16Wav(byte[] d)
    {
        if (!TryParse(d, out var f, out var data)) throw new InvalidDataException(L.T("Повреждённый WAV", "Corrupted WAV"));
        int format = BitConverter.ToUInt16(d, f), ch = BitConverter.ToUInt16(d, f + 2), rate = BitConverter.ToInt32(d, f + 4);
        int blockAlign = BitConverter.ToUInt16(d, f + 12), bits = BitConverter.ToUInt16(d, f + 14);
        if (format == 0xFFFE && f + 26 <= d.Length) format = BitConverter.ToUInt16(d, f + 24); // WAVE_FORMAT_EXTENSIBLE → подформат
        short[] pcm = format switch
        {
            1 => Pcm(d, data.ofs, data.len, bits),
            3 => Float(d, data.ofs, data.len, bits),
            2 => MsAdpcm(d, f, data.ofs, data.len, ch, blockAlign),
            0x11 => ImaAdpcm(d, data.ofs, data.len, ch, blockAlign),
            _ => throw new NotSupportedException(L.T($"Формат WAV 0x{format:X} не поддерживается", $"WAV format 0x{format:X} is not supported")),
        };
        return BuildWav(pcm, ch, rate);
    }

    public static byte[] BuildWav(short[] pcm, int channels, int rate)
    {
        int dataLen = pcm.Length * 2;
        using var ms = new MemoryStream(44 + dataLen);
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + dataLen); w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
        w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(dataLen);
        foreach (var s in pcm) w.Write(s);
        return ms.ToArray();
    }

    private static short[] Pcm(byte[] d, int o, int len, int bits)
    {
        int bps = Math.Max(1, bits / 8), n = len / bps;
        var r = new short[n];
        for (int i = 0; i < n; i++)
        {
            int p = o + i * bps;
            r[i] = bps switch
            {
                1 => (short)((d[p] - 128) << 8),
                2 => BitConverter.ToInt16(d, p),
                3 => (short)((d[p + 1]) | (d[p + 2] << 8)),
                _ => (short)(BitConverter.ToInt32(d, p) >> 16),
            };
        }
        return r;
    }

    private static short[] Float(byte[] d, int o, int len, int bits)
    {
        int bps = bits == 64 ? 8 : 4, n = len / bps;
        var r = new short[n];
        for (int i = 0; i < n; i++)
        {
            double v = bps == 8 ? BitConverter.ToDouble(d, o + i * 8) : BitConverter.ToSingle(d, o + i * 4);
            r[i] = (short)Math.Clamp(v * 32767, -32768, 32767);
        }
        return r;
    }

    private static readonly int[] MsAdapt = { 230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230 };

    private static short[] MsAdpcm(byte[] d, int f, int o, int len, int ch, int blockAlign)
    {
        int samplesPerBlock = BitConverter.ToUInt16(d, f + 18);
        int numCoef = BitConverter.ToUInt16(d, f + 20);
        var c1 = new int[numCoef];
        var c2 = new int[numCoef];
        for (int i = 0; i < numCoef; i++)
        {
            c1[i] = BitConverter.ToInt16(d, f + 22 + i * 4);
            c2[i] = BitConverter.ToInt16(d, f + 24 + i * 4);
        }
        var output = new List<short>(len * 2);
        for (int b = o; b + 7 * ch <= o + len; b += blockAlign)
        {
            int end = Math.Min(b + blockAlign, o + len);
            var pred = new int[ch];
            var delta = new int[ch];
            var s1 = new int[ch];
            var s2 = new int[ch];
            int p = b;
            for (int c = 0; c < ch; c++) pred[c] = Math.Min(d[p++], numCoef - 1);
            for (int c = 0; c < ch; c++) { delta[c] = BitConverter.ToInt16(d, p); p += 2; }
            for (int c = 0; c < ch; c++) { s1[c] = BitConverter.ToInt16(d, p); p += 2; }
            for (int c = 0; c < ch; c++) { s2[c] = BitConverter.ToInt16(d, p); p += 2; }
            for (int c = 0; c < ch; c++) output.Add((short)s2[c]);
            for (int c = 0; c < ch; c++) output.Add((short)s1[c]);
            int produced = 2;
            int chan = 0;
            while (p < end && produced < samplesPerBlock)
            {
                byte by = d[p++];
                foreach (int nib in new[] { by >> 4, by & 15 })
                {
                    int s = nib >= 8 ? nib - 16 : nib;
                    int predicted = (s1[chan] * c1[pred[chan]] + s2[chan] * c2[pred[chan]]) >> 8;
                    int sample = Math.Clamp(predicted + s * delta[chan], -32768, 32767);
                    s2[chan] = s1[chan];
                    s1[chan] = sample;
                    delta[chan] = Math.Max(16, MsAdapt[nib] * delta[chan] >> 8);
                    output.Add((short)sample);
                    chan = (chan + 1) % ch;
                    if (chan == 0) produced++;
                }
            }
        }
        return output.ToArray();
    }

    private static readonly int[] ImaIndex = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
    private static readonly int[] ImaStep =
    {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
        130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060,
        1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484,
        7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    };

    private static short[] ImaAdpcm(byte[] d, int o, int len, int ch, int blockAlign)
    {
        var output = new List<short>(len * 4);
        for (int b = o; b + 4 * ch <= o + len; b += blockAlign)
        {
            int end = Math.Min(b + blockAlign, o + len);
            var sample = new int[ch];
            var index = new int[ch];
            int p = b;
            for (int c = 0; c < ch; c++)
            {
                sample[c] = BitConverter.ToInt16(d, p);
                index[c] = Math.Clamp((int)d[p + 2], 0, 88);
                p += 4;
                output.Add((short)sample[c]);
            }
            // Данные: по 4 байта (8 сэмплов) на канал, каналы чередуются.
            while (p + 4 * ch <= end)
            {
                var block = new short[ch, 8];
                for (int c = 0; c < ch; c++)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        byte by = d[p++];
                        block[c, k * 2] = Step(by & 15, ref sample[c], ref index[c]);
                        block[c, k * 2 + 1] = Step(by >> 4, ref sample[c], ref index[c]);
                    }
                }
                for (int k = 0; k < 8; k++)
                    for (int c = 0; c < ch; c++) output.Add(block[c, k]);
            }
        }
        return output.ToArray();

        static short Step(int nib, ref int s, ref int idx)
        {
            int step = ImaStep[idx];
            int diff = step >> 3;
            if ((nib & 1) != 0) diff += step >> 2;
            if ((nib & 2) != 0) diff += step >> 1;
            if ((nib & 4) != 0) diff += step;
            if ((nib & 8) != 0) diff = -diff;
            s = Math.Clamp(s + diff, -32768, 32767);
            idx = Math.Clamp(idx + ImaIndex[nib], 0, 88);
            return (short)s;
        }
    }
}

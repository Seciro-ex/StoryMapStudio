namespace StoryMapStudio.Core.Formats;

/// <summary>
/// Декодер LZMA "alone" (.lzma): 5 байт свойств + 8 байт размера + поток.
/// В этом формате Workshop хранит старые (legacy) аддоны GMod.
/// Реализация по спецификации LZMA SDK (public domain).
/// </summary>
public static class Lzma
{
    public static byte[] DecompressAlone(byte[] input)
    {
        if (input.Length < 13) throw new InvalidDataException("LZMA: слишком короткий поток");
        int props = input[0];
        if (props >= 9 * 5 * 5) throw new InvalidDataException("LZMA: неверные свойства");
        int lc = props % 9; props /= 9;
        int lp = props % 5;
        int pb = props / 5;
        uint dictSize = BitConverter.ToUInt32(input, 1);
        ulong unpackSize = BitConverter.ToUInt64(input, 5);
        bool sizeDefined = unpackSize != ulong.MaxValue;
        if (sizeDefined && unpackSize > int.MaxValue) throw new NotSupportedException("LZMA: файл больше 2 ГБ");

        var d = new Decoder(input, 13, lc, lp, pb, Math.Max(dictSize, 4096u));
        return d.Decode(sizeDefined ? (long)unpackSize : -1);
    }

    private sealed class RangeDecoder
    {
        private readonly byte[] _buf;
        private int _pos;
        private uint _range = 0xFFFFFFFF, _code;

        public RangeDecoder(byte[] buf, int pos)
        {
            _buf = buf;
            _pos = pos;
            if (Next() != 0) throw new InvalidDataException("LZMA: повреждён поток");
            for (int i = 0; i < 4; i++) _code = (_code << 8) | Next();
            if (_code == _range) throw new InvalidDataException("LZMA: повреждён поток");
        }

        public bool IsFinishedOk => _code == 0;

        private byte Next() => _pos < _buf.Length ? _buf[_pos++] : throw new EndOfStreamException("LZMA: поток обрезан");

        private void Normalize()
        {
            if (_range < (1u << 24))
            {
                _range <<= 8;
                _code = (_code << 8) | Next();
            }
        }

        public uint DirectBits(int numBits)
        {
            uint res = 0;
            do
            {
                _range >>= 1;
                _code -= _range;
                uint t = 0u - (_code >> 31);
                _code += _range & t;
                if (_code == _range) throw new InvalidDataException("LZMA: повреждён поток");
                Normalize();
                res <<= 1;
                res += t + 1;
            } while (--numBits > 0);
            return res;
        }

        public int Bit(ref ushort prob)
        {
            uint v = prob;
            uint bound = (_range >> 11) * v;
            int symbol;
            if (_code < bound)
            {
                v += ((1u << 11) - v) >> 5;
                _range = bound;
                symbol = 0;
            }
            else
            {
                v -= v >> 5;
                _code -= bound;
                _range -= bound;
                symbol = 1;
            }
            prob = (ushort)v;
            Normalize();
            return symbol;
        }
    }

    private static ushort[] Probs(int n)
    {
        var a = new ushort[n];
        Array.Fill(a, (ushort)1024);
        return a;
    }

    private static int BitTree(RangeDecoder rc, ushort[] probs, int offset, int numBits)
    {
        int m = 1;
        for (int i = 0; i < numBits; i++) m = (m << 1) + rc.Bit(ref probs[offset + m]);
        return m - (1 << numBits);
    }

    private static int BitTreeReverse(RangeDecoder rc, ushort[] probs, int offset, int numBits)
    {
        int m = 1, symbol = 0;
        for (int i = 0; i < numBits; i++)
        {
            int bit = rc.Bit(ref probs[offset + m]);
            m = (m << 1) + bit;
            symbol |= bit << i;
        }
        return symbol;
    }

    private sealed class LenDecoder
    {
        private ushort _choice = 1024, _choice2 = 1024;
        private readonly ushort[] _low = Probs(16 << 3), _mid = Probs(16 << 3), _high = Probs(256);

        public int Decode(RangeDecoder rc, int posState)
        {
            if (rc.Bit(ref _choice) == 0) return BitTree(rc, _low, posState << 3, 3);
            if (rc.Bit(ref _choice2) == 0) return 8 + BitTree(rc, _mid, posState << 3, 3);
            return 16 + BitTree(rc, _high, 0, 8);
        }
    }

    private sealed class Decoder
    {
        private const int NumStates = 12;
        private const int EndPosModelIndex = 14;
        private const int NumFullDistances = 1 << (EndPosModelIndex >> 1);
        private const int NumAlignBits = 4;

        private readonly RangeDecoder _rc;
        private readonly int _lc, _lp, _pb;
        private readonly uint _dictSize;
        private readonly ushort[] _literal;
        private readonly ushort[] _posSlot = Probs(4 << 6);
        private readonly ushort[] _posDecoders = Probs(1 + NumFullDistances - EndPosModelIndex);
        private readonly ushort[] _align = Probs(1 << NumAlignBits);
        private readonly ushort[] _isMatch = Probs(NumStates << 4);
        private readonly ushort[] _isRep = Probs(NumStates);
        private readonly ushort[] _isRepG0 = Probs(NumStates);
        private readonly ushort[] _isRepG1 = Probs(NumStates);
        private readonly ushort[] _isRepG2 = Probs(NumStates);
        private readonly ushort[] _isRep0Long = Probs(NumStates << 4);
        private readonly LenDecoder _len = new(), _repLen = new();

        public Decoder(byte[] buf, int pos, int lc, int lp, int pb, uint dictSize)
        {
            _rc = new RangeDecoder(buf, pos);
            _lc = lc; _lp = lp; _pb = pb;
            _dictSize = dictSize;
            _literal = Probs(0x300 << (lc + lp));
        }

        private int DecodeDistance(int len)
        {
            int lenState = Math.Min(len, 3);
            int posSlot = BitTree(_rc, _posSlot, lenState << 6, 6);
            if (posSlot < 4) return posSlot;
            int numDirectBits = (posSlot >> 1) - 1;
            uint dist = (uint)((2 | (posSlot & 1)) << numDirectBits);
            if (posSlot < EndPosModelIndex)
            {
                dist += (uint)BitTreeReverse(_rc, _posDecoders, (int)dist - posSlot, numDirectBits);
            }
            else
            {
                dist += _rc.DirectBits(numDirectBits - NumAlignBits) << NumAlignBits;
                dist += (uint)BitTreeReverse(_rc, _align, 0, NumAlignBits);
            }
            return (int)dist;
        }

        public byte[] Decode(long unpackSize)
        {
            // Выходной буфер целиком в памяти — он же служит словарём.
            byte[] outBuf = new byte[unpackSize > 0 ? unpackSize : 1 << 20];
            long outPos = 0;

            uint rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;
            int state = 0;
            int pbMask = (1 << _pb) - 1, lpMask = (1 << _lp) - 1;

            void Put(byte b)
            {
                if (outPos >= outBuf.Length) Array.Resize(ref outBuf, outBuf.Length * 2);
                outBuf[outPos++] = b;
            }

            while (true)
            {
                if (unpackSize >= 0 && outPos >= unpackSize) break;
                int posState = (int)(outPos & pbMask);

                if (_rc.Bit(ref _isMatch[(state << 4) + posState]) == 0)
                {
                    int prevByte = outPos > 0 ? outBuf[outPos - 1] : 0;
                    int litState = (int)(((outPos & lpMask) << _lc) + (prevByte >> (8 - _lc)));
                    int baseOfs = 0x300 * litState;
                    int symbol = 1;
                    if (state >= 7)
                    {
                        int matchByte = outBuf[outPos - rep0 - 1];
                        do
                        {
                            int matchBit = (matchByte >> 7) & 1;
                            matchByte <<= 1;
                            int bit = _rc.Bit(ref _literal[baseOfs + ((1 + matchBit) << 8) + symbol]);
                            symbol = (symbol << 1) | bit;
                            if (matchBit != bit) break;
                        } while (symbol < 0x100);
                    }
                    while (symbol < 0x100)
                        symbol = (symbol << 1) | _rc.Bit(ref _literal[baseOfs + symbol]);
                    Put((byte)(symbol - 0x100));
                    state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                    continue;
                }

                int len;
                if (_rc.Bit(ref _isRep[state]) != 0)
                {
                    if (outPos == 0) throw new InvalidDataException("LZMA: повреждён поток");
                    if (_rc.Bit(ref _isRepG0[state]) == 0)
                    {
                        if (_rc.Bit(ref _isRep0Long[(state << 4) + posState]) == 0)
                        {
                            state = state < 7 ? 9 : 11;
                            Put(outBuf[outPos - rep0 - 1]);
                            continue;
                        }
                    }
                    else
                    {
                        uint dist;
                        if (_rc.Bit(ref _isRepG1[state]) == 0)
                        {
                            dist = rep1;
                        }
                        else
                        {
                            if (_rc.Bit(ref _isRepG2[state]) == 0)
                            {
                                dist = rep2;
                            }
                            else
                            {
                                dist = rep3;
                                rep3 = rep2;
                            }
                            rep2 = rep1;
                        }
                        rep1 = rep0;
                        rep0 = dist;
                    }
                    len = _repLen.Decode(_rc, posState);
                    state = state < 7 ? 8 : 11;
                }
                else
                {
                    rep3 = rep2;
                    rep2 = rep1;
                    rep1 = rep0;
                    len = _len.Decode(_rc, posState);
                    state = state < 7 ? 7 : 10;
                    rep0 = (uint)DecodeDistance(len);
                    if (rep0 == 0xFFFFFFFF) break; // маркер конца потока
                    if (rep0 >= outPos || rep0 >= _dictSize)
                        throw new InvalidDataException("LZMA: дистанция за пределами словаря");
                }

                len += 2;
                if (unpackSize >= 0 && outPos + len > unpackSize)
                    throw new InvalidDataException("LZMA: данные длиннее заявленного размера");
                for (int i = 0; i < len; i++) Put(outBuf[outPos - rep0 - 1]);
            }

            if (outPos != outBuf.Length) Array.Resize(ref outBuf, (int)outPos);
            return outBuf;
        }
    }
}

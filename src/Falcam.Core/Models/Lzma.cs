using System.Buffers.Binary;

namespace Falcam.Core.Models;

/// <summary>
/// Unpacks LZMA, as its public specification describes it. BMS packs its 3D models with it, with the five
/// bytes of properties in front and without the size that usually follows them.
/// </summary>
internal static class Lzma
{
    private const int States = 12, Positions = 16, ProbabilityBits = 11, LengthProbabilities = 2 + 2 * Positions * 8 + 256;

    /// <summary>Unpacks exactly <paramref name="size"/> bytes.</summary>
    /// <exception cref="InvalidDataException">The data is damaged or too short.</exception>
    internal static byte[] Unpack(ReadOnlySpan<byte> data, int size)
    {
        if (data.Length < 10 || data[0] >= 9 * 5 * 5) throw Damaged();
        int literalContext = data[0] % 9, literalPosition = data[0] / 9 % 5, positionBits = data[0] / 45;
        var output = new byte[size];
        var range = new Range(data[5..]);

        ushort[] match = Fresh(States * Positions), rep = Fresh(States), rep0 = Fresh(States), rep1 = Fresh(States), rep2 = Fresh(States),
            rep0Long = Fresh(States * Positions), slots = Fresh(4 * 64), special = Fresh(128), align = Fresh(16),
            lengths = Fresh(LengthProbabilities), repLengths = Fresh(LengthProbabilities),
            literals = Fresh(0x300 << (literalContext + literalPosition));
        int state = 0, at = 0;
        int d0 = 0, d1 = 0, d2 = 0, d3 = 0;    // the last four distances, less one

        while (at < size)
        {
            int position = at & ((1 << positionBits) - 1);
            if (range.Bit(ref match[state * Positions + position]) == 0)
            {
                int before = at > 0 ? output[at - 1] : 0;
                int set = 0x300 * (((at & ((1 << literalPosition) - 1)) << literalContext) + (before >> (8 - literalContext)));
                int symbol = 1;
                if (state >= 7)
                {
                    // After a match, the byte it would have gone on with is a hint.
                    int hint = output[at - d0 - 1];
                    while (symbol < 0x100)
                    {
                        int expected = hint >> 7 & 1;
                        hint <<= 1;
                        int bit = range.Bit(ref literals[set + ((1 + expected) << 8) + symbol]);
                        symbol = symbol << 1 | bit;
                        if (bit != expected) break;
                    }
                }
                while (symbol < 0x100) symbol = symbol << 1 | range.Bit(ref literals[set + symbol]);
                output[at++] = (byte)symbol;
                state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                continue;
            }

            int length;
            if (range.Bit(ref rep[state]) == 0)
            {
                (d3, d2, d1) = (d2, d1, d0);
                length = Length(ref range, lengths, position);
                int slot = Tree(ref range, slots, Math.Min(length, 3) * 64, 6);
                d0 = slot;
                if (slot >= 4)
                {
                    int direct = (slot >> 1) - 1;
                    d0 = (2 | slot & 1) << direct;
                    if (slot < 14) d0 += Reverse(ref range, special, d0 - slot, direct);
                    else
                    {
                        d0 += range.Direct(direct - 4) << 4;
                        d0 += Reverse(ref range, align, 0, 4);
                        if (d0 == -1) break;    // the mark for the end
                    }
                }
                state = state < 7 ? 7 : 10;
            }
            else
            {
                if (range.Bit(ref rep0[state]) == 0)
                {
                    if (range.Bit(ref rep0Long[state * Positions + position]) == 0)
                    {
                        if (d0 >= at) throw Damaged();
                        output[at] = output[at - d0 - 1];
                        at++;
                        state = state < 7 ? 9 : 11;
                        continue;
                    }
                }
                else if (range.Bit(ref rep1[state]) == 0) (d0, d1) = (d1, d0);
                else if (range.Bit(ref rep2[state]) == 0) (d0, d1, d2) = (d2, d0, d1);
                else (d0, d1, d2, d3) = (d3, d0, d1, d2);
                length = Length(ref range, repLengths, position);
                state = state < 7 ? 8 : 11;
            }

            length += 2;
            if (d0 < 0 || d0 >= at || length > size - at) throw Damaged();
            // Byte by byte: source and target may overlap, which is how runs are written.
            for (int from = at - d0 - 1; length > 0; length--) output[at++] = output[from++];
        }
        return at == size ? output : throw Damaged();
    }

    private static ushort[] Fresh(int count)
    {
        var p = new ushort[count];
        Array.Fill(p, (ushort)(1 << ProbabilityBits - 1));
        return p;
    }

    private static int Length(ref Range range, ushort[] p, int position)
    {
        if (range.Bit(ref p[0]) == 0) return Tree(ref range, p, 2 + position * 8, 3);
        if (range.Bit(ref p[1]) == 0) return 8 + Tree(ref range, p, 2 + (Positions + position) * 8, 3);
        return 16 + Tree(ref range, p, 2 + 2 * Positions * 8, 8);
    }

    private static int Tree(ref Range range, ushort[] p, int start, int bits)
    {
        int m = 1;
        for (int i = 0; i < bits; i++) m = m << 1 | range.Bit(ref p[start + m]);
        return m - (1 << bits);
    }

    private static int Reverse(ref Range range, ushort[] p, int start, int bits)
    {
        int m = 1, value = 0;
        for (int i = 0; i < bits; i++)
        {
            int bit = range.Bit(ref p[start + m]);
            m = m << 1 | bit;
            value |= bit << i;
        }
        return value;
    }

    private static InvalidDataException Damaged() => new("The 3D model is damaged: it cannot be unpacked.");

    /// <summary>The range decoder: reads bits that are more or less likely.</summary>
    private ref struct Range
    {
        private readonly ReadOnlySpan<byte> _data;
        private uint _range = uint.MaxValue, _code;
        private int _at = 5;

        internal Range(ReadOnlySpan<byte> data)
        {
            _data = data;
            _code = BinaryPrimitives.ReadUInt32BigEndian(data[1..]);
        }

        internal int Bit(ref ushort probability)
        {
            uint bound = (_range >> ProbabilityBits) * probability;
            int bit;
            if (_code < bound)
            {
                _range = bound;
                probability += (ushort)((1 << ProbabilityBits) - probability >> 5);
                bit = 0;
            }
            else
            {
                _range -= bound;
                _code -= bound;
                probability -= (ushort)(probability >> 5);
                bit = 1;
            }
            Refill();
            return bit;
        }

        internal int Direct(int bits)
        {
            int value = 0;
            for (; bits > 0; bits--)
            {
                _range >>= 1;
                int bit = _code >= _range ? 1 : 0;
                if (bit == 1) _code -= _range;
                value = value << 1 | bit;
                Refill();
            }
            return value;
        }

        private void Refill()
        {
            if (_range >= 1u << 24) return;
            _range <<= 8;
            _code = _code << 8 | (_at < _data.Length ? _data[_at++] : throw Damaged());
        }
    }
}

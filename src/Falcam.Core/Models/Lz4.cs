using System.Buffers.Binary;

namespace Falcam.Core.Models;

/// <summary>
/// Unpacks LZ4, as its public specification describes it. BMS has single blocks; the frame around blocks is
/// what the BMS Blender plugin writes.
/// </summary>
internal static class Lz4
{
    private const uint Magic = 0x184D2204;

    /// <summary>Unpacks exactly <paramref name="size"/> bytes. Checksums are not looked at.</summary>
    /// <exception cref="InvalidDataException">The data is damaged or too short.</exception>
    internal static byte[] Unpack(ReadOnlySpan<byte> data, int size)
    {
        var output = new byte[size];
        int to = 0;
        try
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic) return Block(data, output, 0) == size ? output : throw Damaged();
            int flags = data[4];
            // Descriptor: flags, block size, then the whole size and a dictionary if the flags say so, and a check byte.
            int at = 7 + ((flags & 8) != 0 ? 8 : 0) + ((flags & 1) != 0 ? 4 : 0);
            while (to < size)
            {
                uint head = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
                at += 4;
                if (head == 0) break;
                int length = (int)(head & int.MaxValue);
                ReadOnlySpan<byte> block = data.Slice(at, length);
                if (head >> 31 == 1)
                {
                    block.CopyTo(output.AsSpan(to));
                    to += length;
                }
                else to = Block(block, output, to);
                at += length + ((flags & 16) != 0 ? 4 : 0);
            }
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { throw Damaged(); }
        return to == size ? output : throw Damaged();
    }

    private static int Block(ReadOnlySpan<byte> block, byte[] output, int to)
    {
        for (int at = 0; at < block.Length;)
        {
            int token = block[at++];
            int literals = Count(block, ref at, token >> 4);
            block.Slice(at, literals).CopyTo(output.AsSpan(to));
            (at, to) = (at + literals, to + literals);
            if (at == block.Length) break;    // the last sequence has no match

            int back = BinaryPrimitives.ReadUInt16LittleEndian(block[at..]);
            at += 2;
            if (back == 0 || back > to) throw Damaged();
            // Byte by byte: source and target may overlap.
            for (int length = Count(block, ref at, token & 15) + 4; length > 0; length--, to++) output[to] = output[to - back];
        }
        return to;
    }

    private static int Count(ReadOnlySpan<byte> block, ref int at, int count)
    {
        if (count < 15) return count;
        byte more;
        do count = checked(count + (more = block[at++])); while (more == 255);
        return count;
    }

    private static InvalidDataException Damaged() => new("The 3D model is damaged: it cannot be unpacked.");
}

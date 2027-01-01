using Falcam.Core.Models;
using Xunit;

namespace Falcam.Core.Tests.Models;

public class UnpackTests
{
    /// <summary>Packed by Python's lzma module, with the size taken out as BMS does.</summary>
    private const string Packed = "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";

    private static byte[] Plain() => [.. Enumerable.Range(0, 900).SelectMany(i => new[] { (byte)(i % 7), (byte)(i * i % 251), (byte)(i / 9) }),
        .. Enumerable.Repeat("FalCam "u8.ToArray(), 60).SelectMany(b => b), .. new byte[300]];

    [Fact]
    public void LzmaGivesBackWhatAnotherProgramPacked() => Assert.Equal(Plain(), Lzma.Unpack(Convert.FromBase64String(Packed), Plain().Length));

    [Fact]
    public void DamagedLzmaIsRefused()
    {
        byte[] good = Convert.FromBase64String(Packed);
        Assert.Throws<InvalidDataException>(() => Lzma.Unpack(good.AsSpan(0, good.Length / 2), Plain().Length));
        Assert.Throws<InvalidDataException>(() => Lzma.Unpack(new byte[4], 10));
        Assert.Throws<InvalidDataException>(() => Lzma.Unpack([255, .. good[1..]], Plain().Length));
        // Whatever the bytes say, it must not run on or leave its arrays.
        var random = new Random(4);
        for (int i = 0; i < 300; i++)
        {
            byte[] bad = [.. good];
            for (int k = 0; k < 4; k++) bad[random.Next(5, bad.Length)] = (byte)random.Next(256);
            Exception? e = Record.Exception(() => Lzma.Unpack(bad, Plain().Length));
            Assert.True(e is null or InvalidDataException, e?.ToString());
        }
    }

    /// <summary>A frame by hand: "abcd", then eight more from four back, then "xyz"; and a second block that is not packed.</summary>
    private static readonly byte[] Frame = [0x04, 0x22, 0x4D, 0x18, 0x60, 0x40, 0x00, 11, 0, 0, 0,
        0x44, (byte)'a', (byte)'b', (byte)'c', (byte)'d', 4, 0, 0x30, (byte)'x', (byte)'y', (byte)'z', 2, 0, 0, 0x80, (byte)'!', (byte)'?', 0, 0, 0, 0];

    [Fact]
    public void Lz4UnpacksAFrame() => Assert.Equal("abcdabcdabcdxyz!?"u8.ToArray(), Lz4.Unpack(Frame, 17));

    [Fact]
    public void DamagedLz4IsRefused()
    {
        Assert.Throws<InvalidDataException>(() => Lz4.Unpack(Frame, 18));
        Assert.Throws<InvalidDataException>(() => Lz4.Unpack(Frame, 9));
        Assert.Throws<InvalidDataException>(() => Lz4.Unpack(Frame.AsSpan(0, 15), 17));
        Assert.Throws<InvalidDataException>(() => Lz4.Unpack([.. Frame[..16], 9, 0, .. Frame[18..]], 17));
        Assert.Throws<InvalidDataException>(() => Lz4.Unpack(new byte[40], 17));
    }
}

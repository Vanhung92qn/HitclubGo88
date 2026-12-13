using System.Buffers.Binary;
using System.IO.Compression;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// A PNG reader of its own for the tests, sharing no code with <see cref="Platform.Core.Identity.PngEncoder"/>: it checks the
/// signature, every chunk's CRC (computed bit by bit, not from a table), IHDR, the chunk order and the inflated length, and gives
/// back the RGBA pixels. It reads only what the encoder must write: 8-bit RGBA, one IDAT, filter 0 on every row.
/// </summary>
internal static class PngReader
{
    public static (int Width, int Height, byte[] Rgba) Read(byte[] png)
    {
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(png.AsSpan(0, 8).SequenceEqual(signature), "PNG signature");

        var chunks = new List<(string Type, byte[] Data)>();
        var at = 8;
        while (at < png.Length)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at)));
            var typeAndData = png.AsSpan(at + 4, 4 + length);
            var stored = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length));
            var type = System.Text.Encoding.ASCII.GetString(typeAndData[..4]);
            Assert.True(BitwiseCrc32(typeAndData) == stored, $"CRC of the {type} chunk");
            chunks.Add((type, typeAndData[4..].ToArray()));
            at += 12 + length;
        }

        Assert.Equal(png.Length, at);
        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(c => c.Type));
        Assert.Empty(chunks[2].Data);

        var header = chunks[0].Data;
        Assert.Equal(13, header.Length);
        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
        Assert.Equal(new byte[] { 8, 6, 0, 0, 0 }, header[8..]);

        using var inflater = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress);
        using var rows = new MemoryStream();
        inflater.CopyTo(rows);
        var raw = rows.ToArray();
        var stride = width * 4;
        Assert.Equal(height * (stride + 1), raw.Length);

        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(0, raw[y * (stride + 1)]);
            raw.AsSpan((y * (stride + 1)) + 1, stride).CopyTo(rgba.AsSpan(y * stride));
        }

        return (width, height, rgba);
    }

    public static uint BitwiseCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
            }
        }

        return ~crc;
    }
}

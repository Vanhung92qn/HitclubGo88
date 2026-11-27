using System.Buffers.Binary;
using System.IO.Compression;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>Real pictures for the banner tests: a plain-colour PNG of any size (signature, IHDR, IDAT, IEND, each CRC right) and a JPEG's head.</summary>
public static class BannerPictures
{
    /// <summary>A PNG of <paramref name="width"/> × <paramref name="height"/>, one colour (<paramref name="shade"/> picks it, so two pictures differ).</summary>
    public static byte[] Png(int width, int height, byte shade = 40)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // RGB
        Chunk(output, "IHDR"u8, header);

        var row = new byte[1 + (3 * width)];
        for (var i = 1; i < row.Length; i++)
        {
            row[i] = shade;
        }

        using (var raw = new MemoryStream())
        {
            using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            {
                for (var y = 0; y < height; y++)
                {
                    zlib.Write(row);
                }
            }

            Chunk(output, "IDAT"u8, raw.ToArray());
        }

        Chunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    /// <summary>A JPEG's head as a decoder reads its size: SOI, an APP0, a baseline SOF0 of <paramref name="width"/> × <paramref name="height"/>, EOI.</summary>
    public static byte[] Jpeg(int width, int height, bool progressive = false)
    {
        using var output = new MemoryStream();
        output.Write([0xFF, 0xD8]);
        output.Write([0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]);
        output.Write([0xFF, progressive ? (byte)0xC2 : (byte)0xC0, 0x00, 0x11, 0x08]);
        output.Write([(byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width]);
        output.Write([0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01]);
        output.Write([0xFF, 0xD9]);
        return output.ToArray();
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> kind, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        output.Write(kind);
        output.Write(data);

        var crc = Crc(Crc(0xFFFFFFFFu, kind), data) ^ 0xFFFFFFFFu;
        Span<byte> sum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(sum, crc);
        output.Write(sum);
    }

    // PNG's CRC-32 (ISO 3309, reflected 0xEDB88320), bit by bit: a test helper, no package for it.
    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc;
    }
}

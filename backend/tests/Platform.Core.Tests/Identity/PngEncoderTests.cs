using Platform.Core.Identity;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// The hand-written PNG reads back, by a reader of its own (<see cref="PngReader"/>), as exactly the pixels it was given: signature,
/// every chunk's CRC, IHDR, chunk order, inflated length, filter bytes. The compressed bytes are not pinned: they may differ between
/// runtimes' zlib, the pixels never do.
/// </summary>
public sealed class PngEncoderTests
{
    [Fact]
    public void Its_CRC_is_the_one_PNG_names()
    {
        // The check value of CRC-32/ISO-HDLC.
        Assert.Equal(0xCBF43926u, PngEncoder.Crc32("123456789"u8));
        Assert.Equal(0u, PngEncoder.Crc32([]));
    }

    [Fact]
    public void A_picture_reads_back_as_the_pixels_it_was_given()
    {
        const int width = 7;
        const int height = 3;
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i++)
        {
            rgba[i] = (byte)((i * 37) + 11);
        }

        var png = PngEncoder.EncodeRgba(width, height, rgba);

        var (readWidth, readHeight, pixels) = PngReader.Read(png);
        Assert.Equal((width, height), (readWidth, readHeight));
        Assert.Equal(rgba, pixels);
    }

    [Fact]
    public void Pixels_of_another_size_are_refused()
    {
        Assert.Throws<ArgumentException>(() => PngEncoder.EncodeRgba(2, 2, new byte[15]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PngEncoder.EncodeRgba(0, 2, []));
    }
}

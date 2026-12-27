using System.Security.Cryptography;
using Platform.Core.Identity;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// The captcha image (option A2, the owner 2026-12-13): 200 × 50, transparent, the answer's symbols drawn solid. A fixed source paints
/// the same pixels on every machine — the golden hash is of the RGBA pixels, never of the PNG bytes, whose compression may differ
/// between runtimes — and every symbol of the table draws in both its forms.
/// </summary>
public sealed class CaptchaPainterTests
{
    /// <summary>SHA-256 of the RGBA pixels of "k7mw" from <c>FixedCaptchaRandom(11)</c>. A change to the painter or to the glyph data changes it.</summary>
    private const string GoldenPixels = "ecb4f11911fc1f33b645a076d0266687befa364b82f2b63e5958c373c870d6f5";

    [Fact]
    public void A_fixed_source_paints_the_golden_pixels_and_the_PNG_carries_them()
    {
        var rgba = CaptchaPainter.PaintRgba("k7mw", new FixedCaptchaRandom(11));
        var png = CaptchaPainter.Png("k7mw", new FixedCaptchaRandom(11));

        Assert.Equal(GoldenPixels, Convert.ToHexStringLower(SHA256.HashData(rgba)));
        var (width, height, pixels) = PngReader.Read(png);
        Assert.Equal((CaptchaPainter.Width, CaptchaPainter.Height), (width, height));
        Assert.Equal((200, 50), (width, height));
        Assert.Equal(rgba, pixels);
    }

    [Fact]
    public void The_same_source_paints_the_same_image_and_another_source_another()
    {
        var once = CaptchaPainter.PaintRgba("k7mw", new FixedCaptchaRandom(23));
        var again = CaptchaPainter.PaintRgba("k7mw", new FixedCaptchaRandom(23));
        var other = CaptchaPainter.PaintRgba("k7mw", new FixedCaptchaRandom(24));

        Assert.Equal(once, again);
        Assert.NotEqual(once, other);
    }

    [Fact]
    public void The_background_is_transparent_and_the_symbols_solid()
    {
        var rgba = CaptchaPainter.PaintRgba("a2b3", new FixedCaptchaRandom(37));
        var alphas = Enumerable.Range(0, rgba.Length / 4).Select(i => rgba[(i * 4) + 3]).ToList();

        Assert.True(alphas.Count(a => a == 0) > alphas.Count / 2, "most of the image is transparent");
        Assert.True(alphas.Count(a => a == 255) > 300, "the symbols' cores are opaque");
        // A transparent pixel carries no colour.
        Assert.All(Enumerable.Range(0, rgba.Length / 4).Where(i => rgba[(i * 4) + 3] == 0), i => Assert.Equal(0, rgba[i * 4] | rgba[(i * 4) + 1] | rgba[(i * 4) + 2]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Every_symbol_draws_in_each_of_its_forms(int draw)
    {
        // NextBelow(2) == 0 draws a letter in upper case: a constant 0 draws every letter upper, 1 every letter lower.
        foreach (var symbol in CaptchaAlphabet.Symbols)
        {
            var rgba = CaptchaPainter.PaintRgba(new string(symbol, 4), new ConstantCaptchaRandom(draw));
            Assert.True(Enumerable.Range(0, rgba.Length / 4).Count(i => rgba[(i * 4) + 3] == 255) > 200, $"{symbol} drawn");
        }
    }

    [Theory]
    [InlineData("K7MW")]
    [InlineData("k7m0")]
    [InlineData("k7m")]
    public void Only_a_folded_answer_is_drawn(string answer) =>
        Assert.Throws<ArgumentException>(() => CaptchaPainter.PaintRgba(answer, new FixedCaptchaRandom(1)));

    /// <summary>SHA-256 of the RGBA pixels of the colour puzzle below from <c>FixedCaptchaRandom(11)</c>.</summary>
    private const string GoldenColourPixels = "d19bb4473bb9a96fd135bfd5e33f8f3e0bf74a3ece5c859e4afe8161e0e48c36";

    [Fact]
    public void The_colour_kind_paints_six_symbols_in_the_two_colours_it_names_and_nothing_else_in_them()
    {
        var puzzle = Coloured();
        var rgba = CaptchaPainter.PaintRgba(puzzle, new FixedCaptchaRandom(11));

        // The two colours of the image are there in quantity; the two it does not hold are nowhere. The image is fixed, so this
        // cannot flake: a blend of these two and the grey of the waves and dots reaches neither of the others.
        Assert.True(Pixels(rgba, 0.10, 0.65, 0.18) > 150, "the asked colour is painted");
        Assert.True(Pixels(rgba, 0.85, 0.12, 0.12) > 150, "the other colour is painted");
        Assert.Equal(0, Pixels(rgba, 0.15, 0.40, 0.95));
        Assert.Equal(0, Pixels(rgba, 0.65, 0.20, 0.80));

        // Six symbols, one in each sixth of the frame.
        for (var band = 0; band < CaptchaPuzzle.ColouredLength; band++)
        {
            var from = band * (CaptchaPainter.Width / CaptchaPuzzle.ColouredLength);
            var to = from + (CaptchaPainter.Width / CaptchaPuzzle.ColouredLength);
            var ink = Enumerable.Range(0, CaptchaPainter.Height)
                .SelectMany(y => Enumerable.Range(from, to - from).Select(x => (y * CaptchaPainter.Width) + x))
                .Count(i => rgba[(i * 4) + 3] == 255);
            Assert.True(ink > 20, $"a symbol stands in the band {from}-{to} ({ink} opaque pixels)");
        }
    }

    [Fact]
    public void A_fixed_source_paints_the_golden_pixels_of_the_colour_kind()
    {
        var rgba = CaptchaPainter.PaintRgba(Coloured(), new FixedCaptchaRandom(11));
        var png = CaptchaPainter.Png(Coloured(), new FixedCaptchaRandom(11));

        Assert.Equal(GoldenColourPixels, Convert.ToHexStringLower(SHA256.HashData(rgba)));
        var (width, height, pixels) = PngReader.Read(png);
        Assert.Equal((200, 50), (width, height));
        Assert.Equal(rgba, pixels);
    }

    /// <summary>"k7mwd3" with the first, fourth and sixth symbols green — the colour asked — and the rest red.</summary>
    private static CaptchaPuzzle Coloured() =>
        CaptchaPuzzle.Coloured(
            "k7mwd3",
            [CaptchaColour.Green, CaptchaColour.Red, CaptchaColour.Red, CaptchaColour.Green, CaptchaColour.Red, CaptchaColour.Green],
            CaptchaColour.Green);

    /// <summary>How many pixels carry exactly this colour, however the painter rounded it.</summary>
    private static int Pixels(byte[] rgba, double r, double g, double b)
    {
        var (red, green, blue) = (Byte(r), Byte(g), Byte(b));
        return Enumerable.Range(0, rgba.Length / 4)
            .Count(i => rgba[i * 4] == red && rgba[(i * 4) + 1] == green && rgba[(i * 4) + 2] == blue && rgba[(i * 4) + 3] > 0);

        static byte Byte(double value) => (byte)Math.Round(value * 255);
    }
}

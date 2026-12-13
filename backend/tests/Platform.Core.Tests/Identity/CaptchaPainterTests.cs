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
}

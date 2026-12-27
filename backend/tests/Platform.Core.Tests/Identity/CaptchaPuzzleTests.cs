using Platform.Core.Identity;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// The two kinds of captcha (package 3a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7): the plain four symbols, all typed, and the colour
/// kind's six in two named colours, of which the two or three of the colour the label names are typed. The share picks a kind and
/// nothing else — no share makes a captcha that can be answered without reading the image.
/// </summary>
public sealed class CaptchaPuzzleTests
{
    [Fact]
    public void The_plain_kind_draws_four_symbols_and_asks_for_all_of_them()
    {
        var puzzle = CaptchaPuzzle.Plain("k7mw");

        Assert.Equal("k7mw", puzzle.Drawn);
        Assert.Equal("k7mw", puzzle.Answer);
        Assert.Empty(puzzle.Colours);
        Assert.Null(puzzle.Ask);
        Assert.Equal("Nhập các ký tự bên dưới", puzzle.Message);
    }

    [Theory]
    [InlineData("k7m")]
    [InlineData("k7mwd")]
    [InlineData("K7MW")]
    [InlineData("k0mw")]
    [InlineData(null)]
    public void The_plain_kind_draws_nothing_else(string? drawn) => Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Plain(drawn!));

    [Fact]
    public void The_colour_kind_asks_for_the_symbols_of_the_colour_it_names()
    {
        var colours = new[]
        {
            CaptchaColour.Red, CaptchaColour.Green, CaptchaColour.Red, CaptchaColour.Green, CaptchaColour.Red, CaptchaColour.Red,
        };

        var puzzle = CaptchaPuzzle.Coloured("k7mwd3", colours, CaptchaColour.Green);

        Assert.Equal("k7mwd3", puzzle.Drawn);
        Assert.Equal("7w", puzzle.Answer);
        Assert.Equal(CaptchaColour.Green, puzzle.Ask);
        Assert.Equal(colours, puzzle.Colours);
        Assert.Equal("Hãy nhập các ký tự màu xanh lá", puzzle.Message);
    }

    [Fact]
    public void A_colour_captcha_is_six_symbols_in_two_colours_of_which_two_or_three_are_asked()
    {
        var three = new[]
        {
            CaptchaColour.Blue, CaptchaColour.Blue, CaptchaColour.Red, CaptchaColour.Blue, CaptchaColour.Red, CaptchaColour.Red,
        };
        var one = (CaptchaColour[])three.Clone();
        one[0] = CaptchaColour.Red;
        one[1] = CaptchaColour.Red;
        one[3] = CaptchaColour.Red;
        var four = (CaptchaColour[])three.Clone();
        four[5] = CaptchaColour.Blue;
        var three2 = (CaptchaColour[])three.Clone();
        three2[0] = CaptchaColour.Green;

        Assert.Equal("k7w", CaptchaPuzzle.Coloured("k7mwd3", three, CaptchaColour.Blue).Answer);
        // Five symbols: not this kind.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd", three[..5], CaptchaColour.Blue));
        // A symbol out of the table.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd0", three, CaptchaColour.Blue));
        // A colour for every symbol.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd3", three[..5], CaptchaColour.Blue));
        // One symbol asked, or four: too easy, or the colour says nothing.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd3", one, CaptchaColour.Blue));
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd3", four, CaptchaColour.Blue));
        // Three colours in one image.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd3", three2, CaptchaColour.Blue));
        // A colour the image does not carry.
        Assert.Throws<ArgumentException>(() => CaptchaPuzzle.Coloured("k7mwd3", three, CaptchaColour.Purple));
    }

    [Fact]
    public void A_share_of_nothing_draws_the_plain_kind_alone_and_a_share_of_all_the_colour_kind()
    {
        Assert.All(Draw(0, 200), puzzle => Assert.Null(puzzle.Ask));
        Assert.All(Draw(100, 200), puzzle => Assert.NotNull(puzzle.Ask));
    }

    [Fact]
    public void Half_and_half_draws_both_kinds()
    {
        var kinds = Draw(50, 1000).Count(puzzle => puzzle.Ask is not null);

        // 1000 draws at one half: fewer than 400 or more than 600 is about one run in ten million.
        Assert.InRange(kinds, 400, 600);
    }

    [Fact]
    public void Whatever_the_share_the_captcha_must_still_be_read_off_the_image()
    {
        foreach (var share in (int[])[0, 1, 17, 50, 83, 99, 100])
        {
            foreach (var puzzle in Draw(share, 60))
            {
                Assert.InRange(puzzle.Answer.Length, CaptchaAlphabet.LeastTyped, CaptchaAlphabet.MostTyped);
                Assert.Equal(puzzle.Answer, CaptchaAlphabet.Fold(puzzle.Answer));
                Assert.True(CaptchaAlphabet.AreSymbols(puzzle.Drawn));
                Assert.NotEqual(string.Empty, puzzle.Message);
                if (puzzle.Ask is { } ask)
                {
                    Assert.Equal(CaptchaPuzzle.ColouredLength, puzzle.Drawn.Length);
                    Assert.Equal(2, puzzle.Colours.Distinct().Count());
                    Assert.InRange(puzzle.Colours.Count(colour => colour == ask), CaptchaPuzzle.LeastAsked, CaptchaPuzzle.MostAsked);
                    Assert.Equal(new string([.. puzzle.Drawn.Where((_, i) => puzzle.Colours[i] == ask)]), puzzle.Answer);
                    Assert.Equal(CaptchaPuzzle.ColouredMessagePrefix + CaptchaPuzzle.Word(ask), puzzle.Message);
                }
                else
                {
                    Assert.Equal(puzzle.Drawn, puzzle.Answer);
                }
            }
        }
    }

    [Fact]
    public void No_image_holds_two_colours_that_read_alike()
    {
        // "xanh" is green and blue alike in speech, and "đỏ" beside "tím" is a shade apart: neither pair may share an image.
        var alike = new[] { (CaptchaColour.Green, CaptchaColour.Blue), (CaptchaColour.Red, CaptchaColour.Purple) };

        foreach (var puzzle in Draw(100, 500))
        {
            var pair = puzzle.Colours.Distinct().Order().ToList();
            Assert.DoesNotContain(alike, both => pair.Contains(both.Item1) && pair.Contains(both.Item2));
        }
    }

    [Fact]
    public void Every_colour_has_a_word_and_comes_up()
    {
        var seen = Draw(100, 500).Select(puzzle => puzzle.Ask!.Value).Distinct().Order().ToList();

        Assert.Equal<IEnumerable<CaptchaColour>>(Enum.GetValues<CaptchaColour>().Order(), seen);
        Assert.All(Enum.GetValues<CaptchaColour>(), colour => Assert.NotEqual(string.Empty, CaptchaPuzzle.Word(colour)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptchaPuzzle.Word((CaptchaColour)9));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void A_share_that_is_no_percentage_is_refused(int share) => Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaKinds(share));

    private static List<CaptchaPuzzle> Draw(int share, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => CaptchaPuzzle.New(new CaptchaKinds(share)))];
}

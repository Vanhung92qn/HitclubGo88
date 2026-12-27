using Platform.Core.Identity;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// The captcha's answers (the owner, 2026-12-13): symbols of a folded table — a letter left out is left out in both cases, no 0 1 i l
/// o — typed in either case. Four of them in the plain kind, two or three in the colour kind (package 3a).
/// </summary>
public sealed class CaptchaAlphabetTests
{
    [Fact]
    public void The_table_is_23_letters_and_the_digits_2_to_9_none_that_reads_like_another()
    {
        Assert.Equal(31, CaptchaAlphabet.Symbols.Length);
        Assert.Equal(31, CaptchaAlphabet.Symbols.Distinct().Count());
        Assert.Equal("23456789", string.Concat(CaptchaAlphabet.Symbols.Where(char.IsAsciiDigit)));
        Assert.Equal(23, CaptchaAlphabet.Symbols.Count(char.IsAsciiLetterLower));
        Assert.All("01ilo", c => Assert.DoesNotContain(c, CaptchaAlphabet.Symbols));
        Assert.Equal(4, CaptchaAlphabet.Length);
        Assert.Equal((2, 4), (CaptchaAlphabet.LeastTyped, CaptchaAlphabet.MostTyped));
        Assert.True(CaptchaAlphabet.AreSymbols(CaptchaAlphabet.Symbols));
        Assert.All(["", "k7mW", "k0", "k mw", null], (string? text) => Assert.False(CaptchaAlphabet.AreSymbols(text)));
    }

    [Theory]
    [InlineData("k7mw", "k7mw")]
    [InlineData("K7MW", "k7mw")]
    [InlineData("kD5j", "kd5j")]
    [InlineData(" k7mw ", "k7mw")]
    // The colour kind asks for the two or three symbols of one colour.
    [InlineData("k7m", "k7m")]
    [InlineData("K7", "k7")]
    [InlineData(" Km ", "km")]
    [InlineData("k", null)]
    [InlineData("k7mw2", null)]
    [InlineData("k0mw", null)]
    [InlineData("kOmw", null)]
    [InlineData("kLmw", null)]
    [InlineData("kImw", null)]
    [InlineData("k mw", null)]
    [InlineData("ｋ7mw", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void What_was_typed_folds_to_an_answer_or_to_nothing(string? typed, string? folded) =>
        Assert.Equal(folded, CaptchaAlphabet.Fold(typed));

    [Fact]
    public void New_answers_are_folded_and_draw_every_symbol()
    {
        var answers = Enumerable.Range(0, 1000).Select(_ => CaptchaAlphabet.NewAnswer()).ToList();

        Assert.All(answers, answer => Assert.Equal(answer, CaptchaAlphabet.Fold(answer)));
        // 4000 draws of 31 symbols: one never drawn would be a broken table (odds of it by chance: about 1e-55).
        Assert.Equal(CaptchaAlphabet.Symbols.Order(), answers.SelectMany(a => a).Distinct().Order());
    }
}

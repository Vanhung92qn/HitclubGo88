using System.Text.Json.Nodes;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>What Tài Xỉu's requests read from their body, as the client writes it (docs/HOP-DONG-TAI-XIU.md §2).</summary>
public sealed class TaiXiuRequestsTests
{
    [Theory]
    [InlineData("""{"L":500,"S":0,"aid":1}""", true, 0, 500)]
    [InlineData("""{"L":12,"S":24,"aid":1}""", true, 24, 12)]
    [InlineData("""{"L":100000,"S":0,"aid":1}""", true, 0, TaiXiuClassicBetHistoryCommand.MaxItems)]
    [InlineData("""{"L":0,"S":0,"aid":1}""", false, 0, 0)]
    [InlineData("""{"L":-1,"S":0,"aid":1}""", false, 0, 0)]
    [InlineData("""{"L":500,"S":-1,"aid":1}""", false, 0, 0)]
    [InlineData("""{"L":500,"S":4294967296,"aid":1}""", false, 0, 0)]
    [InlineData("""{"L":500,"S":0,"aid":2}""", false, 0, 0)]
    [InlineData("""{"L":"500","S":0,"aid":1}""", false, 0, 0)]
    [InlineData("""{"S":0,"aid":1}""", false, 0, 0)]
    public void The_bet_history_reads_its_page_and_never_more_than_500_rounds(string body, bool read, int skip, int take)
    {
        var served = TaiXiuClassicBetHistoryCommand.TryReadPage(JsonNode.Parse(body)!.AsObject(), out var skipped, out var taken);

        Assert.Equal((read, skip, take), (served, skipped, taken));
    }

    /// <summary>
    /// Review P5.6, N-8, and round 2, NR-5: what the client's chat box shows as one line of text — the line as it is stored
    /// and told (the same, but for a tab), or nothing when it is dropped. Characters are given by their code, in UTF-16
    /// units: a control character, a byte-order mark or a zero-width space does not show in a source file.
    /// </summary>
    [Theory]
    [InlineData("tài đi", "tài đi")]
    [InlineData(" tài ", " tài ")]
    [InlineData("😀", "😀")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("a\nb", null)]
    [InlineData("a\rb", null)]
    [InlineData("a|0x0000|b", null)]
    [InlineData("a|0x001B|b", null)]
    [InlineData("a|0x007F|b", null)]
    [InlineData("a|0x0085|b", null)]
    [InlineData("a|0x2028|b", null)]
    [InlineData("a|0x2029|b", null)]
    [InlineData("|0xFEFF|", null)]
    [InlineData(" |0xFEFF||0x00A0||0x3000| ", null)]
    [InlineData("a|0xFEFF|b", "a|0xFEFF|b")]
    [InlineData("a|0x00A0|b", "a|0x00A0|b")]
    [InlineData("|0xD83D||0xDE00|", "|0xD83D||0xDE00|")]
    // Blank although neither white space nor trimmed by the client: format characters — the zero-width space and
    // joiners, the word joiner, the soft hyphen, a tag above U+FFFF — and the fillers.
    [InlineData("|0x200B|", null)]
    [InlineData("|0x200B||0x200C||0x200D||0x2060||0x00AD|", null)]
    [InlineData("|0xDB40||0xDC20|", null)]
    [InlineData("|0x3164|", null)]
    [InlineData("|0x115F||0x1160|", null)]
    [InlineData("|0xFFA0|", null)]
    [InlineData("|0x2800|", null)]
    [InlineData(" |0x2800||0x200B||0x00A0| ", null)]
    // Inside a line that shows, they pass: a joiner makes an emoji or a Vietnamese syllable.
    [InlineData("a|0x200D|b", "a|0x200D|b")]
    [InlineData("a|0x2800|b", "a|0x2800|b")]
    [InlineData("|0x3164|a", "|0x3164|a")]
    // Nothing visible in it (the narrator's second batch, N2R-6): marks with nothing under them — a variation selector,
    // fifty of them, the grapheme joiner, a Khmer inherent vowel, an accent alone —, a tag, default-ignorables nobody was
    // assigned, a non-character, a private-use code point; and none of them makes a line of white space one.
    [InlineData("|0xFE0F|", null)]
    [InlineData("|0xFE0F||0xFE0F||0xFE0F|", null)]
    [InlineData("|0x034F|", null)]
    [InlineData("|0x17B5|", null)]
    [InlineData("|0x0301|", null)]
    [InlineData("|0xDB40||0xDC80|", null)]
    [InlineData("|0x2065|", null)]
    [InlineData("|0xFFF0|", null)]
    [InlineData("|0xFFFF|", null)]
    [InlineData("|0xE000|", null)]
    [InlineData(" |0xFE0F||0x200B| ", null)]
    // With something visible they pass: an emoji and its selector, a keycap, a family, Vietnamese written decomposed —
    // two marks on a letter, three at the most.
    [InlineData("|0x2764||0xFE0F|", "|0x2764||0xFE0F|")]
    [InlineData("1|0xFE0F||0x20E3|", "1|0xFE0F||0x20E3|")]
    [InlineData("|0xD83D||0xDC68||0x200D||0xD83D||0xDC69|", "|0xD83D||0xDC68||0x200D||0xD83D||0xDC69|")]
    [InlineData("vie|0x0323||0x0302|t", "vie|0x0323||0x0302|t")]
    [InlineData("a|0x0301||0x0301||0x0301|", "a|0x0301||0x0301||0x0301|")]
    [InlineData("a|0x0301||0x0301||0x0301|b|0x0301||0x0301||0x0301|", "a|0x0301||0x0301||0x0301|b|0x0301||0x0301||0x0301|")]
    // More than three marks in a row is a pile on one letter — and a joiner between them does not make it two.
    [InlineData("a|0x0301||0x0301||0x0301||0x0301|", null)]
    [InlineData("a|0x0301||0x0301||0x200D||0x0301||0x0301|", null)]
    [InlineData("a|0x0301||0x0301||0xFE0F||0x20E3|", null)]
    // A control that turns the text around: every embedding, override and isolate — and not their neighbours.
    [InlineData("|0x202E|aaa", null)]
    [InlineData("a|0x202A|b", null)]
    [InlineData("a|0x202B|b", null)]
    [InlineData("a|0x202C|b", null)]
    [InlineData("a|0x202D|b", null)]
    [InlineData("a|0x2066|b", null)]
    [InlineData("a|0x2067|b", null)]
    [InlineData("a|0x2068|b", null)]
    [InlineData("a|0x2069|b", null)]
    [InlineData("a|0x202F|b", "a|0x202F|b")]
    [InlineData("a|0x2065|b", "a|0x2065|b")]
    [InlineData("a|0x206A|b", "a|0x206A|b")]
    [InlineData("a|0x200E|b", "a|0x200E|b")]
    // A tab is a space; a line of tabs is a line of spaces.
    [InlineData("a\tb", "a b")]
    [InlineData("\ttài\t", " tài ")]
    [InlineData("\t\t", null)]
    public void A_chat_line_is_stored_as_one_the_clients_box_can_show_as_a_line_of_text_or_dropped(string written, string? stored)
    {
        Assert.Equal(stored is null ? null : Characters(stored), TaiXiuChatCommand.Line(Characters(written)));
    }

    /// <summary>
    /// The default-ignorable code points, as Unicode 16.0.0 lists them (DerivedCoreProperties-16.0.0.txt, the ranges that
    /// touch merged): the table the blank rule reads, pinned — 4,174 code points in ranges that ascend and do not touch.
    /// </summary>
    [Fact]
    public void The_default_ignorable_code_points_are_those_of_Unicode_16()
    {
        (int First, int Last)[] unicode16 =
        [
            (0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5), (0x180B, 0x180F),
            (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0x3164, 0x3164), (0xFE00, 0xFE0F), (0xFEFF, 0xFEFF),
            (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF),
        ];

        Assert.Equal(unicode16, TaiXiuChatCommand.DefaultIgnorable);
        Assert.Equal(4_174, TaiXiuChatCommand.DefaultIgnorable.Sum(range => range.Last - range.First + 1));
        Assert.All(
            TaiXiuChatCommand.DefaultIgnorable.Zip(TaiXiuChatCommand.DefaultIgnorable.Skip(1)),
            pair => Assert.True(pair.First.Last + 1 < pair.Second.First, $"U+{pair.First.Last:X4} and U+{pair.Second.First:X4} touch or descend."));
    }

    /// <summary>The text with each <c>|0x....|</c> replaced by the UTF-16 unit of that code.</summary>
    private static string Characters(string text) =>
        string.Concat(text.Split('|').Select(part =>
            part.StartsWith("0x", StringComparison.Ordinal) ? ((char)Convert.ToInt32(part, 16)).ToString() : part));
}

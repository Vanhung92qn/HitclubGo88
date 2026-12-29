using System.Text;
using System.Text.RegularExpressions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// What the card-game bots say (<see cref="CardBotLines"/>; docs/THIET-KE-BOT-GAME-BAI.md §13), of every topic at every one of the ten games:
/// lines a player's own box could have sent, that the client shows — none of its quick lines, none its filter hides —, and that carry the
/// amount and the count they are about.
/// </summary>
public sealed class CardBotLinesTests
{
    private static readonly int[] Games = [6, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001];

    /// <summary>
    /// The quick lines of the ten games' chat boxes, alike in both portals' clients (<c>getListChatDefaultText</c>; of Go88's: T606/GameController.ts:883,
    /// catte T017:553, caorua's is empty, lieng T585:194, maubinh T598:1691, phom T646:146, poker T650:1392 and xito T771:1519, samlocremake T670:175,
    /// tldl T736:181 and tlmnremake T738:190).
    /// </summary>
    private static readonly string[] ClientLines =
    [
        "Đánh lẹ đi pa", "Heo đâu, heo đâu", "Giết cóng mấy chú", "Xui vl", "Thúi heo nè", "Nuôi heo hả cưng", "Mình anh chấp hết", "Tới Trắng nè", "Thắng rồi yeah yeah",
        "Nhanh nào, nhà bao việc.", "Suy nghĩ lâu thế.", "Thiệp đi, A đây.", "Bài chúa rồi.", "Bài bé vl.", "Méo có bài chặn.", "Thiệp hết đi mấy bé.", "K là to à? A đây kk",
        "Xét bài.", "Đánh con to nhất đi.", "Ăn hết.", "Xin 1 ván ăn trắng.",
        "Nhanh đi, nhanh đi", "Úp bài là thông minh đó", "Thôi rồi ông Giáo ạ", "Nó lộn xào đó ae", "Đệch! Bài tốt vậy pa", "Đen như mõm chó", "Cương không lại anh đâu, úp bài đi",
        "ĐM 9 nút gặp Liêng", "Cảm ơn mấy chú đã theo NHẸ :))", "Úp bài đi mấy chú", "Ấm rồi, ấm rồi", "1-2 điểm bước đều", "Chơi tới luôn đê", "Méo lên được Liêng", "Thôi xong",
        "Ngon thì bơi vào đây", "Hên đó con tó", "Câu hay đó ông bạn",
        "Binh không cần suy nghĩ", "Sập chết các chú", "Cù lũ tàng hình rồi", "Tèn tén tèn tennnnnn", "Bài này bán nhà luôn", "Toang rồi Ông Giáo ạ!", "Thùng phá sảnh NHỎ thôi mà",
        "Vậy mà nó méo Sập", "Chi cuối cứu cả Làng", "Suy nghĩ lâu nhỉ", "Bài thế này thì chịu", "Mấy chú còn non và xanh lắm.", "Hôm nay không may rồi", "Chia bài đen thế",
        "Bài đẹp vô đối", "Xếp bài đúng ngu", "Xếp đỉnh vãi",
        "Đánh đi chờ chi", "Dễ Ù vê lù", "Hôm nay đen quá", "Đánh chị câu em :)", "Trời không thương", "Đã móm còn bị ăn Chốt.", "Ngon vãi", "Để xem mày cười bao lâu",
        "Bus cây tốt đi mài!", "Đánh nhanh đi chú", "Câu trúng ao cá", "Ù đầu đau cuối", "To tẫn, nhỏ gửi, giữa đợi ù", "Đi câu gẫy cần", "Dốt đánh 1, dại dột đánh 2", "Ù nào Ù nào",
        "Đánh ngu như bò", "Cảm ơn cây chốt",
        "Nghĩ gì lâu thế cha ??", "Chống tao chỉ có chếttt :)))))", "Thua hoài, chắc tao chếttt", "Chơi vui không quạu nha!", "Tất tay mất ngay tạ thóc", "Ván này ra đảo rồi",
        "Tuổi gì sánh với tao ván này", "Tao nhìn mà tao tứcccc", "Tới luôn bác tài ơiiiiiiiii", "Câu đúng ao cá. :))", "Méo tin được", "Thích thì nhích", "Bài xấu quá",
        "Bài này tố thì có bán nhà!", "Đỏ thôi đen quên đi", "Cưng thích a khô máu với cưng", "Nhẹ tay thôi ae!",
        "Đánh lẹ đi còn đợi gì nữa?", "Sâm này ai ngon chặn đi", "Rồi đi bán muối luôn", "Cho e húp ván này nha :))", "Chơi hay nghỉ đây", "Ây da bài mạnh ta", "Bài này chấp hết nhé!",
        "Đậu xanh bài toàn rác", "Bác lại 'nhẹ' tay nữa rồi", "Không đánh thì bỏ lượt deee", "Bài chú mạnh nhưng anh rất tiếc", "Tưởng ngon.. ai dè.. Đau vl", "Thật không thể tin nổi",
        "Ai khóc cho nỗi đau này", "Đen hết nói", "Hôm nay chơi lớn nè!", "Đánh lẹ đi còn chơi ván khác", "Vâng, em xin",
        "Đánh nhanh đê.", "Bài to khiếp", "Không xong rồi đại vương ơi", "Đút ngay 3 bích chén ngay con gà", "Bài toàn thiếu nhi", "Thốn vãi", "Hàng đâu hết rồi ta",
        "Bài tốt đánh dốt cũng thua. :)", "Đánh hay đánh tiếp đi chú", "Nhanh đi cha nội", "Moá lại thua nữa", "Heo cả đàn", "Ôi cái cuộc đời", "Cây này đúng nhọ",
        "Nghĩ thật lâu, đánh thật ngu", "Nhớ bài hay thế",
    ];

    /// <summary>
    /// What the client takes for a digit in a line, one pattern a digit (CheckContentChatInvalid.ts, <c>getRegexByType</c>), read on the line's words
    /// without their marks — which its patterns list one by one — and never fewer than it finds ("BAY" is a 3 to it and a 7, "bay" a 7 alone).
    /// Seven found in one line, figures included, and it hides the line and all its writer says for ten minutes.
    /// </summary>
    private static readonly Regex[] ClientDigits =
    [
        new(@"[^0-9a-z]o\s?[tbs ]|(k+\.*h+\.*[o0]+\.*n?\.*[g9q])+|k+\.*[o0g9q]+|h+\.*[o0]+\.*[kg9q]+|[^0-9a-z]n+[^0-9a-z]*[o0]+[^oa-z]|z+\.*[e3]+\.*r+\.*[o0]+"),
        new(@"m+\.*[o0]+\.*[t|7]+|[o0]+\.*n+\.*[e3]+"),
        new(@"h+\.*[a4]+\.*[ij|l]+|[t|7]+\.*w+\.*[o0]+|[t|7]+\.*[o0u]+"),
        new(@"[bp8]+\.*[a4]+.|[t|7]+\.*h+\.*r+\.*[e3]+"),
        new(@"[b8]+\.*[o0]+\.*n+|f+\.*[o0]+\.*u?\.*r+"),
        new(@"n+\.*[a4]+\.*m+|f+\.*[|jiy1]+\.*v+\.*[e3]+"),
        new(@"[sx5]+\.*[a4]+\.*u+|[sx5]+\.*[|jiy1]+\.*[sx5]+"),
        new(@"[b8]+\.*[a4]+\.*y+|[sx5]+\.*[e3]+\.*v+\.*[e3]+\.*n+"),
        new(@"[t|7]+\.*[a4]+\.*m+|[e3]+\.*[|jiy1]+\.*[g9q]+\.*[t|7]+"),
        new(@"c+\.*[hk]+\.*[|jiy1]+\.*n+|n+\.*[|jiy1]+\.*n+\.*[e3]+"),
        new(@"\d"),
    ];

    private const int HiddenFrom = 7;

    // Amounts the filter finds the most digits in: 84 is "ba" to it besides its two figures, 70 "tu".
    private static readonly long[] ManyDigits = [840_000, 708_000, 184_000, 844_000_000, 470_000_000, 784_000, 117_000, 984_000_000];

    [Fact]
    public void Every_line_is_one_a_players_box_could_send_and_the_client_shows_and_none_is_one_of_its_quick_lines()
    {
        var quick = ClientLines.Select(ChatHand.KeyOf).ToHashSet();
        Assert.Contains("suynghilauthe", quick);
        var random = new Random(1);
        var written = 0;
        var worst = (Digits: 0, Line: "");
        foreach (var game in Games)
        {
            foreach (var talk in Enum.GetValues<CardTalk>())
            {
                for (var bot = 1L; bot <= 1_000; bot++)
                {
                    var topic = new CardTopic(talk, bot % 2 == 0 ? Amount(random) : ManyDigits[random.Next(ManyDigits.Length)], random.Next(2, 9));
                    if (CardBotLines.Compose(topic, game, ChatHand.Of(bot), (int)(bot % 24), random) is not { } line)
                    {
                        continue;
                    }

                    written++;
                    var (text, form) = line;
                    Assert.InRange(text.Length, 1, CardBotLines.MostCharacters);
                    Assert.Equal(text, TaiXiuChatCommand.Line(text));
                    Assert.Equal(text.Trim(), text);
                    Assert.True(text.IsNormalized(NormalizationForm.FormC), $"'{text}' is not written composed (NFC), as the client types it");
                    Assert.False(text.IndexOfAny(['{', '}', '(', '|']) >= 0 && !text.Contains(":(", StringComparison.Ordinal) && !text.Contains("=(", StringComparison.Ordinal), $"'{text}' of '{form}' is not all put together");
                    Assert.False(quick.Contains(ChatHand.KeyOf(text)), $"'{text}' is a quick line of the client's");

                    // An emoticon is looked up by the whole line (emo_7): words never play one.
                    Assert.DoesNotMatch("^emo_[0-9]+$", text);
                    var digits = DigitsOf(text);
                    worst = digits > worst.Digits ? (digits, text) : worst;
                }
            }
        }

        Assert.True(written > 180_000, $"{written} lines");
        Assert.True(worst.Digits < HiddenFrom, $"The client would hide '{worst.Line}' and its writer: {worst.Digits} digits");
    }

    /// <summary>The filter reads words as digits: the client's own reason to hide a line, as the check above counts it.</summary>
    [Fact]
    public void The_check_counts_digits_as_the_client_does()
    {
        Assert.Equal(7, DigitsOf("0912345"));
        Assert.Equal(6, DigitsOf("một hai ba bốn năm sáu") - DigitsOf(" "));
        Assert.True(DigitsOf("không chín một hai ba bốn năm") >= HiddenFrom);
    }

    [Theory]
    [InlineData(350_000, "350k")]
    [InlineData(1_000, "1k")]
    [InlineData(999_999, "999k")]
    [InlineData(1_000_000, "1tr", "1m", "1 củ")]
    [InlineData(1_290_000, "1tr2", "1m2", "1 củ 2")]
    [InlineData(12_900_000, "12tr", "12m", "12 củ")]
    [InlineData(1_250_000_000, "1 tỷ 2", "1tỷ2")]
    public void An_amount_is_cut_down_to_its_first_figures_never_up(long amount, params string[] written)
    {
        var random = new Random(2);
        Assert.Equal(written.Order(StringComparer.Ordinal), Enumerable.Range(0, 200).Select(_ => CardBotLines.Money(amount, random)).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>A line of an amount or of a run is put together only from what the topic says; without it, that form is left out.</summary>
    [Fact]
    public void A_line_names_the_amount_and_the_count_it_was_given_or_none()
    {
        var random = new Random(3);
        var plain = Enumerable.Range(1, 400).Select(id => (long)id).First(id => ChatHand.Of(id) == default);
        var named = 0;
        for (var i = 0; i < 4_000; i++)
        {
            if (CardBotLines.Compose(new CardTopic(CardTalk.WonRun, 350_000, 4), 2001, ChatHand.Of(plain), 15, random) is { } run && run.Form.Contains("{n}", StringComparison.Ordinal))
            {
                named++;
                Assert.Contains("4 ván", run.Text, StringComparison.OrdinalIgnoreCase);
            }

            if (CardBotLines.Compose(new CardTopic(CardTalk.Won, 350_000), 2001, ChatHand.Of(plain), 15, random) is { } won && won.Form.Contains("{a}", StringComparison.Ordinal))
            {
                named++;
                Assert.Contains("350k", won.Text, StringComparison.OrdinalIgnoreCase);
            }

            // Under a thousand, there is nothing to name; a run of one is none.
            Assert.False(CardBotLines.Compose(new CardTopic(CardTalk.Lost, 900), 2001, ChatHand.Of(plain), 15, random) is { } small && small.Form.Contains("{a}", StringComparison.Ordinal));
            Assert.False(CardBotLines.Compose(new CardTopic(CardTalk.LostRun, 9_000, 1), 2001, ChatHand.Of(plain), 15, random) is { } one && one.Form.Contains("{n}", StringComparison.Ordinal));
        }

        Assert.True(named > 800, $"{named} lines named it");
    }

    [Theory]
    [InlineData("chào ae", nameof(CardTalk.Hello))]
    [InlineData("CHÀO CẢ NHÀ!", nameof(CardTalk.Hello))]
    [InlineData("alo", nameof(CardTalk.Hello))]
    [InlineData("nhanh lên bạn ơi", nameof(CardTalk.Patience))]
    [InlineData("tới lượt ai mà lâu thế", nameof(CardTalk.Patience))]
    [InlineData("đen quá", nameof(CardTalk.Comfort))]
    [InlineData("lại thua rồi", nameof(CardTalk.Comfort))]
    [InlineData("húp 2 củ", nameof(CardTalk.Tease))]
    [InlineData("haha", nameof(CardTalk.Laugh))]
    [InlineData("thôi bye ae", nameof(CardTalk.Bye))]
    [InlineData("đi ngủ đây", nameof(CardTalk.Bye))]
    public void A_line_about_something_is_answered_in_kind(string line, string answer) => Assert.Equal(answer, CardBotLines.AnswerTo(line)?.ToString());

    /// <summary>A bot never says it is none: a line that asks about one is let pass, as is a line nobody understands.</summary>
    [Theory]
    [InlineData("bot à")]
    [InlineData("chào bot")]
    [InlineData("toàn BOT đánh nhanh thế?")]
    [InlineData("dùng tool à, thắng hoài")]
    [InlineData("auto hả ae")]
    [InlineData("ngày mai mưa")]
    [InlineData("emo_7")]
    [InlineData("")]
    public void A_line_about_bots_or_of_nothing_the_bots_know_is_let_pass(string line) => Assert.Null(CardBotLines.AnswerTo(line));

    /// <summary>"Đê" urges somebody ("đánh đê ae"): nobody types it of going somewhere, in any game's chat (<see cref="ChatHand"/>).</summary>
    [Fact]
    public void An_di_that_goes_somewhere_is_never_typed_as_the_one_that_urges()
    {
        var hand = new ChatHand(NoMarks: false, Shortens: true, Slips: false, Slang: false, Capital: false);
        var random = new Random(4);
        string[] Typed(string line) => [.. Enumerable.Range(0, 300).Select(_ => hand.Write(line, random).ToLowerInvariant()).Distinct()];

        Assert.DoesNotContain(Typed("nói nghỉ mà chưa đi ngủ"), line => line.Contains("đê", StringComparison.Ordinal));
        Assert.Contains("đánh đê ae", Typed("đánh đi ae"));
        Assert.Contains("chia bài đê", Typed("chia bài đi"));
    }

    /// <summary>Everybody at Mậu Binh lays out at once, for a minute and a half: nobody is slow there while a turn elsewhere would be.</summary>
    [Fact]
    public void Each_game_has_words_of_its_own_and_a_patience_of_its_own()
    {
        Assert.All(Games, game => Assert.NotEmpty(CardBotLines.Of(game).Idle));
        Assert.All(Games, game => Assert.True(CardBotLines.Of(game).Hurry.Length > CardBotLines.Of(0).Hurry.Length));
        Assert.Empty(CardBotLines.Of(0).Idle);
        Assert.True(CardBotLines.Of(2004).Slow >= TimeSpan.FromSeconds(30));
        Assert.All(Games.Where(game => game != 2004), game => Assert.Equal(TimeSpan.FromSeconds(10), CardBotLines.Of(game).Slow));
    }

    // Any amount a round can bring: from a few hundred to billions.
    private static long Amount(Random random) => (long)Math.Pow(10, 2.5 + (random.NextDouble() * 7.5));

    private static int DigitsOf(string line)
    {
        var bare = string.Concat(line.Normalize(NormalizationForm.FormD).Where(character => char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark))
            .ToLowerInvariant().Replace('đ', 'd') + " ";
        return ClientDigits.Sum(pattern => pattern.Count(bare));
    }
}

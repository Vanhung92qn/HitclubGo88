using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// THE MOVE GENERATOR, CHECKED AGAINST BRUTE FORCE.
///
/// The oracle here walks EVERY subset of the hand and keeps the ones the rules accept. It is
/// deliberately stupid: it shares no structure, no ordering and no shortcut with the generator,
/// so when the two agree it is real evidence rather than the same assumption twice.
///
/// ── THE CONTRACT BEING CHECKED ──────────────────────────────────────────────────────────
/// The generator does NOT have to enumerate every legal move — that would mean every suit
/// combination of every pair, and a bot has no use for the fifth-best way to play a pair of
/// sevens. What it must never do is either of the two things that would actually hurt:
///
///   1. SOUNDNESS — never offer a move the rules reject, or one that does not beat the table.
///      An unsound offer becomes a rejected command on a live table.
///   2. NEVER MISS A TURN — if any legal move exists, the generator must find at least one,
///      and at least one OF EACH KIND that brute force can form. A bot that passes while
///      holding a winning card is worse than no bot: it loses money and it looks broken.
///
/// Property 2 is the one with teeth. An early draft offered only the lowest suit of each rank,
/// which looks reasonable and passes soundness — but with 5♦ on the table and 5♠ 5♥ in hand it
/// offered 5♠, had it rejected, and passed while holding the 5♥ that wins. Straights and
/// consecutive pairs had the same hole in their top card. This test is what found all three.
/// </summary>
public class TienLenMoveGeneratorTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>
    /// Brute force oracle: every subset of the hand that the rules accept and that beats the
    /// table. Uncapped — 2^13 subsets is nothing offline, and capping is exactly how a straight
    /// of seven or four consecutive pairs would slip past unchecked.
    /// </summary>
    private static List<Card[]> VetCan(IReadOnlyList<Card> hand, NuocDi onTable)
    {
        var ra = new List<Card[]>();
        for (var mask = 1; mask < 1 << hand.Count; mask++)
        {
            var bai = new List<Card>();
            for (var i = 0; i < hand.Count; i++)
                if ((mask & (1 << i)) != 0) bai.Add(hand[i]);

            var nuoc = TienLenLuat.Doc(bai);
            if (!nuoc.HopLe) continue;
            if (!TienLenLuat.ChatDuoc(nuoc, onTable)) continue;
            ra.Add([.. bai]);
        }
        return ra;
    }

    private static string Ten(Card[] m) =>
        string.Join(" ", m.OrderBy(TienLenLuat.Khoa).Select(c => c.Ordinal));

    /// <summary>Deal a hand plus a table combo taken from a different hand of the same deck.</summary>
    private static (Card[] Hand, NuocDi OnTable, Card[] TableCards) Deal(Random rnd)
    {
        var deck = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).Select(o => new Card(o)).ToArray();
        var hand = deck.Take(13).ToArray();

        // One in four turns is a free lead; the rest have something to beat.
        if (rnd.Next(4) == 0) return (hand, NuocDi.BanTrong, []);

        var doiThu = deck.Skip(13).Take(13).ToArray();
        var cacNuoc = VetCan(doiThu, NuocDi.BanTrong);
        if (cacNuoc.Count == 0) return (hand, NuocDi.BanTrong, []);

        var chon = cacNuoc[rnd.Next(cacNuoc.Count)];
        return (hand, TienLenLuat.Doc(chon), chon);
    }

    /// <summary>
    /// 🔴 THE MAIN TEST. Soundness plus never-miss-a-turn, over a few thousand real deals.
    /// </summary>
    [Fact]
    public void Generator_is_sound_and_never_misses_a_playable_turn()
    {
        var rnd = new Random(20260924);
        int soVan = 0, soNuocSinh = 0, soVanCoNuoc = 0;

        for (var lan = 0; lan < 3000; lan++)
        {
            var (hand, onTable, tableCards) = Deal(rnd);
            soVan++;

            var sinh = TienLenMoveGenerator.Generate(hand, onTable);
            var vetCan = VetCan(hand, onTable);
            soNuocSinh += sinh.Count;

            // ── 1. Soundness: everything offered is genuinely legal here.
            var hopLe = vetCan.Select(Ten).ToHashSet();
            foreach (var m in sinh)
            {
                Assert.True(hopLe.Contains(Ten(m)),
                    $"Bộ sinh chào một nước KHÔNG hợp lệ: [{Ten(m)}] " +
                    $"khi trên bàn là [{Ten(tableCards)}] và tay là [{Ten(hand)}]");
            }

            if (vetCan.Count == 0)
            {
                Assert.Empty(sinh);
                continue;
            }
            soVanCoNuoc++;

            // ── 2. Never miss a turn, and never lose a whole category of move.
            Assert.NotEmpty(sinh);

            var kindsVetCan = vetCan.Select(m => TienLenLuat.Doc(m).Bo).ToHashSet();
            var kindsSinh = sinh.Select(m => TienLenLuat.Doc(m).Bo).ToHashSet();
            foreach (var kind in kindsVetCan)
            {
                Assert.True(kindsSinh.Contains(kind),
                    $"Bộ sinh BỎ SÓT cả loại bộ {kind}: vét cạn tìm được, bộ sinh thì không. " +
                    $"Trên bàn [{Ten(tableCards)}], tay [{Ten(hand)}]");
            }
        }

        _out.WriteLine($"  {soVan} ván · {soVanCoNuoc} ván có nước đi · trung bình {soNuocSinh / (double)soVan:F1} nước/ván");
        Assert.True(soVanCoNuoc > 2000, "phép thử quá nhạt — hầu hết ván không có nước nào để so");
    }

    /// <summary>
    /// The exact hole that brute force caught: the only card that beats the table is a higher
    /// suit of a rank the hand also holds a lower suit of.
    /// </summary>
    [Fact]
    public void Offers_the_higher_suit_when_it_is_the_only_card_that_beats_the_table()
    {
        // Suit order is bích < chuồn < rô < cơ, i.e. ordinal suit 0 < 1 < 2 < 3.
        var fiveSpade = new Card((5 - 1) * 4 + 0);
        var fiveHeart = new Card((5 - 1) * 4 + 3);
        var fiveDiamond = new Card((5 - 1) * 4 + 2);

        var hand = new[] { fiveSpade, fiveHeart };
        var onTable = TienLenLuat.Doc([fiveDiamond]);

        var sinh = TienLenMoveGenerator.Generate(hand, onTable);

        Assert.NotEmpty(sinh);
        Assert.Contains(sinh, m => m.Length == 1 && m[0].Ordinal == fiveHeart.Ordinal);
        _out.WriteLine($"  bàn 5♦, tay 5♠ 5♥ → bộ sinh chào {sinh.Count} nước, có 5♥");
    }

    /// <summary>Nothing may be offered once the hand genuinely cannot answer.</summary>
    [Fact]
    public void Offers_nothing_when_the_hand_cannot_answer()
    {
        var hand = new[] { new Card((3 - 1) * 4 + 0), new Card((4 - 1) * 4 + 0) };
        var onTable = TienLenLuat.Doc([new Card((13 - 1) * 4 + 3)]);   // K♥

        Assert.Empty(TienLenMoveGenerator.Generate(hand, onTable));
    }

    /// <summary>
    /// A free lead must offer every shape the hand can make — this is what a bot leads with, and
    /// a generator that only ever finds singles would still pass a soundness-only test.
    /// </summary>
    [Fact]
    public void A_free_lead_offers_every_shape_the_hand_can_form()
    {
        var rnd = new Random(7);
        var thayLoai = new HashSet<TienLenBo>();

        for (var lan = 0; lan < 400; lan++)
        {
            var deck = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).Select(o => new Card(o)).ToArray();
            var hand = deck.Take(13).ToArray();

            var sinh = TienLenMoveGenerator.Generate(hand, NuocDi.BanTrong);
            foreach (var m in sinh) thayLoai.Add(TienLenLuat.Doc(m).Bo);
        }

        _out.WriteLine($"  các loại bộ đã sinh ra: {string.Join(", ", thayLoai.OrderBy(x => x))}");

        // Every shape except four consecutive pairs, which needs eight specific cards and is far
        // too rare to demand inside 400 deals.
        Assert.Contains(TienLenBo.La, thayLoai);
        Assert.Contains(TienLenBo.Doi, thayLoai);
        Assert.Contains(TienLenBo.Ba, thayLoai);
        Assert.Contains(TienLenBo.TuQuy, thayLoai);
        Assert.Contains(TienLenBo.Sanh, thayLoai);
        Assert.Contains(TienLenBo.BaDoiThong, thayLoai);
    }
}

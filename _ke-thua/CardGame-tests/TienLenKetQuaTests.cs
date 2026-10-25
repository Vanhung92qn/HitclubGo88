using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using CardGame.Server.Games.TienLen.State;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// THE RULES LAYER MUST STATE WHETHER A MOVE PLAYED CARDS. THE TABLE LAYER MUST NOT INFER IT.
///
/// ── WHY THIS FILE EXISTS ────────────────────────────────────────────────────────────────
/// On 2026-09-24 a player reported that in Tien Len their whole hand went dark on their own
/// turn: no card could be selected, the PLAY button vanished, and the only way forward was to
/// let the clock run out and have the server play for them. It happened on essentially every
/// turn of a 2-seat table.
///
/// The cause was one line in <c>SimmsTienLenTable.HetGioLuot</c>. It worked out "played or
/// passed" by snapshotting <c>van.LaTrenBan</c> before and after calling the rules layer and
/// comparing the two:
/// <code>
///   var truoc  = _van.LaTrenBan…;
///   var kq     = TienLenMayVan.HetGioLuot(_van, ghe);
///   var daDanh = !_van.LaTrenBan….SequenceEqual(truoc);     // ← guessing
/// </code>
/// That comparison cannot separate two different events. Cards being added changes the table —
/// and so does a pass that CLOSES the round, because <c>MoVongMoi</c> wipes the table clean. So
/// a pass was broadcast as <c>cmd 251 {pS: 1, dCs: []}</c>: "this player just played zero cards".
///
/// The client is faithful Go88 code and did exactly what that means — built an empty combo on
/// the table, found that <c>getCardType([])</c> is undefined, concluded nothing in the hand could
/// beat it, greyed out all 13 cards and hid the PLAY button.
///
/// 🔴 Measured against real Go88 traffic (tlmn-vaban-20260923-204031.jsonl): all 59 pass frames
/// carry <c>pS: 2</c> with NO <c>dCs</c> field at all, and not one frame pairs <c>pS: 1</c> with
/// an empty <c>dCs</c>. These tests hold the server to that contract.
///
/// The lesson generalises past this bug: when a caller has to reconstruct what happened by
/// diffing state, some state change will eventually be ambiguous. Return the fact instead.
/// </summary>
public class TienLenKetQuaTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Build a round with hand-picked hands, so each test drives an exact situation.</summary>
    private static TienLenRoundState Van(params int[][] baiTungGhe)
    {
        var van = new TienLenRoundState { RoundId = 1 };
        for (var i = 0; i < baiTungGhe.Length; i++)
            van.Players[i] = new TienLenNguoiVan
            {
                Ghe = i,
                AccountId = -1000 - i,
                Bai = [.. baiTungGhe[i].Select(o => new Card(o))],
            };
        van.MoVongMoi(0);
        return van;
    }

    /// <summary>Ordinal of a card. Rank 1 = A, 2 = two, 3..13 = three..king. Suit 0..3.</summary>
    private static int La(int rank, int suit) => (rank - 1) * 4 + suit;

    /// <summary>
    /// 🔴 THE REGRESSION. Two players; one leads, the other times out and passes, which closes
    /// the round and wipes the table. The result must still say "did not play".
    ///
    /// Before the fix this returned PlayedCards = the (now empty) table, and the table layer
    /// turned that into <c>pS: 1, dCs: []</c> — the exact frame that froze the client.
    /// </summary>
    [Fact]
    public void Pass_that_closes_the_round_is_reported_as_a_pass_not_an_empty_play()
    {
        var van = Van(
            [La(3, 0), La(5, 0), La(7, 0)],     // seat 0 leads
            [La(4, 0), La(6, 0), La(8, 0)]);    // seat 1 will time out

        var led = TienLenMayVan.DanhBai(van, 0, [La(3, 0)]);
        Assert.True(led.HopLe);
        Assert.True(led.DidPlay);

        Assert.Equal(1, van.LuotCua);
        Assert.NotEmpty(van.LaTrenBan);

        var timedOut = TienLenMayVan.HetGioLuot(van, 1);

        _out.WriteLine($"  bàn sau khi bỏ lượt: {van.LaTrenBan.Count} lá (vòng mới đã dọn sạch)");
        _out.WriteLine($"  kết quả: DidPlay={timedOut.DidPlay} PlayedCards={(timedOut.PlayedCards is null ? "null" : "[…]")} MoVongMoi={timedOut.MoVongMoi}");

        Assert.True(timedOut.HopLe);
        Assert.True(timedOut.MoVongMoi, "bỏ lượt ở bàn 2 người PHẢI đóng vòng");
        Assert.Empty(van.LaTrenBan);        // the table really was wiped — the old heuristic's trap

        Assert.False(timedOut.DidPlay);
        Assert.Null(timedOut.PlayedCards);
    }

    /// <summary>
    /// The other half of the contract: a real play reports the cards it played, and reports them
    /// even though <c>ChuyenLuot</c> may have moved on afterwards.
    /// </summary>
    [Fact]
    public void A_real_play_reports_exactly_the_cards_it_played()
    {
        var van = Van(
            [La(3, 0), La(3, 1), La(9, 0)],
            [La(4, 0), La(4, 1), La(10, 0)]);

        var played = TienLenMayVan.DanhBai(van, 0, [La(3, 0), La(3, 1)]);

        Assert.True(played.HopLe);
        Assert.True(played.DidPlay);
        Assert.Equal([La(3, 0), La(3, 1)], [.. played.PlayedCards!.OrderBy(x => x)]);
        _out.WriteLine($"  đánh đôi 3 → PlayedCards = [{string.Join(", ", played.PlayedCards!)}]");
    }

    /// <summary>
    /// On a free lead a timeout auto-plays the lowest card. That IS a play, and it must carry the
    /// card — the client removes it from the opponent's hand count from this frame.
    /// </summary>
    [Fact]
    public void Timeout_on_a_free_lead_auto_plays_and_reports_the_card()
    {
        var van = Van(
            [La(3, 0), La(9, 0)],
            [La(4, 0), La(10, 0)]);

        Assert.Equal(TienLenBo.Khong, van.TrenBan.Bo);   // free lead

        var kq = TienLenMayVan.HetGioLuot(van, 0);

        Assert.True(kq.HopLe);
        Assert.True(kq.DidPlay);
        Assert.NotNull(kq.PlayedCards);
        Assert.Single(kq.PlayedCards!);
        Assert.Equal(La(3, 0), kq.PlayedCards![0]);   // the lowest card, not an empty list
        _out.WriteLine($"  hết giờ ở vòng tự do → tự đánh [{kq.PlayedCards![0]}] (lá bé nhất)");
    }

    /// <summary>
    /// An explicit pass never carries cards, whether or not it closes the round.
    /// </summary>
    [Fact]
    public void An_explicit_pass_never_carries_cards()
    {
        var van = Van(
            [La(3, 0), La(9, 0), La(11, 0)],
            [La(4, 0), La(10, 0), La(12, 0)],
            [La(5, 0), La(13, 0), La(6, 0)]);

        TienLenMayVan.DanhBai(van, 0, [La(3, 0)]);
        var passed = TienLenMayVan.BoLuot(van, 1);

        Assert.True(passed.HopLe);
        Assert.False(passed.DidPlay);
        Assert.Null(passed.PlayedCards);
        Assert.False(passed.MoVongMoi, "còn ghế 2 chưa đi nên vòng CHƯA đóng");
        _out.WriteLine("  bỏ lượt tường minh giữa vòng → không mang lá, vòng chưa đóng");
    }

    /// <summary>
    /// A rejected move must not claim to have played anything either — the table layer branches
    /// on HopLe first, but a stray PlayedCards here would be a loaded gun for the next caller.
    /// </summary>
    [Fact]
    public void A_rejected_move_carries_no_cards()
    {
        var van = Van(
            [La(3, 0), La(9, 0)],
            [La(4, 0), La(10, 0)]);

        var outOfTurn = TienLenMayVan.DanhBai(van, 1, [La(4, 0)]);

        Assert.False(outOfTurn.HopLe);
        Assert.False(outOfTurn.DidPlay);
        Assert.Null(outOfTurn.PlayedCards);
    }
}

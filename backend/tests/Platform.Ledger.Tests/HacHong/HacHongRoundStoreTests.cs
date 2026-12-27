using Games.HacHong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.HacHong;

/// <summary>
/// Hắc Hồng's rounds in the database (docs/cong/go88/HOP-DONG-HAC-HONG.md §5, §7, §8): a round committed at its open to three cards, a
/// request taken or refused whole and never twice, the close that lays the cards shown — the set result and the jackpot in it, each marked
/// with where they came from, else the draw of the open —, a settlement against the house to the coin, voids; on real PostgreSQL, through
/// the runtime role, every money result read back from the ledger. Expected amounts are worked out BY HAND from the paytable of the
/// client's own art (đen/đỏ 2.00, đôi 5.50, thùng 19.00, sảnh 28.00, a suit 1.68 — contract §3), never by the code under test.
/// </summary>
public sealed class HacHongRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>♠A, ♣2, ♠6: three black cards that make nothing — đen (1), bích (5) and nhép (6) pay, the other six entries do not.</summary>
    private static readonly Outcome Black = Outcome.Of([0, 5, 20]);

    /// <summary>♦A, ♥2, ♠7: one black card of three — đỏ (0), bích (5), rô (7) and cơ (8) pay.</summary>
    private static readonly Outcome Red = Outcome.Of([2, 7, 24]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The open commits the round: three cards, a key, and the hash 5005 publishes — SHA-256 of '#counter{c1,c2,c3}key' (contract §7).</summary>
    [Fact]
    public async Task A_round_opens_committed_to_its_three_cards_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);
        var (drawn, key) = await world.CommitmentAsync(round.Id);

        Assert.Equal(1, round.Counter);
        Assert.Equal(HacHongRoundStatus.Open, round.Status);
        Assert.Null(round.Reveal);
        Assert.Equal(3, drawn.Cards.Distinct().Count());
        Assert.All(drawn.Cards, card => Assert.InRange(card, 0, 51));
        Assert.True(Commitment.IsKey(key), key);
        Assert.Equal(Commitment.Of(1, drawn, key), round.Md5);
        Assert.Matches("^[0-9a-f]{64}$", round.Md5);
        Assert.Equal(TimeSpan.FromSeconds(12), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(15), round.SettlesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(30), round.EndsAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(round, await world.Store.ReadLatestRoundAsync(Ct));
    }

    /// <summary>
    /// 🔴 Contract §7: the cards and the key reach a client only with 5006, after the settlement. A round open or closed hands over its hash
    /// and nothing else, and the road holds settled rounds only — so nothing the host can tell before the settlement carries the cards.
    /// </summary>
    [Fact]
    public async Task No_read_hands_over_a_rounds_cards_or_key_before_it_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.Null((await world.Store.ReadLatestRoundAsync(Ct))!.Reveal);
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayAsync(round.Id, Black, Ct);
        Assert.Null((await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal);
        Assert.Null((await world.Store.ReadLatestRoundSeenAsync(Ct)).Round!.Reveal);
        Assert.Empty(await world.Store.ReadPaidRoundsAsync(10, Ct));

        await world.SettleAsync(lease, round.Id, Ct);

        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal(Black, reveal.Cards);
        Assert.Equal(ResultSource.AdminSet, reveal.Source);
        Assert.Equal([new HacHongPaidRound(round.Id, round.Counter, Black)], await world.Store.ReadPaidRoundsAsync(10, Ct));
    }

    /// <summary>
    /// ♠A ♣2 ♠6 is shown: đen, bích and nhép pay. A: 10,000 on đen (1) → 20,000, and 5,000 on đỏ (0) → 0. B: 2,500 on bích (5) → 4,200.
    /// C: 7,000 on thùng (4) → 0. Staked 24,500, paid 24,200: the house keeps 300.
    /// </summary>
    [Fact]
    public async Task A_bet_on_an_entry_the_cards_make_returns_the_paytables_hundredths_to_the_coin_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (1, 10_000), (0, 5_000));
        await world.TakeAsync(round.Id, b, Ct, (5, 2_500));
        await world.TakeAsync(round.Id, c, Ct, (4, 7_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, Black, Ct);

        Assert.Equal(Funds - 15_000 + 20_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 2_500 + 4_200, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 7_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(house + 300, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal((20_000L, 4_200L, 0L), (await world.ReturnedAsync(round.Id, a), await world.ReturnedAsync(round.Id, b), await world.ReturnedAsync(round.Id, c)));
        Assert.Equal(HacHongRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new HacHongPlayerReturn(20_000, 0), returns[a.Id]);
        Assert.Equal(new HacHongPlayerReturn(4_200, 0), returns[b.Id]);
        Assert.Equal(new HacHongPlayerReturn(0, 0), returns[c.Id]);
        Assert.Equal([1, 5, 6], Black.WinningEntries);
    }

    [Fact]
    public async Task A_losing_round_gives_every_stake_to_the_house_and_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        // Cơ (8) on a hand with no heart in it, and sảnh (2) on a hand that is none.
        await world.TakeAsync(round.Id, player, Ct, (8, 2_000), (2, 1_500));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, Black, Ct);

        // Sent again, the settlement meets its own key: "already applied", and nothing moves. A void of a settled round is no transition.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 3_500, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 3_500, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.ReturnedAsync(round.Id, player));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.HacHongRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// The request id is the ledger key's (CLAUDE.md rule 3): the same request twice moves the coins once, and the same id for other stakes
    /// is refused loudly rather than swallowing one of the two.
    /// </summary>
    [Fact]
    public async Task A_request_is_taken_once_under_its_id_and_a_resend_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = HacHongWorld.Request(round.Id, player, (3, 7_000), (1, 2_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(HacHongBetVerdict.Taken, first.Verdict);
        Assert.Equal(HacHongBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(first.Bets, again.Bets);
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(9_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(9_000, await world.PositionAsync(round.Id, player));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.hachong_bet WHERE round_id = {round.Id}"));

        // The same request id for other stakes: one key for two requests swallows one of them — refused loudly.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(BetEntry.Pair, 8_000), new BetStake(BetEntry.Black, 2_000)] }, Ct));
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));

        // And resent after the close (rule 10), it is still the bets the first attempt took — never "refused" while its coins sit in escrow.
        await world.CloseAsync(lease, round.Id, Ct);
        var late = await world.Store.PlaceBetAgainAsync(request, Ct);
        var untaken = await world.Store.PlaceBetAgainAsync(request with { RequestId = Guid.NewGuid() }, Ct);
        Assert.Equal((HacHongBetVerdict.AlreadyTaken, first.Bets[0].Id), (late.Verdict, late.Bets[0].Id));
        Assert.Equal((HacHongBetVerdict.Refused, BetRefusal.BettingClosed), (untaken.Verdict, untaken.Refusal!.Value));
        Assert.Equal(9_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake_and_never_shows_a_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (1, 4_000), (3, 1_000));
        await world.TakeAsync(round.Id, b, Ct, (7, 2_000));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var refused = await world.Store.PlaceBetAsync(HacHongWorld.Request(round.Id, a, (2, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, refused.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.HacHongRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.VoidRefund}"));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(HacHongRoundStatus.Voided, voided.Status);
        Assert.Null(voided.Reveal);
    }

    /// <summary>
    /// The admin's set result (contract §8.3): ♦A ♥2 ♠7 laid over the draw, the round marked AdminSet — so the reconciliation never asks it
    /// to hash to its md5 — and the override used once. The player holds 2,000 on đỏ (0) → 4,000, 1,000 on đen (1) → 0 and 500 on cơ (8)
    /// → 840: staked 3,500, back 4,840.
    /// </summary>
    [Fact]
    public async Task A_set_result_lays_its_cards_over_the_draw_marks_the_round_is_paid_on_them_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct, HacHongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (0, 2_000), (1, 1_000), (8, 500));
        var set = await world.SetResultAsync(Red);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal((Red, ResultSource.AdminSet), (close.Cards!, close.Source!.Value));
        Assert.Null(close.Jackpot);
        Assert.Equal($"2/{round.Id}", await db.ScalarAsync<string>($"SELECT status || '/' || applied_round_id FROM game.hachong_result_override WHERE id = {set}"));
        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds - 3_500 + 4_840, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal([0, 5, 7, 8], Red.WinningEntries);
        var reveal = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reveal!;
        Assert.Equal((Red, ResultSource.AdminSet), (reveal.Cards, reveal.Source));
        if (!Red.Equals(drawn))
        {
            // A steered round's text does not hash to its md5: the client that checks the hash sees it, and so does the reconciliation.
            Assert.NotEqual(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));
        }

        // Used once: the next round closes on its own draw.
        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Equal(ResultSource.Drawn, (await world.CloseAsync(lease, next.Id, Ct)).Source);
    }

    /// <summary>
    /// A pops rô (7) over A (30,000) and B (10,000) there and C (20,000) on đen (1). The pool at the close: 50,000,000 + 1 % of 60,000 =
    /// 50,000,600, shared 3 : 1 — 37,500,450 and 12,500,150 —, then back to its seed. The cards are a straight flush of diamonds, so the
    /// round pays đỏ, sảnh, thùng and rô: A gets back 30,000 × 1.68 = 50,400, B 16,800, C nothing, and the shares apart, in a transfer of
    /// their own paid before the settlement. 🔴 The round's end moves 5 s later at that close — the pop's show is longer (contract §4).
    /// </summary>
    [Fact]
    public async Task A_pop_lays_a_straight_flush_of_the_suit_asked_shares_the_pool_by_the_stakes_there_and_pays_the_shares_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await HacHongWorld.CreateAsync(db, Ct, HacHongWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (7, 30_000));
        await world.TakeAsync(round.Id, b, Ct, (7, 10_000));
        await world.TakeAsync(round.Id, c, Ct, (1, 20_000));
        var ask = await world.AskAsync((int)BetEntry.Diamond, Ct);
        Assert.True(ask.Stands, ask.Refusal);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Popped);
        Assert.Equal(ResultSource.Jackpot, close.Source!.Value);
        Assert.True(close.Cards!.IsStraightFlush, close.Cards.ToString());
        Assert.All(close.Cards.Cards, card => Assert.Equal(Suit.Diamond, Deck.SuitOf(card)));
        Assert.Equal(50_000_600, close.Jackpot!.Amount);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TimeSpan.FromSeconds(35), closed.EndsAt - closed.OpensAt);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Equal(
            $"{a.Id}:30000:37500450:true,{b.Id}:10000:12500150:true",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));
        // 🔴 Its returns read before the settlement, the shares already written: every bettor, and nothing yet for any (contract §7).
        var early = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }.Order(), early.Keys.Order());
        Assert.All(early.Values, nothing => Assert.Equal(new HacHongPlayerReturn(0, 0), nothing));

        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds - 30_000 + 50_400 + 37_500_450, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 10_000 + 16_800 + 12_500_150, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(c.Main, Ct));
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(new HacHongPlayerReturn(50_400, 37_500_450), returns[a.Id]);
        Assert.Equal(new HacHongPlayerReturn(16_800, 12_500_150), returns[b.Id]);
        Assert.Equal(new HacHongPlayerReturn(0, 0), returns[c.Id]);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND reference_id = {close.Jackpot.Id}"));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id})
                 < (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.HacHongRound} AND t.reference_id = {round.Id} AND t.kind = {(short)TransactionKind.Settle})
            """));
    }
}

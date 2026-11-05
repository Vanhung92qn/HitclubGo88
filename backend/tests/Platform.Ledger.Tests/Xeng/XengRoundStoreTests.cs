using Games.Xeng;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Xeng;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Xeng;

/// <summary>
/// Xeng's rounds in the database (docs/THIET-KE-XENG.md §4.3–4.6, §4.11): bets named as totals under the client's command id,
/// taken whole and never twice; the close that writes the result and the times it needs — and the admin's set result and
/// auto-lose in it —; a settlement against the house to the coin; voids; and the brakes; on real PostgreSQL, through the runtime
/// role, every money result read back from the ledger. Expected amounts are worked out by hand from the rules pages ("1 ăn N"
/// returns N × the stake, the stake included), never by the code under test.
/// </summary>
public sealed class XengRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static int CellOf(SymbolKind kind) => XengWorld.CellOf(kind);

    [Fact]
    public async Task A_round_opens_with_no_result_and_its_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(XengRoundStatus.Open, round.Status);
        Assert.Null(round.Result);
        Assert.False(round.Steered);
        // 1 s start, 20 s betting, 2 s lock, 2 s show, 2 s finish: a plain round's, until the close.
        Assert.Equal(TimeSpan.FromSeconds(21), round.Times.Closes - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(23), round.Times.Reveals - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(27), round.Times.Ends - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, XengWorld.Schedule, XengWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task A_closed_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(XengWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, XengWorld.Schedule, XengWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task The_close_writes_a_result_of_the_ring_and_the_times_it_needs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.NotNull(close.Result);
        Assert.Null(close.Lever);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(close.Result, read!.Result);
        Assert.False(read.Steered);
        Assert.Equal(XengRoundStatus.Closed, read.Status);
        // The reveal keeps its place, 2 s after the close time; the light's run lasts 2 s and 1 s a pick, the payouts 2 s (3 s on
        // JACKPOT). (The world moved the round's instants back since it opened: only distances are compared.)
        Assert.Equal(TimeSpan.FromSeconds(2), read.Times.Reveals - read.Times.Closes);
        Assert.Equal(TimeSpan.FromSeconds(2 + close.Result.Picks.Count), read.Times.Settles - read.Times.Reveals);
        Assert.Equal(TimeSpan.FromSeconds(close.Result.IsJackpot ? 3 : 2), read.Times.Ends - read.Times.Settles);
    }

    [Fact]
    public async Task A_plain_stop_pays_its_picture_the_score_pays_its_side_and_the_round_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            XengWorld.Request(p1, "c-1", (Gate.Bell, 1_000), (Gate.Big, 2_000), (Gate.Small, 1_000)),
            XengWorld.Request(p2, "c-1", (Gate.Mango, 5_000), (Gate.Bar, 3_000)));
        Assert.Equal(12_000, await world.EscrowAsync(round.Id, Ct));

        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(9, [CellOf(SymbolKind.Bell)]), Ct);

        // Bell, score 9 (Tai). p1: Bell 1,000 × 30 + Tai 2,000 × 2 = 34,000 back of 4,000 (Xiu lost). p2: nothing back of 8,000.
        Assert.Equal(Funds - 4_000 + 34_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 8_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - (34_000 - 12_000), await world.HouseCapitalAsync());
        Assert.Equal(34_000, await db.ScalarAsync<long>($"SELECT returned FROM game.xeng_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT returned FROM game.xeng_round_player WHERE round_id = {round.Id} AND player_id = {p2.Id}"));
        Assert.Equal(XengRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Theory]
    [InlineData(Gate.Orange, 2, 3)]         // ORANGE x3
    [InlineData(Gate.Bar, 4, 25)]           // BAR x25
    [InlineData(Gate.Bar, 6, 100)]          // BAR x100
    [InlineData(Gate.TripleSeven, 17, 40)]  // 777
    [InlineData(Gate.Star, 8, 5)]           // star
    [InlineData(Gate.Watermelon, 12, 20)]   // watermelon, the second of its cells
    [InlineData(Gate.Apple, 13, 10)]        // apple
    [InlineData(Gate.Mango, 18, 15)]        // mango, the second of its cells
    public async Task Each_cell_returns_its_multiple_on_its_gate(Gate gate, int cell, long multiple)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (gate, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(7, [cell]), Ct);

        Assert.Equal(Funds - 1_000 + (1_000 * multiple), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Lucky_pays_every_picture_it_picks_and_the_score_its_side()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bar, 1_000), (Gate.Small, 1_000), (Gate.Big, 1_000)));
        await world.CloseAndSettleOnAsync(
            lease,
            round.Id,
            RoundResult.Of(5, [Ring.LuckyCell, CellOf(SymbolKind.BarX100), CellOf(SymbolKind.BarX50), CellOf(SymbolKind.BarX25)]),
            Ct);

        // BAR 1,000 × (100 + 50 + 25) + Xiu 1,000 × 2 = 177,000 back of 3,000 (Tai lost).
        Assert.Equal(Funds - 3_000 + 177_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Jackpot_returns_ten_times_every_gate_bet_on_as_the_rules_page_shows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Orange, 200_000), (Gate.Big, 100_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(8, [Ring.JackpotCell]), Ct);

        // help_info_Xeng_2.png: 200K × 10 + 100K × 10 + 100K × 2 = 3.2M.
        Assert.Equal(1_000_000 - 300_000 + 3_200_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house - (3_200_000 - 300_000), await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task Seven_loses_both_Tai_and_Xiu()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000), (Gate.Small, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(7, [CellOf(SymbolKind.Star)]), Ct);

        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 2_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, RoundResult.Of(10, [CellOf(SymbolKind.Apple)]), Ct);
        var after = await world.BalanceAsync(player.Main, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" (the resend contract, CLAUDE.md §3.3)
        // and nothing moves. A void of a settled round is no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(after, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 22 AND reference_id = {round.Id} AND kind = 21"));
    }

    [Fact]
    public async Task A_round_closes_and_settles_only_at_its_times()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        Assert.False((await world.Store.CloseAsync(lease, round.Id, XengWorld.Schedule, Ct)).Closed);

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
    }

    // ---- Bets: totals under the client's command id ----

    [Fact]
    public async Task A_request_names_totals_and_takes_only_what_they_add_and_a_resend_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bell, 1_000)));
        var second = XengWorld.Request(player, "c-2", (Gate.Bell, 3_000), (Gate.Big, 1_000));
        var taken = (await world.BetAsync(round.Id, Ct, second)).Answers[second.RequestId];
        Assert.Equal(XengBetFate.Taken, taken.Fate);
        Assert.Equal(2, taken.Stakes.Count);
        Assert.Equal(3_000, taken.Stakes[(int)Gate.Bell]);
        Assert.Equal(1_000, taken.Stakes[(int)Gate.Big]);
        Assert.Equal(Funds - 4_000, taken.Balance);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));

        // The network layer resends under the same command id: the round holds its totals — answered, nothing taken.
        var resent = await world.BetAsync(round.Id, Ct, new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, "c-2", second.Stakes));

        Assert.Equal(XengBetFate.AlreadyTaken, resent.Answers.Single().Value.Fate);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(4_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(3, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task Another_request_under_a_command_id_the_round_holds_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bell, 1_000)));

        var more = await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bell, 5_000)));

        Assert.Equal(XengBetFate.Refused, more.Answers.Single().Value.Fate);
        Assert.Equal(BetRefusal.Malformed, more.Answers.Single().Value.Refusal);
        Assert.Equal(Funds - 1_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_new_request_whose_totals_the_player_holds_takes_nothing_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bell, 2_000)));

        var met = await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-2", (Gate.Bell, 2_000)));

        Assert.Equal(XengBetFate.AlreadyTaken, met.Answers.Single().Value.Fate);
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_batch_sent_again_under_its_key_is_read_back_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = XengWorld.Request(player, "c-1", (Gate.Star, 2_000), (Gate.Small, 1_000));
        var batch = XengWorld.Batch(round.Id, request);
        await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);

        var again = await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);

        Assert.Equal(XengBetFate.Taken, again.Answers[request.RequestId].Fate);
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task The_fate_of_a_batch_is_told_once_the_round_is_sealed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var posted = XengWorld.Batch(round.Id, XengWorld.Request(player, "c-1", (Gate.Apple, 1_000)));
        var lost = XengWorld.Batch(round.Id, XengWorld.Request(player, "c-2", (Gate.Apple, 5_000)));
        await world.Store.PostBetBatchAsync(posted, GateLimits.Approved, Ct);

        Assert.Null(await world.Store.ReadBetBatchFateAsync(posted, Ct));

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(XengBetFate.Taken, (await world.Store.ReadBetBatchFateAsync(posted, Ct))!.Answers.Single().Value.Fate);
        var never = (await world.Store.ReadBetBatchFateAsync(lost, Ct))!.Answers.Single().Value;
        Assert.Equal(XengBetFate.Refused, never.Fate);
        Assert.Null(never.Refusal);
    }

    [Fact]
    public async Task A_bet_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var outcome = await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 1_000)));

        Assert.Equal(BetRefusal.BettingClosed, outcome.Answers.Single().Value.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_gate_over_its_limit_or_a_request_out_of_shape_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);

        async Task<BetRefusal?> RefusalOfAsync(BetRequest request) => (await world.BetAsync(round.Id, Ct, request)).Answers.Single().Value.Refusal;

        Assert.Equal(BetRefusal.OverLimit, await RefusalOfAsync(XengWorld.Request(player, "c-1", (Gate.Bell, 50_001_000))));
        Assert.Equal(BetRefusal.OverLimit, await RefusalOfAsync(XengWorld.Request(player, "c-2", (Gate.Big, 200_001_000))));
        Assert.Equal(BetRefusal.Malformed, await RefusalOfAsync(new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, "c-3", [new BetStake(11, 1_000)])));
        Assert.Equal(BetRefusal.Malformed, await RefusalOfAsync(XengWorld.Request(player, "c-4", (Gate.Star, 1_500))));
        Assert.Equal(BetRefusal.Malformed, await RefusalOfAsync(XengWorld.Request(player, new string('c', BetRequest.CommandIdMaxLength + 1), (Gate.Star, 1_000))));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));

        // The limits themselves are taken: 50 M on a fruit, 200 M on Tai.
        var full = (await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-5", (Gate.Bell, 50_000_000), (Gate.Big, 200_000_000)))).Answers.Single().Value;
        Assert.Equal(XengBetFate.Taken, full.Fate);
        Assert.Equal(50_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_login_that_is_not_the_bettors_takes_nothing_and_the_other_request_of_the_batch_is_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var borrowed = new BetRequest(Guid.NewGuid(), p2.LoginId, p1.Id, "c-1", [new BetStake((int)Gate.Bell, 1_000)]);
        var own = XengWorld.Request(p2, "c-1", (Gate.Mango, 2_000));

        var outcome = await world.BetAsync(round.Id, Ct, borrowed, own);

        Assert.Equal(BetRefusal.SessionEnded, outcome.Answers[borrowed.RequestId].Refusal);
        Assert.Equal(XengBetFate.Taken, outcome.Answers[own.RequestId].Fate);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(2_000, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A command id the client never makes is no request's identity: refused before anything is read — a NUL, which a database text
    /// cannot hold, would otherwise fail every other player's request in the batch — and the batch's other request is taken.
    /// </summary>
    [Fact]
    public async Task A_command_id_out_of_shape_is_refused_before_anything_is_read_and_the_rest_of_the_batch_goes_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var nul = XengWorld.Request(p1, "c\u0000x", (Gate.Big, 1_000));
        var separators = XengWorld.Request(p1, "c:3=1000", (Gate.Bell, 1_000));
        var fine = XengWorld.Request(p2, "0f9c2a1e5b7d4c3e8a6b2d1f0e9c8b7a", (Gate.Mango, 2_000));
        var batch = XengWorld.Batch(round.Id, nul, separators, fine);

        var outcome = await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);

        Assert.Equal(BetRefusal.Malformed, outcome.Answers[nul.RequestId].Refusal);
        Assert.Equal(BetRefusal.Malformed, outcome.Answers[separators.RequestId].Refusal);
        Assert.Equal(XengBetFate.Taken, outcome.Answers[fine.RequestId].Fate);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(p2.Main, Ct));

        // Sent again, the same batch splits the same way: the ledger finds its key applied, the answers are read back.
        var again = await world.Store.PostBetBatchAsync(batch, GateLimits.Approved, Ct);
        Assert.Equal(XengBetFate.Taken, again.Answers[fine.RequestId].Fate);
        Assert.Equal(BetRefusal.Malformed, again.Answers[nul.RequestId].Refusal);
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(2_000, await world.EscrowAsync(round.Id, Ct));

        // A batch of nothing but such requests reads nothing and posts nothing.
        var none = await world.Store.PostBetBatchAsync(XengWorld.Batch(round.Id, XengWorld.Request(p1, "c 1", (Gate.Big, 1_000))), GateLimits.Approved, Ct);
        Assert.Equal(BetRefusal.Malformed, none.Answers.Single().Value.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
    }

    [Fact]
    public async Task The_fate_of_a_batch_for_a_round_that_does_not_exist_is_not_that_of_an_open_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            world.Store.ReadBetBatchFateAsync(XengWorld.Batch(987_654, XengWorld.Request(player, "c-1", (Gate.Big, 1_000))), Ct));
    }

    [Fact]
    public async Task A_store_takes_no_bet_for_another_versions_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = new XengRoundStore(db.App, db.Ledger, TimeProvider.System, 405);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            other.PostBetBatchAsync(XengWorld.Batch(round.Id, XengWorld.Request(player, "c-1", (Gate.Big, 1_000))), GateLimits.Approved, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Null(await world.EscrowAsync(round.Id, Ct));
    }

    // ---- Voids and the brakes ----

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();
        await world.BetAsync(round.Id, Ct, XengWorld.Request(p1, "c-1", (Gate.Big, 4_000)), XengWorld.Request(p2, "c-1", (Gate.Bar, 6_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        var voided = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(XengRoundStatus.Voided, voided!.Status);
        Assert.Null(voided.Result);
    }

    [Fact]
    public async Task A_round_whose_close_nobody_was_there_for_is_refunded_never_played_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync("host-a", Ct);
        var round = await world.BettingAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 5_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        await using (var expire = db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {XengWorld.GameId}"))
        {
            Assert.Equal(1, await expire.ExecuteNonQueryAsync(Ct));
        }

        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False((await world.Store.CloseAsync(second, round.Id, XengWorld.Schedule, Ct)).Closed);
        Assert.True((await world.Store.ReadStandingAsync(Ct)).OnlyARefundIsLeft);
        Assert.True(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(second, round.Id, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_holder_whose_lease_was_taken_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync("host-a", Ct);
        var round = await world.BettingAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 5_000)));
        await using (var expire = db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {XengWorld.GameId}"))
        {
            Assert.Equal(1, await expire.ExecuteNonQueryAsync(Ct));
        }

        await world.LeaseAsync("host-b", Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(first, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        Assert.False((await world.Store.CloseAsync(first, round.Id, XengWorld.Schedule, Ct)).Closed);
        Assert.Equal(XengRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);
        await AsOwnerWithoutTriggersAsync(db, $"UPDATE game.xeng_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}");

        await Assert.ThrowsAsync<XengEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(XengRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Bets_that_do_not_add_up_to_the_positions_stop_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);

        // A bet the escrow never took: the positions and the escrow still agree, the bets do not.
        await AsOwnerWithoutTriggersAsync(
            db,
            $"INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 'c-x', {(int)Gate.Small}, 1000)");

        await Assert.ThrowsAsync<XengEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(XengRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Only_settled_rounds_tell_their_result_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        RoundResult[] results =
        [
            RoundResult.Of(3, [CellOf(SymbolKind.Orange)]),
            RoundResult.Of(11, [Ring.LuckyCell, CellOf(SymbolKind.Bell), CellOf(SymbolKind.Apple)]),
        ];

        foreach (var result in results)
        {
            var settled = await world.BettingAsync(lease, Ct);
            await world.CloseAndSettleOnAsync(lease, settled.Id, result, Ct);
            await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        }

        var closed = await world.BettingAsync(lease, Ct);
        await world.CloseAsync(lease, closed.Id, Ct);

        Assert.Equal([results[1], results[0]], await world.Store.ReadResultsAsync(10, Ct));
    }

    // ---- The admin's levers at the close ----

    [Fact]
    public async Task A_set_result_lays_the_score_and_the_stop_marks_the_round_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(9, SymbolKind.BarX100);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bar, 1_000), (Gate.Big, 1_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(RoundResult.Of(9, [CellOf(SymbolKind.BarX100)]), close.Result);
        Assert.Equal(XengLever.SetResult, close.Lever);
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.xeng_result_override WHERE id = {pending}"));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.xeng_result_override WHERE id = {pending}"));
        await world.SettleAsync(lease, round.Id, Ct);
        // BAR x100: 100,000; Tai on 9: 2,000.
        Assert.Equal(Funds - 2_000 + 102_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var next = await world.BettingAsync(lease, Ct);
        var free = await world.CloseAsync(lease, next.Id, Ct);
        Assert.Null(free.Lever);
    }

    [Fact]
    public async Task A_set_lucky_lays_its_picks_and_the_round_runs_as_long_as_they_need()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.SetResultAsync(2, SymbolKind.Lucky, SymbolKind.BarX100, SymbolKind.BarX50, SymbolKind.BarX25);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(
            RoundResult.Of(2, [Ring.LuckyCell, CellOf(SymbolKind.BarX100), CellOf(SymbolKind.BarX50), CellOf(SymbolKind.BarX25)]),
            close.Result);
        var read = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TimeSpan.FromSeconds(2 + 3), read.Times.Settles - read.Times.Reveals);
        Assert.Equal(TimeSpan.FromSeconds(2), read.Times.Ends - read.Times.Settles);
    }

    [Fact]
    public async Task A_set_jackpot_ends_its_round_later()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.SetResultAsync(8, SymbolKind.Jackpot);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Result!.IsJackpot);
        var read = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TimeSpan.FromSeconds(2), read.Times.Settles - read.Times.Reveals);
        Assert.Equal(TimeSpan.FromSeconds(3), read.Times.Ends - read.Times.Settles);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(9, SymbolKind.BarX100);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.xeng_result_override WHERE id = {pending}"));
    }

    [Fact]
    public async Task Auto_lose_at_full_strength_lays_a_result_where_the_house_keeps_the_most()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Bell, 10_000), (Gate.Big, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        // Neither Bell nor Tai lit, and no JACKPOT: the whole stake is lost.
        Assert.Equal(XengLever.AutoLose, close.Lever);
        Assert.Equal(0, Paytable.ReturnOf(Gate.Bell, close.Result!));
        Assert.Equal(0, Paytable.ReturnOf(Gate.Big, close.Result!));
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_with_no_bet_on_the_table_is_a_fair_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    [Fact]
    public async Task Auto_lose_off_keeps_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_a_fair_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct, XengWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Gate.Big, 10_000)));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    private static async Task AsOwnerWithoutTriggersAsync(TestDatabase db, string statement)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var change = new NpgsqlCommand(statement, connection, transaction))
        {
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}

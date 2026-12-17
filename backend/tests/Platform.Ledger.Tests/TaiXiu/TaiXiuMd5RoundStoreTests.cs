using System.Collections.Concurrent;
using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Reconciliation;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu MD5's rounds in the database (2100; the lane's plan, step M1, approved by the lead 2026-12-14): the commitment written with the
/// round, bets that hold their reserve out of the house's capital (the owner, 2026-12-17: no fund, no cap — before, out of the game's
/// fund), the close on the round's own dice — or on what a lever set — the settlement and the void, the fund's moves kept for step 4, and
/// the reconciliation of all of it — on real PostgreSQL, through the runtime role.
/// </summary>
public sealed class TaiXiuMd5RoundStoreTests(PostgresFixture fixture)
{
    private static readonly Dice Fifteen = new(4, 5, 6);
    private static readonly Dice Six = new(1, 2, 3);
    private static readonly Dice Eighteen = new(6, 6, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The commitment ----

    [Fact]
    public async Task The_round_shows_its_md5_before_the_bets_and_the_string_it_was_made_from_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);

        var round = await world.OpenAsync(lease, Ct);
        var md5 = await world.Store.ReadMd5Async(round.Id, Ct);
        var (drawn, key, stored) = await world.CommitmentAsync(round.Id, Ct);

        Assert.Equal(Fifteen, drawn);
        Assert.True(Md5Commitment.IsKey(key));
        Assert.Equal(stored, md5);
        Assert.Equal(Md5Commitment.Md5Of(Md5Commitment.ResultString(round.Sid, Fifteen, key)), md5);
        // Nothing reveals the result of a round taking bets.
        Assert.Null(await world.Store.ReadRevealAsync(round.Id, Ct));

        Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct)).Taken);
        await world.CloseAsync(lease, round.Id, Ct);

        var reveal = await world.Store.ReadRevealAsync(round.Id, Ct);
        Assert.NotNull(reveal);
        Assert.False(reveal.Steered);
        Assert.Equal(Fifteen, reveal.Shown);
        Assert.Equal(md5, Md5Commitment.Md5Of(reveal.ResultString));
        Assert.StartsWith($"#{round.Sid}{{4-5-6}}", reveal.ResultString, StringComparison.Ordinal);
        Assert.Equal(Fifteen, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 10_000 + 19_800, await world.BalanceAsync(a.Main, Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_round_of_game_2100_opens_only_while_its_switch_is_open_and_never_with_a_rake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(lease);

        // V581 brings it in closed.
        Assert.Null(await world.Store.OpenAsync(lease, TaiXiuMd5World.Parameters, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.taixiu_md5_round"));

        await world.AdminAsync($"UPDATE game.game_switch SET open = true WHERE game_id = {TaiXiuMd5World.GameId}", Ct);
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.OpenAsync(lease, new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000), Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, TaiXiuMd5World.Parameters, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.taixiu_md5_round"));
    }

    // ---- Bets and the reserve ----

    /// <summary>
    /// Three bets of odd amounts, both sides: the book is the sum of each bet's ⌊1.98 × stake⌋, the escrow holds max(S, R) all along,
    /// and the round settles to the coin — the winners' returns floored, the house's capital taking the stakes less the returns.
    /// </summary>
    [Theory]
    [InlineData(6, 6, 6)]
    [InlineData(1, 2, 3)]
    public async Task The_winners_take_the_floor_of_198_percent_and_the_house_s_capital_the_stakes_less_the_returns(int die1, int die2, int die3)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var dice = new Dice(die1, die2, die3);
        var world = new TaiXiuMd5World(db, new StackedDraws(dice));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var b = await world.Family.PlayerAsync(100_000, Ct);
        var c = await world.Family.PlayerAsync(100_000, Ct);
        var capital = await world.CapitalAsync(Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PostBetBatchAsync(
            TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 1_001), TaiXiuMd5World.Bet(b, Side.Xiu, 2_003), TaiXiuMd5World.Bet(c, Side.Tai, 3_333)),
            Ct);

        Assert.Equal(3, outcome.Taken.Count);
        // R_tài = 1,981 + 6,599 = 8,580; R_xỉu = 3,965; S = 6,337: a reserve of 2,243, out of the house's capital into the escrow.
        Assert.Equal((8_580L, 3_965L, 2_243L), await world.BookAsync(round.Id, Ct));
        Assert.Equal(8_580, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(capital - 2_243, await world.CapitalAsync(Ct));

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var taiWins = dice.Winner == Side.Tai;
        Assert.Equal(100_000 - 1_001 + (taiWins ? 1_981 : 0), await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(100_000 - 2_003 + (taiWins ? 0 : 3_965), await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(100_000 - 3_333 + (taiWins ? 6_599 : 0), await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(capital + 6_337 - (taiWins ? 8_580 : 3_965), await world.CapitalAsync(Ct));
        Assert.Equal(6_337 - (taiWins ? 8_580 : 3_965), await world.CapitalMovedByAsync(round.Id));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0, await world.FundEntriesAsync());
        var positions = await world.Store.ReadPositionsAsync(round.Id, Ct);
        Assert.All(positions, p => Assert.Equal((0L, 0L), (p.Refund!.Value, p.Rake!.Value)));
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// The owner's decision (2026-12-17): MD5 has no fund; the house pays out of its capital, which may go below zero, with no cap. A bet
    /// at a bet's cap with nothing on the other side is taken whatever the capital holds — here already below zero —; its reserve moves
    /// out of the capital into the escrow, and the win is paid in full: the capital ends down by what the player won.
    /// </summary>
    [Fact]
    public async Task A_bet_on_one_side_alone_is_taken_whatever_the_house_s_capital_holds_and_its_win_paid_out_of_it_below_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(500_000_000, Ct);
        // The capital below zero first: a billion out of it, to a player who plays no part here.
        var elsewhere = await world.Family.PlayerAsync(0, Ct);
        await db.Ledger.PostAsync(Commands.Transfer("test:md5-capital-below-zero", await world.CapitalAccountAsync(Ct), elsewhere.Main, 1_000_000_000), Ct);
        var capital = await world.CapitalAsync(Ct);
        Assert.True(capital <= -1_000_000_000, $"The house's capital is {capital}.");
        var round = await world.OpenAsync(lease, Ct);

        var taken = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 500_000_000)), Ct);

        Assert.Single(taken.Taken);
        Assert.Empty(taken.Refused);
        // ⌊1.98 × 500,000,000⌋ − 500,000,000 = 490,000,000: out of the capital, already below zero, into the escrow beside the stake.
        Assert.Equal((990_000_000L, 0L, 490_000_000L), await world.BookAsync(round.Id, Ct));
        Assert.Equal(990_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(capital - 490_000_000, await world.CapitalAsync(Ct));

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // 4-5-6 is Tài: the whole escrow to the winner, nothing back to the house.
        Assert.Equal(990_000_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(capital - 490_000_000, await world.CapitalAsync(Ct));
        Assert.Equal(-490_000_000, await world.CapitalMovedByAsync(round.Id));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0, await world.FundEntriesAsync());
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_batch_sent_again_after_it_applied_is_read_back_and_moves_nothing_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var batch = TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000), TaiXiuMd5World.AllIn(a, Side.Tai, claimed: 1));

        var first = await world.Store.PostBetBatchAsync(batch, Ct);
        var capital = await world.CapitalAsync(Ct);
        var again = await world.Store.PostBetBatchAsync(batch, Ct);

        Assert.Equal(2, first.Taken.Count);
        Assert.Equal(first.Taken.Keys.Order(), again.Taken.Keys.Order());
        Assert.Equal(capital, await world.CapitalAsync(Ct));
        Assert.Equal(0, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'tx:md5-bet:{round.Id}:%'"));
    }

    [Fact]
    public async Task A_player_holds_one_side_and_the_caps_the_round_was_opened_with()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen), new Md5Limits(2_000, 3_000));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PostBetBatchAsync(
            TaiXiuMd5World.Batch(round.Id,
                TaiXiuMd5World.Bet(a, Side.Tai, 2_001),
                TaiXiuMd5World.Bet(a, Side.Tai, 2_000),
                TaiXiuMd5World.Bet(a, Side.Tai, 1_500),
                TaiXiuMd5World.Bet(a, Side.Xiu, 1_000),
                TaiXiuMd5World.Bet(a, Side.Tai, 1_000)),
            Ct);
        var later = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Xiu, 1_000)), Ct);

        Assert.Equal(
            [BetRefusal.OtherSide, BetRefusal.AboveBetCap, BetRefusal.AboveRoundCap],
            outcome.Refused.Values.Select(refusal => refusal!.Value).Order());
        Assert.Equal(2, outcome.Taken.Count);
        Assert.Equal(BetRefusal.OtherSide, Assert.Single(later.Refused).Value);
        Assert.Equal(3_000, (await world.Store.ReadPositionAsync(round.Id, a.Id, Ct))!.Stake);
        Assert.Equal((2_000L, 3_000L), (await db.ScalarAsync<long>("SELECT bet_cap FROM game.taixiu_md5_round"), await db.ScalarAsync<long>("SELECT round_cap FROM game.taixiu_md5_round")));
    }

    [Fact]
    public async Task An_all_in_stakes_the_main_balance_the_batch_found_under_its_lock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Six));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(123_456, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Xiu, claimed: 999_999)), Ct);

        Assert.Equal(123_456, Assert.Single(outcome.Taken).Value.PlayerSideStake);
        Assert.Equal(0, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(123_456, await db.ScalarAsync<long>("SELECT amount FROM game.bet"));
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // ⌊123,456 × 1.98⌋ = 244,442 (244,442.88).
        Assert.Equal(244_442, await world.BalanceAsync(a.Main, Ct));
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// An all-in above the caps is taken AT them (the lead's N2, 2026-12-14): a bet's cap, then what the round's cap leaves, then refused
    /// for the round cap once less than the minimum is left. Sent again, a batch is read back at what it took — its key is the request
    /// as the client sent it (b, a, side, round), never the amount it was cut to, which the balance it finds a second time would change.
    /// </summary>
    [Fact]
    public async Task An_all_in_above_the_caps_is_taken_at_them_and_the_same_batch_sent_again_is_read_back_at_what_it_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Six), new Md5Limits(2_000, 3_000));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Xiu, claimed: 100_000));

        var cut = await world.Store.PostBetBatchAsync(first, Ct);
        var capital = await world.CapitalAsync(Ct);
        var again = await world.Store.PostBetBatchAsync(first, Ct);

        Assert.Equal(2_000, Assert.Single(cut.Taken).Value.PlayerSideStake);
        Assert.Equal(2_000, Assert.Single(again.Taken).Value.PlayerSideStake);
        Assert.Equal(capital, await world.CapitalAsync(Ct));
        Assert.Equal(98_000, await world.BalanceAsync(a.Main, Ct));

        var rest = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Xiu, claimed: 98_000)), Ct);
        var full = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Xiu, claimed: 97_000)), Ct);

        Assert.Equal(3_000, Assert.Single(rest.Taken).Value.PlayerSideStake);
        Assert.Equal(BetRefusal.AboveRoundCap, Assert.Single(full.Refused).Value);
        Assert.Equal("1000,2000", await db.ScalarAsync<string>("SELECT string_agg(amount::text, ',' ORDER BY amount) FROM game.bet"));
        Assert.Equal(97_000, await world.BalanceAsync(a.Main, Ct));
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Xỉu wins on a six: ⌊2,000 × 1.98⌋ + ⌊1,000 × 1.98⌋ = 3,960 + 1,980.
        Assert.Equal(97_000 + 5_940, await world.BalanceAsync(a.Main, Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task An_all_in_cut_to_the_caps_moves_what_its_cut_amount_adds_to_the_reserve_out_of_the_house_s_capital()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Six), new Md5Limits(2_000, 3_000));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var capital = await world.CapitalAsync(Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Tai, claimed: 100_000)), Ct);

        // Cut to 2,000 a Tài all-in adds ⌊2,000 × 1.98⌋ − 2,000 = 1,960 to the reserve: the house's capital stands behind it (before
        // 2026-12-17 a fund one coin short refused it).
        Assert.Equal(2_000, Assert.Single(outcome.Taken).Value.PlayerSideStake);
        Assert.Equal(98_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(capital - 1_960, await world.CapitalAsync(Ct));
        Assert.Equal(3_960, await world.EscrowAsync(round.Id, Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task The_balanced_store_takes_no_all_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuMd5World.AllIn(a, Side.Tai, 5_000)), Ct));
    }

    /// <summary>
    /// Each version's store stakes its own game's rounds only: the family's (100) handed a round of 2100 refuses it at the door, and MD5's a
    /// round of 100 — nothing written, not a coin moved. Taken, a stake would sit in a house-banked round with no reserve beside it (or a
    /// reserve out of the house's capital in a balanced round): the settlement's brake and the reconciliation would find it later; the door
    /// stops it.
    /// </summary>
    [Fact]
    public async Task Each_version_s_store_refuses_a_batch_for_a_round_of_the_other_version_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var md5Lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var md5 = await world.OpenAsync(md5Lease, Ct);
        var classicLease = await world.Family.LeaseAsync("host-a", Ct);
        var classic = await world.Family.OpenAsync(classicLease, Ct);
        // A batch opens its round's escrow before its transaction, taken or not.
        await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, md5.Id, Ct);
        await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, classic.Id, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Family.Store.PostBetBatchAsync(TaiXiuWorld.Batch(md5.Id, TaiXiuWorld.Bet(a, Side.Tai, 10_000)), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(classic.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.round_player"));
    }

    // ---- Refunds and settlement ----

    [Fact]
    public async Task A_refunded_round_gives_every_stake_back_and_the_house_s_capital_its_reserve()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var b = await world.Family.PlayerAsync(100_000, Ct);
        var capital = await world.CapitalAsync(Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 30_000), TaiXiuMd5World.Bet(b, Side.Tai, 7_000)), Ct);
        Assert.Equal(capital - 36_260, await world.CapitalAsync(Ct));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(capital, await world.CapitalAsync(Ct));
        Assert.Equal(0, await world.CapitalMovedByAsync(round.Id));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Null(await world.Store.ReadRevealAsync(round.Id, Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task A_settlement_sent_again_or_twice_at_once_or_after_one_that_failed_pays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen, Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        // Both of the race below answered false once, under load (2026-12-14), and never since on demand (365 races, 25 to 80 at once):
        // until that is explained, a false says why — and switch 2100 opens only once it is (the lead's M3b).
        var refusals = new ConcurrentQueue<string>();
        world.Store.Refusals = (round, why) => refusals.Enqueue($"round {round}: {why}");

        // Twice at once, then once more.
        var first = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(first.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);
        await world.CloseAsync(lease, first.Id, Ct);
        var raced = await Task.WhenAll(world.Store.SettleAsync(lease, first.Id, Ct), world.Store.SettleAsync(lease, first.Id, Ct));
        Assert.True(raced.Contains(true), $"Both settlements of the race answered false: {string.Join(" | ", refusals)}");
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        Assert.Equal(100_000 + 9_800, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:md5-settle:{first.Id}'"));

        // A settlement that broke before its COMMIT applied nothing: the next one pays the same win, once.
        var second = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(second.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);
        await world.CloseAsync(lease, second.Id, Ct);
        db.Ledger.FaultInjector = (at, _, _) => at == LedgerFaultPoint.BeforeCommit ? throw new IOException("crash before the commit") : Task.CompletedTask;
        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.SettleAsync(lease, second.Id, Ct));
        db.Ledger.FaultInjector = null;
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(second.Id, Ct))!.Status);

        Assert.True(await world.Store.SettleAsync(lease, second.Id, Ct));
        Assert.Equal(100_000 + 2 * 9_800, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(19_800, (await world.Store.ReadPositionAsync(second.Id, a.Id, Ct))!.Payout);
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// What the race above prints if both of it answer false again: the reason of each false, and for a transition that did not apply,
    /// the round as the refusing transaction saw it — here a lease that is not the holder's, with a bet and without one.
    /// </summary>
    [Fact]
    public async Task A_settlement_that_answers_false_says_why_to_a_test_listening()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen, Fifteen));
        var lease = await world.StartAsync(Ct);
        var stale = lease with { Epoch = lease.Epoch + 1 };
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var refusals = new ConcurrentQueue<(long Round, string Why)>();
        world.Store.Refusals = (round, why) => refusals.Enqueue((round, why));

        var bet = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(bet.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);
        await world.CloseAsync(lease, bet.Id, Ct);
        Assert.False(await world.Store.SettleAsync(lease, bet.Id, TimeSpan.FromHours(1), Ct));
        Assert.False(await world.Store.SettleAsync(stale, bet.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, bet.Id, Ct));

        var nobody = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, nobody.Id, Ct);
        Assert.False(await world.Store.SettleAsync(stale, nobody.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, nobody.Id, Ct));

        var told = refusals.ToArray();
        Assert.Equal([bet.Id, bet.Id, nobody.Id], told.Select(refusal => refusal.Round));
        Assert.Equal("not yet due", told[0].Why);
        Assert.Matches(
            @"^The round transition did not apply: status Closed, closed_at \S+, clock \S+, host \S+ \(-?\d+ ms from clock\), due true, lease held false, positions true\.$",
            told[1].Why);
        Assert.Matches(
            @"^nobody seen, and the transition did not apply: status Closed, closed_at \S+, clock \S+, host \S+ \(-?\d+ ms from clock\), due true, lease held false, positions false$",
            told[2].Why);
        await AssertCleanAsync(world);
    }

    // ---- The session detail (2009) and the caps a refusal names ----

    /// <summary>
    /// What 2009 shows of a session (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.7, §6; the lane's M3b): nothing while it runs or waits to be
    /// paid — not its dice, not its key —; settled, the dice shown, the <c>rs</c> that hashes to its md5, and every bet in the order placed;
    /// refunded whole, its md5 and its bets, no dice and no <c>rs</c>. A session that is not this game's, or none, reads nothing. The caps
    /// a round was opened with are read back from its commitment.
    /// </summary>
    [Fact]
    public async Task A_session_is_read_once_it_ended_settled_with_its_rs_or_refunded_whole_without_dice_and_never_while_it_runs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen, Six), new Md5Limits(20_000, 30_000));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var b = await world.Family.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        Assert.Equal(new Md5Limits(20_000, 30_000), await world.Store.ReadLimitsAsync(settled.Id, Ct));
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(settled.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(settled.Id, TaiXiuMd5World.Bet(b, Side.Xiu, 5_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(settled.Id, TaiXiuMd5World.Bet(a, Side.Tai, 2_000)), Ct);
        // Taking bets: nothing, whatever is asked.
        Assert.Null(await world.Store.ReadSessionAsync(settled.Sid, 100, Ct));
        await world.CloseAsync(lease, settled.Id, Ct);
        // Closed, the dice not yet paid on: nothing either.
        Assert.Null(await world.Store.ReadSessionAsync(settled.Sid, 100, Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        var (_, key, md5) = await world.CommitmentAsync(settled.Id, Ct);
        var session = await world.Store.ReadSessionAsync(settled.Sid, 100, Ct);
        Assert.NotNull(session);
        Assert.True(session.Settled);
        Assert.Equal(settled.Sid, session.Sid);
        // When it opened as the round holds it now (the close moved its times back to make it due).
        Assert.Equal((await world.Store.ReadRoundAsync(settled.Id, Ct))!.OpensAt, session.OpensAt);
        Assert.Equal(md5, session.Md5);
        Assert.Equal(Fifteen, session.Shown);
        Assert.Equal(Md5Commitment.ResultString(settled.Sid, Fifteen, key), session.ResultString);
        Assert.Equal(md5, Md5Commitment.Md5Of(session.ResultString!));
        Assert.Equal(
            [(a.Id, Side.Tai, 10_000L), (b.Id, Side.Xiu, 5_000L), (a.Id, Side.Tai, 2_000L)],
            session.Bets.Select(bet => (bet.PlayerId, bet.Side, bet.Amount)));
        Assert.Equal($"name{a.Id}", session.Bets[0].DisplayName);
        // The newest bets when there are more than asked for, still in the order placed.
        Assert.Equal([5_000L, 2_000L], (await world.Store.ReadSessionAsync(settled.Sid, 2, Ct))!.Bets.Select(bet => bet.Amount));

        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(refunded.Id, TaiXiuMd5World.Bet(b, Side.Tai, 3_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.Null(await world.Store.ReadSessionAsync(refunded.Sid, 100, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var voided = await world.Store.ReadSessionAsync(refunded.Sid, 100, Ct);
        Assert.NotNull(voided);
        Assert.False(voided.Settled);
        Assert.Null(voided.Shown);
        Assert.Null(voided.ResultString);
        Assert.Equal((await world.CommitmentAsync(refunded.Id, Ct)).Md5, voided.Md5);
        Assert.Equal([(b.Id, Side.Tai, 3_000L)], voided.Bets.Select(bet => (bet.PlayerId, bet.Side, bet.Amount)));

        // No session of this number, no round of this id: nothing.
        Assert.Null(await world.Store.ReadSessionAsync(refunded.Sid + 1, 100, Ct));
        Assert.Null(await world.Store.ReadLimitsAsync(refunded.Id + 1_000, Ct));
        await AssertCleanAsync(world);
    }

    // ---- The brake ----

    /// <summary>
    /// What a settlement or a refund would pay on a book or an outcome a bug had stored: an escrow that does not hold the stakes and the
    /// reserve — no more, no less — an outcome that pays more than the escrow holds, a position without the outcome of a house-banked round.
    /// The brake (CLAUDE.md rule 16) refuses it whole: it says so, the round stays frozen where it was, and the ledger has not moved a coin —
    /// nothing is paid out of the house's capital past what the round brought in. Since V603 no role writes the book once the round is no
    /// longer open (GAM03), so a broken reserve here is one a batch stored while the round was open, or one rewritten past the triggers as
    /// below (CorruptAsync): the brake stays the one check between such a reserve and the capital at the settlement. Each case is one only a part of
    /// the brake catches: the escrow's balance (void, reserve − 1), what the escrow can pay (settle, payout + 1), the stored outcome
    /// (settle, refund = 1).
    /// </summary>
    [Theory]
    [InlineData(true, "UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {round}")]
    [InlineData(true, "UPDATE game.taixiu_md5_round SET reserve = reserve - 1 WHERE round_id = {round}")]
    [InlineData(true, "UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {round}")]
    [InlineData(true, "UPDATE game.round_player SET refund = 1 WHERE round_id = {round}")]
    [InlineData(false, "UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {round}")]
    [InlineData(false, "UPDATE game.taixiu_md5_round SET reserve = reserve - 1 WHERE round_id = {round}")]
    public async Task A_settlement_or_a_refund_the_escrow_does_not_hold_as_stored_is_refused_whole_and_moves_nothing(bool settle, string corruption)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        // Tài alone: a stake of 10,000, a return of 19,800, a reserve of 9,800 — the escrow holds 19,800, and Tài wins (4-5-6) all of it.
        Assert.Single((await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct)).Taken);
        RoundStatus frozen;
        if (settle)
        {
            await world.CloseAsync(lease, round.Id, Ct);
            frozen = RoundStatus.Closed;
        }
        else
        {
            Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
            frozen = RoundStatus.Voiding;
        }

        await world.CorruptAsync(corruption.Replace("{round}", round.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<EscrowMismatchException>(() => settle ? world.Store.SettleAsync(lease, round.Id, Ct) : world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(frozen, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(19_800, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(-9_800, await world.CapitalMovedByAsync(round.Id));
    }

    // ---- Races on the house's capital ----

    /// <summary>
    /// Two batches, each on its own connection, and a transfer between a player and the house's capital — all three in flight at once (the
    /// lead's condition to plan M1, 2026-12-17: a real race, behind a barrier). The barrier is the capital's row, held by the test until all
    /// three wait (on it, or on the round's escrow the first batch holds): then let go. The capital is among the accounts each batch locks,
    /// last (the highest id); every one goes through, none waits on another in a cycle, and the books add up to the coin.
    /// <list type="bullet">
    /// <item>Both on Tài: the reserve grows twice, to 1,960,000.</item>
    /// <item>Tài against Xỉu (the lead's money review of M1: with one side the reserve only adds up, and a lost update would not show in the
    /// escrow): whichever goes first moves a reserve of 980,000 out of the capital, and the other gives it back — the book is balanced. A
    /// batch that read the round's book or reserve as it stood before the other's commit would leave the 980,000 in the escrow.</item>
    /// </list>
    /// </summary>
    [Theory]
    [InlineData(Side.Tai, 3_960_000L, 0L, 1_960_000L)]
    [InlineData(Side.Xiu, 1_980_000L, 1_980_000L, 0L)]
    public async Task Two_batches_and_a_transfer_of_the_house_s_capital_in_flight_at_once_all_go_through_in_turn_on_its_lock(
        Side second, long returnTai, long returnXiu, long reserve)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var b = await world.Family.PlayerAsync(1_000_000, Ct);
        var c = await world.Family.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        // The batches open the round's escrow before their transaction: opened here, so that it is no part of the race.
        await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, round.Id, Ct);
        var house = await world.CapitalAccountAsync(Ct);
        var capital = await world.CapitalAsync(Ct);

        Task<BetBatchOutcome> first, other;
        Task transfer;
        await using (var barrier = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var hold = await barrier.BeginTransactionAsync(Ct);
            await using (var take = new NpgsqlCommand($"SELECT 1 FROM ledger.account WHERE id = {house.Value} FOR UPDATE", barrier, hold))
            {
                await take.ExecuteNonQueryAsync(Ct);
            }

            first = Task.Run(() => world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 1_000_000)), Ct), Ct);
            other = Task.Run(() => world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(b, second, 1_000_000)), Ct), Ct);
            transfer = Task.Run(() => db.Ledger.PostAsync(Commands.Transfer("test:md5-race-out", c.Main, house, 400_000), Ct), Ct);

            // All three wait at once — the runtime role gives up at its lock timeout (5 s): let go as soon as they do.
            var waiting = 0L;
            for (var tries = 0; tries < 200 && waiting < 3; tries++)
            {
                await Task.Delay(10, Ct);
                waiting = await db.ScalarAsync<long>(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0");
            }

            Assert.Equal(3, waiting);
            await hold.RollbackAsync(Ct);
        }

        var outcomes = await Task.WhenAll(first, other);
        await transfer;

        Assert.All(outcomes, o => Assert.Single(o.Taken));
        // S = 2,000,000: the reserve is max(R_tài, R_xỉu) − S out of the capital, and the transfer's 400,000 into it.
        Assert.Equal((returnTai, returnXiu, reserve), await world.BookAsync(round.Id, Ct));
        Assert.Equal(2_000_000 + reserve, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(capital - reserve + 400_000, await world.CapitalAsync(Ct));
        Assert.Equal(600_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(2, await db.ScalarAsync<long>("SELECT count(*) FROM game.bet"));
        await AssertCleanAsync(world);
    }

    // ---- The levers ----

    /// <summary>
    /// The owner's decision (2026-12-14): a result set for the round being closed is shown, though the rs then no longer hashes to the
    /// md5 shown before the bets. The commitment is never rewritten: what was drawn stays beside what was shown.
    /// </summary>
    [Fact]
    public async Task A_result_set_for_the_round_is_shown_and_the_string_tells_it_while_the_commitment_keeps_what_was_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Eighteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var b = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var md5 = await world.Store.ReadMd5Async(round.Id, Ct);
        await world.AdminAsync($"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5World.GameId}, 1, 2, 3, 'admin:tester')", Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000), TaiXiuMd5World.Bet(b, Side.Xiu, 10_000)), Ct);

        await world.CloseAsync(lease, round.Id, Ct);

        var reveal = await world.Store.ReadRevealAsync(round.Id, Ct);
        Assert.NotNull(reveal);
        Assert.True(reveal.Steered);
        Assert.Equal((Eighteen, Six), (reveal.Drawn, reveal.Shown));
        Assert.NotEqual(md5, Md5Commitment.Md5Of(reveal.ResultString));
        var (keptDice, _, keptMd5) = await world.CommitmentAsync(round.Id, Ct);
        Assert.Equal((Eighteen, md5), (keptDice, keptMd5));
        Assert.Equal(Six, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);
        Assert.Equal(round.Id, await db.ScalarAsync<long>("SELECT applied_round_id FROM game.taixiu_result_override WHERE status = 2"));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(90_000 + 19_800, await world.BalanceAsync(b.Main, Ct));
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// Auto-lose on every round: the side the real player staked less on wins. Dice drawn on that side already are kept — the rs still
    /// hashes to the md5 — and dice drawn on the other are replaced by a roll on it.
    /// </summary>
    [Theory]
    [InlineData(6, 6, 6, true)]
    [InlineData(1, 2, 3, false)]
    public async Task Auto_lose_makes_the_real_players_heavier_side_lose_keeping_drawn_dice_that_already_do(int die1, int die2, int die3, bool steered)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var drawn = new Dice(die1, die2, die3);
        var world = new TaiXiuMd5World(db, new StackedDraws(drawn));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        await world.AdminAsync($"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES ({TaiXiuMd5World.GameId}, true, 100, 'admin:tester')", Ct);
        var round = await world.OpenAsync(lease, Ct);
        var md5 = await world.Store.ReadMd5Async(round.Id, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);

        await world.CloseAsync(lease, round.Id, Ct);

        var reveal = await world.Store.ReadRevealAsync(round.Id, Ct);
        Assert.NotNull(reveal);
        Assert.Equal(Side.Xiu, reveal.Shown.Winner);
        Assert.Equal(steered, reveal.Steered);
        Assert.Equal(!steered, md5 == Md5Commitment.Md5Of(reveal.ResultString));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(a.Main, Ct));
        await AssertCleanAsync(world);
    }

    // ---- What the roles may do ----

    [Fact]
    public async Task The_runtime_writes_a_commitment_once_and_never_rewrites_its_result_and_the_admin_board_never_reads_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(Ct);
        var round = await world.OpenAsync(lease, Ct);

        foreach (var write in new[]
                 {
                     "UPDATE game.taixiu_md5_round SET die1 = 1",
                     "UPDATE game.taixiu_md5_round SET key = repeat('A', 32)",
                     "UPDATE game.taixiu_md5_round SET md5 = md5('x')",
                     "UPDATE game.taixiu_md5_round SET sid = sid + 1",
                     "UPDATE game.taixiu_md5_round SET bet_cap = 1",
                     "DELETE FROM game.taixiu_md5_round",
                     "UPDATE game.house_fund SET account_id = account_id",
                     "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES (2100, 1, 'admin:tester', 'x', gen_random_uuid())",
                 })
        {
            await using var command = db.App.CreateCommand(write);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE admin_board_reader", connection, transaction))
            {
                await role.ExecuteNonQueryAsync(Ct);
            }

            await using var read = new NpgsqlCommand("SELECT key FROM game.taixiu_md5_round", connection, transaction);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Ct))).SqlState);
        }

        // Written once, with its round: a second commitment of the round is refused, and an md5 that is not the string's whatever role.
        await using (var again = db.Admin.CreateCommand(
            $"INSERT INTO game.taixiu_md5_round (round_id, game_id, sid, die1, die2, die3, key, md5, bet_cap, round_cap) SELECT id, game_id, sid, 1, 1, 1, repeat('A', 32), md5('#' || sid || '{{1-1-1}}' || repeat('A', 32)), 1, 1 FROM game.round WHERE id = {round.Id}"))
        {
            Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => again.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        // Since V603 the owner's rewrite of the dice is refused by its row guard first (GAM04); past the triggers, the md5's CHECK still holds.
        var forge = $"UPDATE game.taixiu_md5_round SET die1 = CASE WHEN die1 = 1 THEN 2 ELSE 1 END WHERE round_id = {round.Id}";
        await using (var forged = db.Admin.CreateCommand(forge))
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => forged.ExecuteNonQueryAsync(Ct));
            Assert.Equal(("GAM04", (string?)null), (refused.SqlState, refused.ConstraintName));
        }

        var pastTriggers = await Assert.ThrowsAsync<PostgresException>(() => world.CorruptAsync(forge, Ct));
        Assert.Equal(("23514", "ck_taixiu_md5_round_md5"), (pastTriggers.SqlState, pastTriggers.ConstraintName));
    }

    [Fact]
    public async Task A_fund_is_never_below_zero_and_its_kind_can_never_allow_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(Ct);
        Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(1_000, Ct));
        var fund = await world.FundAccountAsync(Ct);
        var capital = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);

        await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(Commands.Transfer("test:fund-out", fund, capital, 1_001), Ct));

        await using var negative = db.Admin.CreateCommand("UPDATE ledger.account_kind SET allow_negative = true WHERE code = 75");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => negative.ExecuteNonQueryAsync(Ct));
        Assert.Contains(refused.SqlState, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.ForeignKeyViolation });
        Assert.Equal(1_000, await world.FundAsync(Ct));
    }

    // ---- The fund's moves (kept, with the fund, until step 4 drops them) ----

    [Fact]
    public async Task A_move_is_carried_out_once_refused_when_it_would_empty_the_fund_below_zero_and_left_alone_once_answered()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db);
        await world.StartAsync(Ct);

        var filled = Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(10_000_000_000, Ct));
        Assert.Equal(10_000_000_000, filled.FundAfter);

        var tooMuch = await world.WriteMoveAsync(-10_000_000_001, Ct);
        Assert.Equal(new HouseFundMoveOutcome.Refused(HouseFundRefusal.ShortOfFunds), await world.Funds.MoveAsync(new HouseFundMove(tooMuch, TaiXiuMd5World.GameId, -10_000_000_001), Ct));
        Assert.Equal((short)HouseFundMoveStatus.Refused, await db.ScalarAsync<short>($"SELECT status FROM game.house_fund_move WHERE id = {tooMuch}"));
        // Answered: carried out again, it finds nothing waiting and moves nothing.
        Assert.IsType<HouseFundMoveOutcome.Gone>(await world.Funds.MoveAsync(new HouseFundMove(tooMuch, TaiXiuMd5World.GameId, -10_000_000_001), Ct));

        var emptied = await world.WriteMoveAsync(-4_000_000_000, Ct);
        var move = new HouseFundMove(emptied, TaiXiuMd5World.GameId, -4_000_000_000);
        var done = Assert.IsType<HouseFundMoveOutcome.Done>(await world.Funds.MoveAsync(move, Ct));
        var replayed = Assert.IsType<HouseFundMoveOutcome.Done>(await world.Funds.MoveAsync(move, Ct));

        Assert.Equal((6_000_000_000L, false), (done.FundAfter, done.Replayed));
        Assert.Equal((6_000_000_000L, true, done.TransactionId), (replayed.FundAfter, replayed.Replayed, replayed.TransactionId));
        Assert.Equal(6_000_000_000, await world.FundAsync(Ct));
        Assert.Empty(await world.Funds.ReadWaitingAsync(10, Ct));
        await AssertCleanAsync(world);
    }

    // ---- The reconciliation ----

    [Fact]
    public async Task The_books_of_both_tai_xiu_versions_reconcile_clean_side_by_side()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, _, _) = await MixedAsync(db);

        await AssertCleanAsync(world);
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE game_id = 100 AND status = 3"));
        Assert.Equal(2, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE game_id = 2100"));
    }

    public static TheoryData<string, string, ReconciliationCheck> Corruptions => new()
    {
        { "settled", "UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {settled} AND payout > 0", ReconciliationCheck.Md5PayoutFollowsItsDice },
        { "settled", "UPDATE game.round_player SET refund = 1 WHERE round_id = {settled}", ReconciliationCheck.Md5PayoutFollowsItsDice },
        // The settled round shows 1-2-3 (Xỉu, its result set): the same positions under Tài's dice.
        { "settled", "UPDATE game.round SET die1 = 6, die2 = 6, die3 = 6 WHERE id = {settled}", ReconciliationCheck.Md5PayoutFollowsItsDice },
        { "live", "UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {live}", ReconciliationCheck.Md5BookIsItsBets },
        { "live", "UPDATE game.taixiu_md5_round SET return_tai = return_tai + 1, return_xiu = return_xiu + 1 WHERE round_id = {live}", ReconciliationCheck.Md5BookIsItsBets },
        // Kind 20: the round's escrow (AccountKind.RoundEscrow).
        { "live", "UPDATE ledger.account SET balance = balance + 1 WHERE kind = 20 AND owner_id = {live}", ReconciliationCheck.HouseFundRoundEscrowHoldsItsReserve },
        { "live", "UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {live}", ReconciliationCheck.HouseFundRoundNetsItsOutcome },
        // The settled round's winner took the escrow whole (its settlement has no entry on the house's capital): its bet moved the reserve.
        { "settled", "UPDATE ledger.entry SET amount = amount + 1 WHERE transaction_id IN (SELECT id FROM ledger.transaction WHERE idempotency_key LIKE 'tx:md5-bet:{settled}:%') AND account_id = (SELECT id FROM ledger.account WHERE kind = 31)", ReconciliationCheck.HouseFundRoundNetsItsOutcome },
        // The settled round's bet moved its reserve out of the game's fund instead: since V770 a round never moves the fund.
        { "settled", "UPDATE ledger.entry SET account_id = (SELECT account_id FROM game.house_fund) WHERE transaction_id IN (SELECT id FROM ledger.transaction WHERE idempotency_key LIKE 'tx:md5-bet:{settled}:%') AND account_id = (SELECT id FROM ledger.account WHERE kind = 31)", ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves },
        { "settled", "DELETE FROM game.taixiu_md5_round WHERE round_id = {settled}", ReconciliationCheck.Md5RoundHasItsCommitment },
        { "classic", "INSERT INTO game.house_fund (game_id, account_id) SELECT 100, id FROM ledger.account WHERE kind = 31", ReconciliationCheck.Md5RoundHasItsCommitment },
        { "settled", "UPDATE game.taixiu_md5_round SET sid = sid + 1000, md5 = md5('#' || (sid + 1000) || '{' || die1 || '-' || die2 || '-' || die3 || '}' || key) WHERE round_id = {settled}", ReconciliationCheck.Md5RoundHasItsCommitment },
        // The settled round's bet said to be the classic round's: what the capital moved for the round no longer nets its outcome.
        { "settled", "UPDATE ledger.transaction SET reference_id = {classic} WHERE idempotency_key LIKE 'tx:md5-bet:{settled}:%'", ReconciliationCheck.HouseFundRoundNetsItsOutcome },
        { "settled", "UPDATE game.house_fund_move SET status = 2, fund_after = NULL, answer = 'x'", ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves },
        { "settled", "UPDATE game.house_fund_move SET amount = amount + 1", ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves },
        { "settled", "UPDATE ledger.account SET owner_id = 2101 WHERE kind = 75", ReconciliationCheck.HouseFundMovesOnlyWithItsRoundsAndMoves },
    };

    /// <summary>Each check sees its own: a corruption a bug upstream would leave turns it red.</summary>
    [Theory]
    [MemberData(nameof(Corruptions))]
    public async Task The_reconciliation_reports_what_a_bug_upstream_would_leave(string _, string corruption, ReconciliationCheck expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, classic, settled, live) = await MixedAsync(db);
        await AssertCleanAsync(world);

        await world.CorruptAsync(
            corruption.Replace("{settled}", settled.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{live}", live.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{classic}", classic.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
            Ct);

        var report = await world.ReconcileAsync(Ct);
        Assert.Contains(report.Violations, v => v.Check == expected);
    }

    /// <summary>
    /// The round checks of the house-banked games read the live rounds and those that ended in the window (M4 N1, the lead's plan approval
    /// 2026-12-15; <see cref="LedgerReconciler.HouseFundCheckWindow"/>): a round that ended before it is not read again — what was
    /// reported of it while it was recent (the theory above) no longer is — unless the house's capital moves for it again (a transaction
    /// of the round made in the window with an entry on the capital). The window opens two hours before the last run that completed, here
    /// five minutes old, as the worker's runs go (step M5b: ReconciliationWindowTests).
    /// </summary>
    [Fact]
    public async Task A_round_that_ended_before_the_window_is_not_read_again_unless_the_house_s_capital_moves_for_it_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ReconcileRunRows.CompletedAsync(db, "5 minutes");
        var (world, _, settled, _) = await MixedAsync(db);
        await AssertCleanAsync(world);
        var transactionsOfTheRound = $"reference_kind = {(short)LedgerReferenceKind.GameRound} AND reference_id = {settled}";

        // Ended three hours ago, and its book and a position rewritten since. Three of these checks would see it while it was recent
        // (Md5BookIsItsBets, Md5PayoutFollowsItsDice, HouseFundRoundNetsItsOutcome); none reads it now. The position stays reported by
        // the family's own check, which reads every round: the window narrows what these checks read, not what the run guards.
        await world.CorruptAsync(
            $"""
            UPDATE game.round
               SET opens_at = opens_at - interval '3 hours', closes_at = closes_at - interval '3 hours',
                   closed_at = closed_at - interval '3 hours', settled_at = settled_at - interval '3 hours'
             WHERE id = {settled};
            UPDATE ledger.entry SET created_at = created_at - interval '3 hours'
             WHERE transaction_id IN (SELECT id FROM ledger.transaction WHERE {transactionsOfTheRound});
            UPDATE ledger.transaction SET created_at = created_at - interval '3 hours' WHERE {transactionsOfTheRound};
            UPDATE game.taixiu_md5_round SET reserve = reserve + 1 WHERE round_id = {settled};
            UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {settled} AND payout > 0;
            """,
            Ct);
        Assert.Equivalent(
            new[] { (ReconciliationCheck.RoundPaidEachPlayerItsOutcome, (long?)settled) },
            (await world.ReconcileAsync(Ct)).Violations.Select(v => (v.Check, v.Subject)).ToArray(),
            strict: true);

        // The capital moves for it again (a transaction of the round made now, with an entry on the capital): its net is read again.
        await world.CorruptAsync($"UPDATE ledger.transaction SET created_at = clock_timestamp() WHERE {transactionsOfTheRound} AND idempotency_key LIKE 'tx:md5-bet:%'", Ct);
        Assert.Equivalent(
            new[] { (ReconciliationCheck.RoundPaidEachPlayerItsOutcome, (long?)settled), (ReconciliationCheck.HouseFundRoundNetsItsOutcome, (long?)settled) },
            (await world.ReconcileAsync(Ct)).Violations.Select(v => (v.Check, v.Subject)).ToArray(),
            strict: true);
    }

    /// <summary>
    /// One database with a round of each version: Tài Xỉu (100) settled, MD5 (2100) settled with a result set, and MD5 live with bets on
    /// both sides — and one move of the fund done, as the worker still carries them out until step 4 drops the fund.
    /// </summary>
    private static async Task<(TaiXiuMd5World World, long Classic, long Settled, long Live)> MixedAsync(TestDatabase db)
    {
        var world = new TaiXiuMd5World(db, new StackedDraws(Eighteen, Fifteen));
        var md5Lease = await world.StartAsync(Ct);
        Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(1_000, Ct));
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var b = await world.Family.PlayerAsync(1_000_000, Ct);

        var classicLease = await world.Family.LeaseAsync("host-a", Ct);
        var classic = await world.Family.OpenAsync(classicLease, Ct);
        await world.Family.Store.PostBetBatchAsync(TaiXiuWorld.Batch(classic.Id, TaiXiuWorld.Bet(a, Side.Tai, 50_000), TaiXiuWorld.Bet(b, Side.Xiu, 20_000)), Ct);
        await world.Family.MakeDueAsync(classic.Id, Ct);
        Assert.True(await world.Family.Store.CloseAsync(classicLease, classic.Id, Fifteen, Ct));
        Assert.True(await world.Family.Store.SettleAsync(classicLease, classic.Id, Ct));

        var settled = await world.OpenAsync(md5Lease, Ct);
        await world.AdminAsync($"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5World.GameId}, 1, 2, 3, 'admin:tester')", Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(settled.Id, TaiXiuMd5World.Bet(a, Side.Xiu, 33_333)), Ct);
        await world.CloseAsync(md5Lease, settled.Id, Ct);
        Assert.True(await world.Store.SettleAsync(md5Lease, settled.Id, Ct));

        var live = await world.OpenAsync(md5Lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(live.Id, TaiXiuMd5World.Bet(a, Side.Tai, 40_001), TaiXiuMd5World.Bet(b, Side.Xiu, 10_000)), Ct);
        Assert.True((await world.BookAsync(live.Id, Ct)).Reserve > 0);
        return (world, classic.Id, settled.Id, live.Id);
    }

    private static async Task AssertCleanAsync(TaiXiuMd5World world)
    {
        var report = await world.ReconcileAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }
}

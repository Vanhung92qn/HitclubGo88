using Games.Keno;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// Keno's jackpots JP6 and JP8 (docs/THIET-KE-KENO.md §4.15; V243), model A version 2, on the real store and database: an operator's ask is laid at
/// the close on a ticket of its tier — a player's first, else one the virtual table showed —, every ticket of the tier the balls hold shares the pool,
/// the players' shares are paid by the house through the ledger before the round settles, once, under the pop's key; a set result goes first, auto-lose
/// gives way to a pop, one pop a round; the database refuses a pop off its tier or off its round's balls; the reconciler checks the shares.
/// </summary>
public sealed class KenoJackpotTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long SixSeed = 50_000_000;
    private const long EightSeed = 500_000_000;
    private const short Six = 4156;
    private const short Eight = 4158;

    private static readonly int[] OneToSix = [1, 2, 3, 4, 5, 6];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The virtual table: a name on the same six numbers as the player's ticket (30,000), a name on six others, two names on eights.
    // Their ids are below 9,000: the test players are numbered from 9,001 (TaiXiuWorld), and a name sharing a real player's id is refused.
    private static readonly KenoJackpotClose Shown = new(
    [
        new KenoShownTicket(4001, "Thu Trang", 1, OneToSix, 30_000),
        new KenoShownTicket(4002, "Hoang Nam", 2, [31, 32, 33, 34, 35, 36], 20_000),
        new KenoShownTicket(4003, "Duc Anh", 3, [11, 12, 13, 14, 15, 16, 17, 18], 50_000),
        new KenoShownTicket(4002, "Hoang Nam", 4, [21, 22, 23, 24, 25, 26, 27, 28], 10_000),
    ]);

    [Fact]
    public async Task A_JP6_ask_pops_on_the_players_ticket_shared_with_the_names_on_it_and_the_house_pays_the_player_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);

        // Laid on the player's ticket: its six numbers among the ten; the pool with this round's part, 100 basis points of every six-number ticket.
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.True(closed.Steered);
        Assert.All(OneToSix, number => Assert.True(closed.Balls!.Contains(number)));
        Assert.Equal(6, pop.Gate);
        Assert.Equal(OneToSix, pop.Results!);
        Assert.Equal(SixSeed + (10_000 + 30_000 + 20_000) / 100, pop.Amount);

        // Shared by stake among every six-number ticket the balls hold: the player 10,000, Thu Trang 30,000 (Hoang Nam's six are not all drawn).
        var shares = await new JackpotStore(db.App).ReadSharesAsync(pop.Id, int.MaxValue, Ct);
        Assert.Equal(pop.Amount, shares.Sum(share => share.Won));
        var mine = Assert.Single(shares, share => share.Wallet);
        Assert.Equal((player.Id, "name" + player.Id, 10_000L, pop.Amount!.Value / 4), (mine.PlayerId, mine.DisplayName, mine.Stake, mine.Won));
        Assert.Contains(shares, share => share is { PlayerId: 4001, DisplayName: "Thu Trang", Stake: 30_000, Wallet: false });
        Assert.DoesNotContain(shares, share => share.PlayerId == 4002 && closed.Balls!.Order.Intersect([31, 32, 33, 34, 35, 36]).Count() < 6);

        // What the history shows: the round's ten balls and each winner's numbers.
        Assert.Equal(string.Join(',', closed.Balls!.Order), await db.ScalarAsync<string>($"SELECT array_to_string(balls, ',') FROM game.keno_jackpot_round WHERE pop_id = {pop.Id}"));
        Assert.Equal("1,2,3,4,5,6", await db.ScalarAsync<string>($"SELECT array_to_string(numbers, ',') FROM game.keno_jackpot_ticket WHERE pop_id = {pop.Id} AND player_id = {player.Id}"));
        Assert.Equal(shares.Count, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_jackpot_ticket WHERE pop_id = {pop.Id}"));

        // The JP6 pool back to its seed; JP8 grew by its tickets: 100 basis points of the names' 60,000.
        Assert.Equal(SixSeed, (await new JackpotStore(db.App).ReadPoolAsync(Six, Ct))!.Amount);
        Assert.Equal(EightSeed + 600, (await new JackpotStore(db.App).ReadPoolAsync(Eight, Ct))!.Amount);
        Assert.Equal(0L, await PayoutsAsync(db));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));

        await world.SettleAsync(lease, round.Id, Ct);

        // The ticket's line pays six of six nothing (it is the jackpot's); the house paid the share, in its own transfer, before the round's settlement.
        Assert.Equal(Funds - 10_000 + mine.Won, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT returned FROM game.keno_round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
        Assert.Equal(1L, await PayoutsAsync(db));
        Assert.Equal(-mine.Won, await db.ScalarAsync<long>(
            $"""
            SELECT e.amount FROM ledger.entry AS e
              JOIN ledger.transaction AS t ON t.id = e.transaction_id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {pop.Id} AND t.kind = {(short)TransactionKind.Transfer} AND a.kind = {(short)AccountKind.HouseCapital}
            """));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop})
                 < (SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.KenoRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle})
            """));
        Assert.Equal(0L, await UnbalancedAsync(db));
        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// 🔴 The history lists a pop only once its round is settled: the round pops at its close, and the pop's row holds the round's ten balls — listed
    /// then, the popup would show them before they fall (the lead's sweep of 2026-11-06 found it). Settled: the row, its balls, its winner's numbers.
    /// </summary>
    [Fact]
    public async Task The_history_lists_a_pop_only_once_its_round_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);
        var history = new KenoHistoryStore(db.App, KenoWorld.GameId);

        var (closed, closedCount) = await history.ReadJackpotHistoryAsync(0, 4, 25, Ct);
        Assert.Empty(closed);
        Assert.Equal(0L, closedCount);

        await world.SettleAsync(lease, round.Id, Ct);
        var (settled, settledCount) = await history.ReadJackpotHistoryAsync(0, 4, 25, Ct);

        Assert.Equal(1L, settledCount);
        var row = Assert.Single(settled);
        Assert.Equal((pop.Id, JackpotTier.Six, round.Gn, pop.Amount!.Value), (row.PopId, row.Tier, row.Gn, row.Amount));
        Assert.Equal((await world.Store.ReadRoundAsync(round.Id, Ct))!.Balls!.Order, row.Balls!);
        Assert.Equal(OneToSix, Assert.Single(row.Winners, winner => winner.PlayerId == player.Id).Numbers!);
    }

    /// <summary>
    /// The lobby's icon reads a tier's pool as the game has told it: while the round that popped it is closed, the amount it popped — not the seed
    /// the pop left, which would tell it popped before the balls fall —; once it is settled, the pool. The other tier is its pool all along.
    /// </summary>
    [Fact]
    public async Task The_lobby_shows_a_popped_pool_at_what_it_popped_until_its_round_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, _, pop) = await PopOnAPlayerAsync(db);
        var history = new KenoHistoryStore(db.App, KenoWorld.GameId);
        var six = await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 4156");
        var eight = await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 4158");
        Assert.NotEqual(pop.Amount!.Value, six);

        Assert.Equal(pop.Amount!.Value, await history.ReadShownPoolAsync(JackpotTier.Six, Ct));
        Assert.Equal(eight, await history.ReadShownPoolAsync(JackpotTier.Eight, Ct));

        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(six, await history.ReadShownPoolAsync(JackpotTier.Six, Ct));
        Assert.Equal(eight, await history.ReadShownPoolAsync(JackpotTier.Eight, Ct));
    }

    /// <summary>A settlement that died once the shares' transfer had committed is run again: the transfer is found applied under the pop's key.</summary>
    [Fact]
    public async Task A_settlement_run_again_after_the_shares_were_paid_does_not_pay_them_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);

        var first = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, Six, round.Id, Ct);
        Assert.Equal((pop.Id, 1, true), (first!.PopId, first.Players, first.AppliedNow));
        await world.SettleAsync(lease, round.Id, Ct);
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, Six, round.Id, Ct);

        Assert.Equal((first.TransactionId, false), (again!.TransactionId, again.AppliedNow));
        Assert.Equal(1L, await PayoutsAsync(db));
        Assert.Equal(Funds - 10_000 + first.Paid, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>A settlement that dies INSIDE the shares' transfer leaves nothing; the next pays the share once and settles the round.</summary>
    [Fact]
    public async Task A_settlement_that_dies_inside_the_shares_transfer_leaves_nothing_and_the_next_pays_them_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var faults = 0;
        db.Ledger.FaultInjector = (point, _, _) =>
            point == Platform.Infrastructure.Ledger.LedgerFaultPoint.AfterEntriesInserted && Interlocked.Increment(ref faults) == 1
                ? throw new InvalidOperationException("the settlement's host dies")
                : Task.CompletedTask;

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(0L, await PayoutsAsync(db));
        Assert.Equal(KenoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        db.Ledger.FaultInjector = null;

        Assert.Equal(1L, await PayoutsAsync(db));
        var won = await db.ScalarAsync<long>($"SELECT won FROM game.jackpot_share WHERE pop_id = {pop.Id} AND wallet");
        Assert.Equal(Funds - 10_000 + won, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await UnbalancedAsync(db));
    }

    /// <summary>Two settlements at once (a host and the one taking over): the share paid once, the round settled once.</summary>
    [Fact]
    public async Task Two_settlements_at_once_pay_the_shares_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var settled = await Task.WhenAll(world.Store.SettleAsync(lease, round.Id, Ct), world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Contains(true, settled);
        Assert.Equal(1L, await PayoutsAsync(db));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.KenoRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
        var won = await db.ScalarAsync<long>($"SELECT won FROM game.jackpot_share WHERE pop_id = {pop.Id} AND wallet");
        Assert.Equal(Funds - 10_000 + won, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// Only the tickets of the tier the balls hold in full share: the player's other six — none of its numbers in the laid one, and four balls are all
    /// that is left beside a six — wins nothing, its share is of the one ticket, and the reconciler, counting the same, finds the round clean.
    /// </summary>
    [Fact]
    public async Task Only_the_tickets_the_balls_hold_in_full_share_and_the_round_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix), KenoWorld.Line(2, 20_000, 21, 22, 23, 24, 25, 26));
        Assert.True((await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, KenoJackpotClose.Nothing, Ct);

        var share = Assert.Single(await new JackpotStore(db.App).ReadSharesAsync(closed.Popped!.Id, int.MaxValue, Ct));
        var laid = closed.Popped.Results!.SequenceEqual(OneToSix) ? 10_000L : 20_000L;
        Assert.Equal((player.Id, laid, closed.Popped.Amount!.Value, true), (share.PlayerId, share.Stake, share.Won, share.Wallet));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 30_000 + share.Won, await world.BalanceAsync(player.Main, Ct));
        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>No player holds an eight: a JP8 ask is laid on a name's ticket, shared to the names alone — no transfer — and the round settles.</summary>
    [Fact]
    public async Task With_no_players_ticket_of_its_tier_the_pop_is_laid_on_the_virtual_tables_and_moves_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3));
        Assert.True((await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 8, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal((KenoLever.Jackpot, JackpotPopStatus.Popped, 8), (closed.Lever, closed.Popped!.Status, closed.Popped.Gate));
        var shares = await new JackpotStore(db.App).ReadSharesAsync(closed.Popped.Id, int.MaxValue, Ct);
        Assert.NotEmpty(shares);
        Assert.All(shares, share => Assert.False(share.Wallet));
        Assert.Equal(EightSeed + 600, closed.Popped.Amount);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0L, await PayoutsAsync(db));
        Assert.Equal(EightSeed, (await new JackpotStore(db.App).ReadPoolAsync(Eight, Ct))!.Amount);
        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task An_ask_with_no_ticket_of_its_tier_is_cancelled_for_that_and_the_round_is_drawn_clear_of_every_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3, 4, 5, 6, 7, 8));
        var asked = await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, KenoJackpotClose.Nothing, Ct);

        Assert.Null(closed.Lever);
        Assert.Null(closed.Popped);
        Assert.Empty(Jackpots.Hit(closed.Balls!, [new PlacedTicket(1, player.Id, 1, [1, 2, 3, 4, 5, 6, 7, 8], 10_000)]));
        var pop = await new JackpotStore(db.App).ReadPopAsync(asked.Pop!.Id, Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, KenoJackpots.Reasons.NoTicket(round.Gn, JackpotTier.Six)), (pop!.Status, pop.Reason));
        // Both pools took the round all the same: the eight-number ticket's 100 basis points into JP8.
        Assert.Equal(round.Id, (await new JackpotStore(db.App).ReadPoolAsync(Six, Ct))!.LastRoundId);
        Assert.Equal(EightSeed + 100, (await new JackpotStore(db.App).ReadPoolAsync(Eight, Ct))!.Amount);
    }

    /// <summary>The player's eight holds its own six: every draw around the eight hits the six in full, and JP6 does not pop — the ask is cancelled.</summary>
    [Fact]
    public async Task An_ask_whose_every_ticket_holds_a_players_ticket_of_the_other_tier_is_cancelled_for_that()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3, 4, 5, 6, 7, 8), KenoWorld.Line(2, 10_000, OneToSix));
        var asked = await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 8, "the tests", null, Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, KenoJackpotClose.Nothing, Ct);

        Assert.Null(closed.Popped);
        var pop = await new JackpotStore(db.App).ReadPopAsync(asked.Pop!.Id, Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, KenoJackpots.Reasons.CannotLay(round.Gn, JackpotTier.Eight)), (pop!.Status, pop.Reason));
        Assert.False(Jackpots.HitsAny(closed.Balls!, await world.Store.ReadRoundTicketsAsync(round.Id, Ct)));
    }

    [Fact]
    public async Task A_set_result_goes_first_and_cancels_the_ask_with_its_own_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix));
        var asked = await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct);
        int[] set = [11, 12, 13, 14, 15, 16, 17, 18, 19, 20];
        await world.SetResultAsync(set);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(KenoLever.SetResult, closed.Lever);
        Assert.Equal(set, closed.Balls!.Rising);
        Assert.Null(closed.Popped);
        var pop = await new JackpotStore(db.App).ReadPopAsync(asked.Pop!.Id, Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.ForcedAtClose(round.Gn)), (pop!.Status, pop.Reason));
    }

    [Fact]
    public async Task Auto_lose_gives_way_to_an_ask_that_will_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix));
        Assert.True((await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, KenoJackpotClose.Nothing, Ct);

        Assert.Equal((KenoLever.Jackpot, JackpotPopStatus.Popped), (closed.Lever, closed.Popped?.Status));
    }

    /// <summary>
    /// Two asks of one round — the function and the worker refuse the second, so the owner writes it — : the older is laid, the other cancelled
    /// because the round popped; never two pops.
    /// </summary>
    [Fact]
    public async Task Of_two_asks_of_a_round_the_older_pops_and_the_other_is_cancelled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix));
        var six = await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct);
        var refused = await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 8, "the tests", null, Ct);
        Assert.Null(refused.Pop);
        Assert.Contains("mỗi ván một lệnh nổ", refused.Refusal, StringComparison.Ordinal);
        var eight = await db.ScalarAsync<long>(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES ({Eight}, {round.Id}, {round.Gn}, 8, now(), 'the tests', 1) RETURNING id");

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(six.Pop!.Id, closed.Popped!.Id);
        var other = await new JackpotStore(db.App).ReadPopAsync(eight, Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, KenoJackpots.Reasons.OnePopARound(round.Gn, JackpotTier.Eight, JackpotTier.Six)), (other!.Status, other.Reason));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id} AND game_id IN ({Six}, {Eight}) AND status = 2"));
    }

    /// <summary>The guard of a pop (V243, GAM02): off its tier's gate, off its tier's size, or a number its round did not draw — refused.</summary>
    [Fact]
    public async Task The_database_refuses_a_pop_off_its_tier_or_off_its_rounds_balls()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Ct);
        var drawn = closed.Balls!.Order;
        var missed = Enumerable.Range(1, 40).First(ball => !drawn.Contains(ball));

        async Task<string?> PopAsync(short pool, int gate, IEnumerable<int> results)
        {
            var id = await db.ScalarAsync<long>(
                $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES ({pool}, {round.Id}, {round.Gn}, {gate}, now(), 'the tests', 1) RETURNING id");
            await using var command = db.App.CreateCommand(
                $"UPDATE game.jackpot_pop SET status = 2, decided_at = now(), amount = 1, results = ARRAY[{string.Join(',', results)}]::smallint[] WHERE id = {id}");
            try
            {
                await command.ExecuteNonQueryAsync(Ct);
                return null;
            }
            catch (PostgresException refused)
            {
                await using var cancel = db.Admin.CreateCommand($"UPDATE game.jackpot_pop SET status = 3, decided_at = now(), reason = 'x' WHERE id = {id}");
                await cancel.ExecuteNonQueryAsync(Ct);
                return refused.SqlState;
            }
        }

        Assert.Equal("GAM02", await PopAsync(Six, 8, drawn.Take(6)));
        Assert.Equal("GAM02", await PopAsync(Six, 6, drawn.Take(5)));
        Assert.Equal("GAM02", await PopAsync(Six, 6, [.. drawn.Take(5), missed]));
        Assert.Equal("GAM02", await PopAsync(Eight, 8, [.. drawn.Take(7), drawn[0]]));
        Assert.Null(await PopAsync(Eight, 8, drawn.Take(8)));
    }

    /// <summary>The admin's ask (V243): its answers, one ask a round over both tiers, none while a set result waits.</summary>
    [Fact]
    public async Task The_admins_ask_answers_why_it_was_not_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);

        Assert.Equal("closed", await AdminAnswerAsync(db, 6, "refused"));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        Assert.Equal("gate", await AdminAnswerAsync(db, 7, "refused"));
        var setId = await world.SetResultAsync(1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        Assert.Equal("forced", await AdminAnswerAsync(db, 6, "refused"));
        await using (var clear = db.Admin.CreateCommand($"UPDATE game.keno_result_override SET status = 3, reason = 'cleared' WHERE id = {setId}"))
        {
            await clear.ExecuteNonQueryAsync(Ct);
        }

        var id = long.Parse((await AdminAnswerAsync(db, 8, "id"))!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((Eight, round.Id, 8L), (await db.ScalarAsync<short>($"SELECT game_id FROM game.jackpot_pop WHERE id = {id}"), await db.ScalarAsync<long>($"SELECT round_id FROM game.jackpot_pop WHERE id = {id}"), (long)await db.ScalarAsync<short>($"SELECT gate FROM game.jackpot_pop WHERE id = {id}")));
        Assert.Equal("standing", await AdminAnswerAsync(db, 8, "refused"));
        Assert.Equal("standing", await AdminAnswerAsync(db, 6, "refused"));
    }

    /// <summary>
    /// As the backoffice — the definers' grants all they read and write with (V140): the admin's ask over a live round, every statement of it run, and
    /// the board's jackpots after a pop with a real player's share.
    /// </summary>
    [Fact]
    public async Task The_admins_ask_and_the_boards_jackpots_run_as_the_backoffice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix));

        await using (var ask = backoffice.CreateCommand($"SELECT game.admin_ask_keno_jackpot({KenoWorld.GameId}::smallint, 6::smallint, 'admin:tester', 'a note')::text"))
        {
            using var answer = System.Text.Json.JsonDocument.Parse((string)(await ask.ExecuteScalarAsync(Ct))!);
            Assert.Equal(round.Gn, answer.RootElement.GetProperty("gn").GetInt64());
            Assert.True(answer.RootElement.TryGetProperty("id", out _));
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);
        Assert.Equal(JackpotPopStatus.Popped, closed.Popped?.Status);

        await using var read = backoffice.CreateCommand($"SELECT game.keno_admin_table({KenoWorld.GameId}::smallint)::text");
        var board = System.Text.Json.Nodes.JsonNode.Parse((string)(await read.ExecuteScalarAsync(Ct))!)!;
        Assert.Equal(
            $"6:{SixSeed},8:{EightSeed + 600}",
            string.Join(',', board["jackpot"]!["pools"]!.AsArray().Select(pool => $"{(int)pool!["tier"]!}:{(long)pool["amount"]!}")));
        var popped = Assert.Single(board["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal((6, 2, 1L, "a note"), ((int)popped["tier"]!, (int)popped["status"]!, (long)popped["realShares"]!, (string)popped["note"]!));
        Assert.Equal(closed.Popped!.Amount!.Value / 4, (long)popped["realWon"]!);
    }

    /// <summary>
    /// The settlement's brake: a pop whose real players' shares are not the tickets the balls hold (a share rewritten as the OWNER) settles
    /// nothing; the reconciler names the pop.
    /// </summary>
    [Fact]
    public async Task A_pop_whose_real_shares_are_not_its_winning_tickets_settles_nothing_and_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, round, player, pop) = await PopOnAPlayerAsync(db);
        await using (var rewrite = db.Admin.CreateCommand($"UPDATE game.jackpot_share SET stake = stake + 1000 WHERE pop_id = {pop.Id} AND wallet"))
        {
            Assert.Equal(1, await rewrite.ExecuteNonQueryAsync(Ct));
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        await Assert.ThrowsAsync<KenoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(KenoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);

        var report = await ReconcilerOf(db).RunAsync(Ct);
        var violation = Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.KenoPopSharedEveryWinningTicket);
        Assert.Equal(pop.Id, violation.Subject);
        Assert.Contains($"player {player.Id} holds 10000", violation.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A round closed on a JP6 ask laid on a player's ticket of <see cref="OneToSix"/> (10,000), the virtual table showing <see cref="Shown"/>; the
    /// round closed (its schedule moved past), not settled.
    /// </summary>
    private static async Task<(KenoWorld World, KenoLease Lease, KenoRoundRecord Round, TestPlayer Player, JackpotPop Pop)> PopOnAPlayerAsync(TestDatabase db)
    {
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, OneToSix));
        Assert.True((await new KenoJackpotAsker(db.App).AskAsync(KenoWorld.GameId, 6, "the tests", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);
        Assert.Equal((KenoLever.Jackpot, JackpotPopStatus.Popped), (closed.Lever, closed.Popped?.Status));
        return (world, lease, round, player, closed.Popped!);
    }

    private static LedgerReconciler ReconcilerOf(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());

    // The pops' transfers to their real players.
    private static Task<long> PayoutsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}");

    // The ledger transactions whose entries do not add to zero: none, ever.
    private static Task<long> UnbalancedAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT count(*) FROM (SELECT e.transaction_id FROM ledger.entry AS e GROUP BY e.transaction_id HAVING sum(e.amount) <> 0) AS unbalanced");

    // The admin host's ask as the owner calls the function (its EXECUTE is backoffice_app's): one key of its answer, or null.
    private static async Task<string?> AdminAnswerAsync(TestDatabase db, int tier, string key)
    {
        var answer = await db.ScalarAsync<string>($"SELECT game.admin_ask_keno_jackpot({KenoWorld.GameId}::smallint, {tier}::smallint, 'admin:tester', NULL)::text");
        using var json = System.Text.Json.JsonDocument.Parse(answer);
        return json.RootElement.TryGetProperty(key, out var value) ? value.ToString() : null;
    }
}

using Games.Keno;
using Npgsql;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// Keno's tickets in the database (docs/THIET-KE-KENO.md §4.6): an order bought or refused WHOLE in one ledger transaction, never twice —
/// a resend of the same tickets is answered and takes nothing, an index bought as another ticket is refused —, the limit on one set of
/// numbers counted over every order, a hundred tickets a round, and the races that could lose money: an order against the close that draws
/// the balls (forced into each order by holding the locks, as Roulette's cancel tests learned to), against itself on another socket, and
/// against side bets. On real PostgreSQL, through the runtime role, every amount read back from the ledger.
/// </summary>
public sealed class KenoTicketTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>Ten balls of total 205 (see <see cref="KenoRoundStoreTests"/>): a ticket [3, 7] hits two of two and comes back × 16.50.</summary>
    private static readonly int[] Total205 = [3, 7, 11, 15, 19, 22, 26, 30, 34, 38];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_bought_whole_its_money_held_in_the_escrow_and_its_tickets_written_rising()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = KenoWorld.Order(round.Id, player, KenoWorld.Line(1, 10_000, 5, 1), KenoWorld.Line(2, 20_000, 9, 8, 7));

        var outcome = await world.BuyAsync(order, Ct);

        Assert.Equal(TicketVerdict.Buy, outcome.Verdict);
        Assert.Null(outcome.Refusal);
        Assert.Equal(Funds - 30_000, outcome.Balance);
        Assert.Equal([1, 2], outcome.Tickets.Select(t => t.Index));
        Assert.Equal([1, 5], outcome.Tickets[0].Numbers);
        Assert.Equal([7, 8, 9], outcome.Tickets[1].Numbers);
        Assert.Equal(Funds - 30_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(30_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(30_000, await world.PositionAsync(round.Id, player));
        Assert.Equal("{7,8,9}", await db.ScalarAsync<string>($"SELECT numbers::text FROM game.keno_ticket WHERE round_id = {round.Id} AND ticket_index = 2"));
        Assert.Equal(order.CommandId, await db.ScalarAsync<string>($"SELECT DISTINCT command_id FROM game.keno_ticket WHERE round_id = {round.Id}"));
        var held = await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct);
        Assert.Equal(2, held.Tickets.Count);
        Assert.Empty(held.Stakes);
    }

    /// <summary>Mutation ⑦: the client sends its command again — the same tickets under the same indexes — and nothing more is taken.</summary>
    [Fact]
    public async Task The_same_tickets_sent_again_are_answered_as_bought_and_take_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 5), KenoWorld.Line(2, 20_000, 7, 8, 9));

        // The same tickets in another order of numbers and lines: the same purchase.
        var again = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(2, 20_000, 9, 7, 8), KenoWorld.Line(1, 10_000, 5, 1));

        Assert.Equal(TicketVerdict.Replay, again.Verdict);
        Assert.Equal(2, again.Tickets.Count);
        Assert.Equal(Funds - 30_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(30_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 21 AND reference_id = {round.Id} AND kind = 20"));
    }

    /// <summary>An order whose outcome was not known, sent again under its request id: the ledger's key answers, what it bought is read back.</summary>
    [Fact]
    public async Task An_order_sent_again_under_its_request_id_reads_back_what_it_bought()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = KenoWorld.Order(round.Id, player, KenoWorld.Line(1, 10_000, 1, 2));
        await world.BuyAsync(order, Ct);

        var again = await world.BuyAsync(order, Ct);

        Assert.Equal(TicketVerdict.Buy, again.Verdict);
        Assert.Null(again.Balance);
        Assert.Single(again.Tickets);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 21 AND reference_id = {round.Id}"));
    }

    [Fact]
    public async Task An_index_bought_as_another_ticket_is_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));

        var other = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 4));
        var dearer = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 20_000, 1, 2));
        var partly = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2), KenoWorld.Line(2, 10_000, 5, 6));

        Assert.All([other, dearer, partly], outcome => Assert.Equal(TicketRefusal.TicketTaken, outcome.Refusal));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_ticket WHERE round_id = {round.Id}"));
        Assert.Equal(10_000, await world.PositionAsync(round.Id, player));
    }

    /// <summary>Mutation ⑧: the limit on one set of numbers is what every order of the round has on it together, as the client adds it up.</summary>
    [Fact]
    public async Task The_limit_on_one_set_of_numbers_counts_every_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(30_000_000, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 6_000_000, 1, 2));

        var over = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(2, 5_000_000, 2, 1));
        var upTo = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(2, 4_000_000, 1, 2));
        var another = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(3, 9_000_000, 1, 2, 3));

        Assert.Equal(TicketRefusal.OverLimit, over.Refusal);
        Assert.Equal(TicketVerdict.Buy, upTo.Verdict);
        Assert.Equal(TicketVerdict.Buy, another.Verdict);
        Assert.Equal(30_000_000 - 19_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_player_holds_a_hundred_tickets_in_a_round_and_no_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(2_000_000, Ct);

        var hundred = await world.BuyAsync(
            round.Id, player, Ct, [.. Enumerable.Range(1, 100).Select(i => KenoWorld.Line(i, 10_000, (i % 39) + 1, (i % 39) + 2))]);
        var more = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(101, 10_000, 1, 40));

        Assert.Equal(TicketVerdict.Buy, hundred.Verdict);
        Assert.Equal(100, hundred.Tickets.Count);
        Assert.Equal(TicketRefusal.TooManyTickets, more.Refusal);
        Assert.Equal(2_000_000 - 1_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_order_the_wallet_cannot_pay_is_refused_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(25_000, Ct);

        var outcome = await world.BuyAsync(
            round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2), KenoWorld.Line(2, 10_000, 3, 4), KenoWorld.Line(3, 10_000, 5, 6));

        Assert.Equal(TicketRefusal.InsufficientFunds, outcome.Refusal);
        Assert.Empty(outcome.Tickets);
        Assert.Equal(25_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_ticket WHERE round_id = {round.Id}"));
    }

    [Theory]
    [InlineData(9_000L, new[] { 1, 2 }, TicketRefusal.BelowMinimum)]
    [InlineData(10_500L, new[] { 1, 2 }, TicketRefusal.Malformed)]
    [InlineData(10_000L, new[] { 1 }, TicketRefusal.Malformed)]
    [InlineData(10_000L, new[] { 1, 1 }, TicketRefusal.Malformed)]
    [InlineData(10_000L, new[] { 0, 5 }, TicketRefusal.Malformed)]
    [InlineData(10_000L, new[] { 40, 41 }, TicketRefusal.Malformed)]
    [InlineData(10_000L, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, TicketRefusal.Malformed)]
    public async Task A_ticket_the_rules_do_not_allow_is_refused_and_moves_nothing(long amount, int[] numbers, TicketRefusal refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var outcome = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, amount, numbers));

        Assert.Equal(refusal, outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>Mutation ⑥: the round's row says open until the close comes, but its close time has passed — the order reads the time.</summary>
    [Fact]
    public async Task An_order_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var outcome = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));

        Assert.Equal(TicketRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_order_from_an_ended_login_or_another_players_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var borrowed = await world.BuyAsync(
            new KenoTicketRequest(Guid.NewGuid(), round.Id, other.LoginId, player.Id, "c1", [KenoWorld.Line(1, 10_000, 1, 2)]), Ct);
        await world.Players.RevokeAsync(player.LoginId, Ct);
        var ended = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));

        Assert.Equal(TicketRefusal.SessionEnded, borrowed.Refusal);
        Assert.Equal(TicketRefusal.SessionEnded, ended.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>The client sends a command again after the close, never having had its answer: the tickets it bought are its answer.</summary>
    [Fact]
    public async Task Tickets_sent_again_after_the_close_are_answered_as_bought()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        await world.CloseAsync(lease, round.Id, Ct);

        var again = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        var late = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(2, 10_000, 3, 4));

        Assert.Equal(TicketVerdict.Replay, again.Verdict);
        Assert.Equal(TicketRefusal.BettingClosed, late.Refusal);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Saved_sets_are_kept_newest_first_and_a_set_saved_again_moves_to_the_top()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 5, 1) with { Save = true }, KenoWorld.Line(2, 10_000, 2, 3));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(3, 10_000, 9, 8, 7) with { Save = true });
        await world.BuyAsync(
            round.Id, player, Ct, KenoWorld.Line(4, 10_000, 1, 5) with { Save = true }, KenoWorld.Line(5, 10_000, 5, 1) with { Save = true });

        var sets = await world.Store.ReadSavedSetsAsync(player.Id, 20, Ct);

        Assert.Equal(2, sets.Count);
        Assert.Equal([1, 5], sets[0]);
        Assert.Equal([7, 8, 9], sets[1]);
    }

    [Fact]
    public async Task Tickets_and_side_bets_share_one_position_and_one_escrow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Odd, 5_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 7));

        Assert.Equal(15_000, await world.PositionAsync(round.Id, player));
        Assert.Equal(15_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(5_000, (await world.Store.ReadGateTotalsAsync(round.Id, Ct)).Values.Sum());

        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);
        // Lẻ 5,000 × 1.95 = 9,750; [3, 7] two of two: 10,000 × 16.50 = 165,000.
        Assert.Equal(Funds - 15_000 + 9_750 + 165_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- The races, on real connections ----

    /// <summary>The order holds the round FOR SHARE when the close comes: the close waits, then draws knowing the ticket, which is paid.</summary>
    [Fact]
    public async Task A_close_that_comes_during_an_order_waits_for_it_and_the_ticket_is_in_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        // The close time a moment ahead: the order starts before it, the close after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(17_500), Ct);
        Task<KenoClose>? closing = null;
        var closeTime = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Times.Closes;

        db.Ledger.FaultInjector = async (point, _, ct) =>
        {
            if (point != LedgerFaultPoint.AfterEntriesInserted || closing is not null)
            {
                return;
            }

            // Inside the order's transaction, its entries written, the round held FOR SHARE: let the close time pass.
            var wait = closeTime - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(200);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct);
            }

            closing = Task.Run(() => world.Store.CloseAsync(lease, round.Id, Ct), Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);
            Assert.False(closing.IsCompleted, "The close did not wait for the order.");
        };

        var outcome = await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 7));
        db.Ledger.FaultInjector = null;
        var close = await closing!;

        Assert.Equal(TicketVerdict.Buy, outcome.Verdict);
        Assert.True(close.Closed);
        Assert.Single(await world.Store.ReadRoundTicketsAsync(round.Id, Ct));
        await world.LayBallsAsync(round.Id, Total205, Ct);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 10_000 + 165_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// Mutation ⑤: the close has the round when the order comes — the order waits on its FOR SHARE read, finds the round closed, and is
    /// refused having moved nothing. Without that lock it would read the round open and stop on the database's own guard instead.
    /// </summary>
    [Fact]
    public async Task An_order_that_comes_during_a_close_waits_for_it_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // A close in flight: the round's row written, the transaction not yet committed.
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var close = new NpgsqlCommand(
            $"UPDATE game.keno_round SET status = 2, closed_at = now(), balls = ARRAY[{string.Join(',', Total205)}]::smallint[] WHERE id = {round.Id}",
            connection,
            transaction))
        {
            Assert.Equal(1, await close.ExecuteNonQueryAsync(Ct));
        }

        var order = Task.Run(() => world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 7)), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(order.IsCompleted, "The order did not wait for the close.");
        await transaction.CommitAsync(Ct);
        var outcome = await order;

        Assert.Equal(TicketRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Empty(await world.Store.ReadRoundTicketsAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Eight_orders_at_once_under_one_index_buy_it_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var outcomes = await Task.WhenAll(Enumerable.Range(2, 8).Select(other =>
            Task.Run(() => world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, other)), Ct)));

        Assert.Single(outcomes, outcome => outcome.Verdict == TicketVerdict.Buy);
        Assert.Equal(7, outcomes.Count(outcome => outcome.Refusal == TicketRefusal.TicketTaken));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Orders_and_batches_at_once_leave_every_record_of_the_stakes_agreeing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        const long Plenty = 1_000_000;
        var player = await world.Players.PlayerAsync(Plenty, Ct);
        var other = await world.Players.PlayerAsync(Plenty, Ct);

        var work = new List<Task>();
        for (var i = 1; i <= 10; i++)
        {
            var index = i;
            work.Add(Task.Run(() => world.BetAsync(round.Id, Ct, KenoWorld.Request(player, index, (KenoWorld.Tai, 1_000 * index)), KenoWorld.Request(other, index, (KenoWorld.Xiu, 1_000 * index))), Ct));
            work.Add(Task.Run(() => world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(index, 10_000, index, index + 10)), Ct));
        }

        await Task.WhenAll(work);

        var held = await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct);
        var heldOther = await world.Store.ReadPlayerRoundAsync(round.Id, other.Id, Ct);
        var playerStake = held.Stakes.Values.Sum() + held.Tickets.Sum(t => t.Amount);
        var otherStake = heldOther.Stakes.Values.Sum();
        Assert.Equal(10, held.Tickets.Count);
        Assert.Equal(playerStake + otherStake, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(Plenty - playerStake, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Plenty - otherStake, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(playerStake, await world.PositionAsync(round.Id, player));

        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }
}

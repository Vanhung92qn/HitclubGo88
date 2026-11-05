using Games.Keno;
using Npgsql;
using Platform.Infrastructure.Games.Keno;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// Keno's rounds in the database (docs/THIET-KE-KENO.md §4.3–4.7, §4.13): side bets named as totals and taken whole and never twice, the
/// close that draws the balls — and the admin's set result and auto-lose in it, and the jackpot tickets it never hits —, a settlement of
/// side bets and tickets against the house to the coin, voids, and the escrow brake; on real PostgreSQL, through the runtime role, every
/// money result read back from the ledger. Expected amounts are worked out by hand from the owner's table (docs/THIET-KE-KENO.md §4.1:
/// stake × the gate's "1 ăn N", stake × the ticket line's multiple), never by the code under test.
/// </summary>
public sealed class KenoRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>Ten balls of total 205 — five of 1..20 —: Điểm 205, Hổ (tens 0 &lt; units 5), Giữa, Lẻ and Thủy win; Tài and Xỉu both lose.</summary>
    private static readonly int[] Total205 = [3, 7, 11, 15, 19, 22, 26, 30, 34, 38];

    private static readonly int[] OneToTen = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_opens_with_no_balls_and_its_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(KenoRoundStatus.Open, round.Status);
        Assert.Null(round.Balls);
        Assert.False(round.Steered);
        Assert.Equal(TimeSpan.FromSeconds(27), round.Times.Ends - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(2), round.Times.Reveals - round.Times.Closes);
        Assert.Null(await world.Store.OpenAsync(lease, KenoWorld.Schedule, KenoWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task A_closed_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(KenoWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, KenoWorld.Schedule, KenoWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task The_close_draws_ten_balls_and_only_the_close_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(10, close.Balls!.Order.Distinct().Count());
        Assert.All(close.Balls.Order, ball => Assert.InRange(ball, 1, 40));
        Assert.Null(close.Lever);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(close.Balls.Order, read!.Balls!.Order);
        Assert.Equal(KenoRoundStatus.Closed, read.Status);
        Assert.False(read.Steered);
    }

    /// <summary>
    /// Every money path of a settlement at once, against <see cref="Total205"/>. p1: Tài 10,000 loses; Điểm 205 1,000 × 78 = 78,000; Lẻ 10,000
    /// × 1.95 = 19,500; ticket [3, 7] two of two × 16.50 = 165,000; ticket [1..6] one of six: nothing; ticket [3, 7, 11, 15, 19] five of
    /// five × 400 = 4,000,000. p2: Hổ 20,000 × 2.10 = 42,000; Xỉu 5,000 loses; ticket [22, 26, 30, 35] three of four × 9 = 180,000.
    /// </summary>
    [Fact]
    public async Task Side_bets_and_tickets_pay_to_the_coin_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            KenoWorld.Request(p1, 1, (KenoWorld.Tai, 10_000), (KenoWorld.Exact205, 1_000), (KenoWorld.Odd, 10_000)),
            KenoWorld.Request(p2, 1, (KenoWorld.Tiger, 20_000), (KenoWorld.Xiu, 5_000)));
        Assert.Equal(TicketVerdict.Buy, (await world.BuyAsync(
            round.Id, p1, Ct, KenoWorld.Line(1, 10_000, 7, 3), KenoWorld.Line(2, 10_000, 1, 2, 3, 4, 5, 6), KenoWorld.Line(3, 10_000, 3, 7, 11, 15, 19))).Verdict);
        Assert.Equal(TicketVerdict.Buy, (await world.BuyAsync(round.Id, p2, Ct, KenoWorld.Line(1, 20_000, 22, 26, 30, 35))).Verdict);
        Assert.Equal(96_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(51_000, await world.PositionAsync(round.Id, p1));

        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);

        Assert.Equal(Funds - 51_000 + 4_262_500, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 45_000 + 222_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - (4_484_500 - 96_000), await world.HouseCapitalAsync());
        Assert.Equal(4_262_500, await db.ScalarAsync<long>($"SELECT returned FROM game.keno_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(KenoRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// Every line of the ticket table, one ticket each, hits laid by hand (balls 1..10; a number above 20 never falls): what each returns,
    /// in coins, written out from the owner's table — and two tickets below their line's threshold, which return nothing.
    /// </summary>
    [Fact]
    public async Task Every_line_of_the_ticket_table_pays_its_multiple()
    {
        (int Numbers, int Hits, long Returns)[] lines =
        [
            (2, 2, 165_000),
            (3, 2, 30_000), (3, 3, 450_000),
            (4, 2, 15_000), (4, 3, 90_000), (4, 4, 1_200_000),
            (5, 3, 60_000), (5, 4, 350_000), (5, 5, 4_000_000),
            (6, 4, 230_000), (6, 5, 2_000_000),
            (7, 4, 150_000), (7, 5, 300_000), (7, 6, 2_000_000), (7, 7, 20_000_000),
            (8, 5, 380_000), (8, 6, 3_000_000), (8, 7, 20_000_000),
            (2, 1, 0), (8, 4, 0),
        ];
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);

        var tickets = lines
            .Select((line, i) => KenoWorld.Line(
                i + 1, 10_000, [.. Enumerable.Range(1, line.Hits), .. Enumerable.Range(21, line.Numbers - line.Hits)]))
            .ToArray();
        Assert.Equal(TicketVerdict.Buy, (await world.BuyAsync(round.Id, player, Ct, tickets)).Verdict);
        await world.CloseAndSettleOnAsync(lease, round.Id, OneToTen, Ct);

        var returned = lines.Sum(line => line.Returns);
        Assert.Equal(54_420_000, returned);
        Assert.Equal(1_000_000 - 200_000 + returned, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Odd, 1_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);
        var after = await world.BalanceAsync(player.Main, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" and nothing moves. A void of a settled round is
        // no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(after, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 21 AND reference_id = {round.Id} AND kind = 21"));
    }

    [Fact]
    public async Task A_round_closes_and_settles_only_at_its_times()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        Assert.False((await world.Store.CloseAsync(lease, round.Id, Ct)).Closed);

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
    }

    [Fact]
    public async Task A_request_names_totals_and_takes_only_what_they_add_and_a_resend_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 1_000)));
        var second = KenoWorld.Request(player, 2, (KenoWorld.Tai, 3_000), (KenoWorld.Even, 1_000));
        await world.BetAsync(round.Id, Ct, second);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));

        var resent = await world.BetAsync(round.Id, Ct, new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, 2, second.Stakes));
        // Another request under a number the round holds, asking for more: refused, nothing taken.
        var another = await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 2, (KenoWorld.Tai, 9_000)));

        Assert.Equal(KenoBetFate.AlreadyTaken, resent.Answers.Single().Value.Fate);
        Assert.Equal(BetRefusal.Malformed, another.Answers.Single().Value.Refusal);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(4_000, await world.EscrowAsync(round.Id, Ct));
        var standing = await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct);
        Assert.Equal(3_000, standing.Stakes[KenoWorld.Tai]);
        Assert.Equal(2, standing.LastIndex);
    }

    /// <summary>Keno has no remains rule (docs/THIET-KE-KENO.md §4.5): a refused request never refuses the requests after it.</summary>
    [Fact]
    public async Task A_refused_request_does_not_refuse_the_next_ones()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var refused = await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, Funds + 1_000)));
        var taken = await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 2, (KenoWorld.Tai, 2_000)));

        Assert.Equal(BetRefusal.InsufficientFunds, refused.Answers.Single().Value.Refusal);
        Assert.Equal(KenoBetFate.Taken, taken.Answers.Single().Value.Fate);
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_bet_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var outcome = await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 1_000)));

        Assert.Equal(BetRefusal.BettingClosed, outcome.Answers.Single().Value.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_gate_over_its_limit_or_that_does_not_exist_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(200_000_000, Ct);

        Assert.Equal(BetRefusal.OverLimit, (await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Exact205, 20_001_000)))).Answers.Single().Value.Refusal);
        Assert.Equal(BetRefusal.Malformed, (await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 2, (21, 1_000)))).Answers.Single().Value.Refusal);
        Assert.Equal(200_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_side_bet_and_ticket()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(p1, 1, (KenoWorld.Tai, 4_000)), KenoWorld.Request(p2, 1, (KenoWorld.Xiu, 6_000)));
        await world.BuyAsync(round.Id, p1, Ct, KenoWorld.Line(1, 10_000, 1, 2), KenoWorld.Line(2, 20_000, 5, 6, 7));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        var voided = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(KenoRoundStatus.Voided, voided!.Status);
        Assert.Null(voided.Balls);
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_drawn_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        // The lease is taken again only now, after the close time: nobody was there to close it.
        await db.ScalarAsync<int>($"UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {KenoWorld.GameId} RETURNING 1");
        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False((await world.Store.CloseAsync(second, round.Id, Ct)).Closed);
        Assert.True(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(second, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 7));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, Total205, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.keno_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<KenoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(KenoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The settlement pays tickets from their own rows, and holds them against the positions: a position a ticket row no longer explains is
    /// a mismatch, and nothing is paid — the same brake that stops a settlement leaving the tickets out (mutation ④).
    /// </summary>
    [Fact]
    public async Task A_settlement_that_would_leave_a_ticket_out_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Odd, 1_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 7));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, Total205, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        // The ticket's row taken away as the OWNER: the position and the escrow still hold its 10,000.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var drop = new NpgsqlCommand($"DELETE FROM game.keno_ticket WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await drop.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<KenoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 11_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(11_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Only_settled_rounds_tell_their_balls_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        foreach (var balls in new[] { OneToTen, Total205 })
        {
            var settled = await world.BettingAsync(lease, Ct);
            await world.CloseAndSettleOnAsync(lease, settled.Id, balls, Ct);
            await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        }

        var closed = await world.BettingAsync(lease, Ct);
        await world.CloseAsync(lease, closed.Id, Ct);

        var results = await world.Store.ReadResultsAsync(10, Ct);
        Assert.Equal(2, results.Count);
        Assert.Equal(Total205, results[0].Order);
        Assert.Equal(OneToTen, results[1].Order);
    }

    // ---- The jackpots do not pop: the close never draws a jackpot ticket's numbers in full ----

    /// <summary>A settlement that would hit a jackpot ticket in full pays nothing: the ticket would be paid nothing (the close never draws such balls).</summary>
    [Fact]
    public async Task Balls_that_hit_a_jackpot_ticket_in_full_stop_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3, 4, 5, 6));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, OneToTen, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var error = await Assert.ThrowsAsync<KenoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Contains("jackpot", error.Message, StringComparison.Ordinal);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(KenoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_set_result_that_would_hit_a_jackpot_ticket_is_cancelled_with_the_reason_and_the_round_drawn_fairly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(OneToTen);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 2, 4, 6, 8, 9, 10, 1, 3));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        Assert.False(close.Balls!.Order.Order().SequenceEqual(OneToTen));
        Assert.Equal(3, await db.ScalarAsync<short>($"SELECT status FROM game.keno_result_override WHERE id = {pending}"));
        Assert.Equal(KenoRoundStore.HitsAJackpot(round.Gn), await db.ScalarAsync<string>($"SELECT reason FROM game.keno_result_override WHERE id = {pending}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- The admin's levers at the close ----

    [Fact]
    public async Task A_set_result_lays_its_ten_balls_marks_the_round_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(Total205);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Exact205, 1_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(KenoLever.SetResult, close.Lever);
        Assert.Equal(Total205, close.Balls!.Order.Order());
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.keno_result_override WHERE id = {pending}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 1_000 + 78_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var next = await world.BettingAsync(lease, Ct);
        var free = await world.CloseAsync(lease, next.Id, Ct);
        Assert.Null(free.Lever);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(Total205);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.keno_result_override WHERE id = {pending}"));
    }

    /// <summary>
    /// Tài and Xỉu backed at once: the house keeps both stakes only on a total of exactly 205 — about one draw in eighty, so among two
    /// thousand candidates there is one (all but certainly: the chance there is none is about e^-25). Mutation ⑪ (the least house net) lands
    /// anywhere else.
    /// </summary>
    [Fact]
    public async Task Auto_lose_at_full_strength_lays_the_draw_the_house_keeps_the_most_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 10_000), (KenoWorld.Xiu, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(KenoLever.AutoLose, close.Lever);
        Assert.Equal(205, close.Balls!.Total);
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_off_keeps_the_fair_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    /// <summary>Mutation ⑫: a dial that cannot be read never forces the round — the close goes on with a fair draw.</summary>
    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_a_fair_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 10_000)));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }
}

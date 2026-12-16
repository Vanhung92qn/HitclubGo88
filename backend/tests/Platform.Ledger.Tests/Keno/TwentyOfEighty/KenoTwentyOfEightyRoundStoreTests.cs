using System.Collections.Concurrent;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415's rounds in the database (docs/cong/go88/HOP-DONG-KENO.md §3.3, §4.4): one bet a request taken whole and never twice, the
/// close that draws twenty balls — and the admin's set result and auto-lose in it —, a settlement against the house to the coin, voids,
/// the escrow brake, a close racing bets; on real PostgreSQL, through the runtime role, every money result read back from the ledger.
/// Expected amounts are worked out by hand from the contract's table (stake × rate), never by the code under test.
/// </summary>
public sealed class KenoTwentyOfEightyRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>
    /// Balls 1..20: total 210, all twenty of 1..40. Xỉu (≤ 810), Chẵn, Xỉu Chẵn, Rồng (tens 1 &gt; units 0), Trên (20 low against 0), Kim
    /// (≤ 695) win; everything else loses.
    /// </summary>
    private static readonly int[] OneToTwenty = [.. Enumerable.Range(1, 20)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_opens_with_no_balls_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Counter);
        Assert.Equal(TwentyOfEightyGame.TableId, round.TableId);
        Assert.Equal(KenoTwentyOfEightyRoundStatus.Open, round.Status);
        Assert.Null(round.Balls);
        Assert.False(round.Steered);
        Assert.Equal(TimeSpan.FromSeconds(40), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(43), round.SettlesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(73), round.EndsAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(round, await world.Store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task A_closed_switch_or_a_lease_not_held_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(KenoTwentyOfEightyWorld.GameId, open: false, "the tests", "closed", Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await new GameSwitchStore(db.App).SetAsync(KenoTwentyOfEightyWorld.GameId, open: true, "the tests", "open", Ct);
        Assert.Null(await world.Store.OpenAsync(lease with { Epoch = lease.Epoch + 1 }, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, Ct));
    }

    [Fact]
    public async Task The_next_round_opens_only_once_the_last_is_settled_and_its_end_has_come()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        await world.SettleAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(30), Ct);
        var second = await world.OpenAsync(lease, Ct);

        Assert.Equal(2, second.Counter);
    }

    [Fact]
    public async Task The_close_draws_twenty_balls_of_the_eighty_only_at_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.False((await world.Store.CloseAsync(lease, round.Id, Ct)).Closed);
        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(20, close.Balls!.Order.Distinct().Count());
        Assert.All(close.Balls.Order, ball => Assert.InRange(ball, 1, 80));
        Assert.Null(close.Lever);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(close.Balls.Order, read!.Balls!.Order);
        Assert.Equal(KenoTwentyOfEightyRoundStatus.Closed, read.Status);
        Assert.False(read.Steered);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
    }

    /// <summary>
    /// Every money path of a settlement at once, on <see cref="OneToTwenty"/>. p1: Xỉu 10 K × 1.92 = 19,200; Tài 5 K loses; Kim 1 K × 9.36 =
    /// 9,360. p2: Rồng 20 K × 2.13 = 42,600; Hòa (Trên Dưới) 2 K loses; Trên 3 K × 2.41 = 7,230. Staked 41,000, paid 78,390: the house pays
    /// 37,390.
    /// </summary>
    [Fact]
    public async Task Bets_pay_their_rate_to_the_coin_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.TakeAsync(round.Id, p1, TwentyOfEightyBetType.Small, 10_000, Ct);
        await world.TakeAsync(round.Id, p1, TwentyOfEightyBetType.Big, 5_000, Ct);
        var gold = await world.TakeAsync(round.Id, p1, TwentyOfEightyBetType.Gold, 1_000, Ct);
        await world.TakeAsync(round.Id, p2, TwentyOfEightyBetType.Dragon, 20_000, Ct);
        await world.TakeAsync(round.Id, p2, TwentyOfEightyBetType.UpDownTie, 2_000, Ct);
        await world.TakeAsync(round.Id, p2, TwentyOfEightyBetType.Up, 3_000, Ct);
        Assert.Equal(936, gold.Bet!.RateHundredths);
        Assert.Equal(Funds - 16_000, gold.Balance);
        Assert.Equal(41_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(16_000, await world.PositionAsync(round.Id, p1));
        Assert.Equal(Funds - 16_000, await world.BalanceAsync(p1.Main, Ct));

        await world.CloseAndSettleOnAsync(lease, round.Id, OneToTwenty, Ct);

        Assert.Equal(Funds - 16_000 + 28_560, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 25_000 + 49_830, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - 37_390, await world.HouseCapitalAsync());
        Assert.Equal(28_560, await db.ScalarAsync<long>($"SELECT returned FROM game.keno_twenty_of_eighty_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(49_830, await db.ScalarAsync<long>($"SELECT returned FROM game.keno_twenty_of_eighty_round_player WHERE round_id = {round.Id} AND player_id = {p2.Id}"));
        Assert.Equal(KenoTwentyOfEightyRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT coalesce(sum(e.amount), 0)::bigint FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.reference_kind = {LedgerReferenceKind.KenoTwentyOfEightyRound} AND t.reference_id = {round.Id}"));
    }

    /// <summary>A loss keeps the stake in the house: one bet of 50,000 K on Tài, the balls total 210.</summary>
    [Fact]
    public async Task A_losing_round_gives_every_stake_to_the_house()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(60_000_000, Ct);
        var house = await world.HouseCapitalAsync();
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 50_000_000, Ct);

        await world.CloseAndSettleOnAsync(lease, round.Id, OneToTwenty, Ct);

        Assert.Equal(10_000_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 50_000_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT returned FROM game.keno_twenty_of_eighty_round_player WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Even, 1_000, Ct);
        await world.CloseAndSettleOnAsync(lease, round.Id, OneToTwenty, Ct);
        var after = await world.BalanceAsync(player.Main, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" and nothing moves. A void of a settled round is
        // no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds - 1_000 + 1_920, after);
        Assert.Equal(after, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.KenoTwentyOfEightyRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// The host died between the close and the settlement: the next host takes the lease and settles the closed round — the old holder's
    /// epoch moves nothing any more.
    /// </summary>
    [Fact]
    public async Task A_closed_round_is_settled_by_the_next_host_and_never_by_the_old_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Small, 10_000, Ct);
        await world.CloseAsync(first, round.Id, Ct);
        await world.LayBallsAsync(round.Id, OneToTwenty, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        await world.ExpireLeaseAsync(Ct);
        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False(await world.Store.SettleAsync(first, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(second, round.Id, Ct));

        Assert.Equal(Funds - 10_000 + 19_200, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_bet_is_taken_once_under_its_request_and_a_resend_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bet = KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Water, 7_000);

        var first = await world.Store.PlaceBetAsync(bet, Ct);
        var again = await world.Store.PlaceBetAsync(bet, Ct);

        Assert.Equal(KenoTwentyOfEightyBetVerdict.Taken, first.Verdict);
        Assert.Equal(KenoTwentyOfEightyBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(first.Bet, again.Bet);
        Assert.Equal(247, first.Bet!.RateHundredths);
        Assert.Equal(Funds - 7_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(7_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(7_000, await world.PositionAsync(round.Id, player));

        // The same request id for another bet: one key for two amounts swallows one of them — refused loudly.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.PlaceBetAsync(bet with { Amount = 8_000 }, Ct));
        Assert.Equal(Funds - 7_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// The route sends a bet again under the same request id when no attempt could say what became of it (CLAUDE.md rule 10), by
    /// <see cref="KenoTwentyOfEightyRoundStore.PlaceBetAgainAsync"/>. Resent after its round closed, a bet an earlier attempt took is that bet —
    /// never "refused" while its stake sits in the escrow; one no attempt took is refused by the ledger's own look, under the round's lock.
    /// </summary>
    [Fact]
    public async Task A_bet_resent_after_its_round_closed_is_the_bet_its_first_attempt_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bet = KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Fire, 3_000);
        var first = await world.Store.PlaceBetAsync(bet, Ct);
        await world.CloseAsync(lease, round.Id, Ct);

        var again = await world.Store.PlaceBetAgainAsync(bet, Ct);
        var untaken = await world.Store.PlaceBetAgainAsync(bet with { RequestId = Guid.NewGuid() }, Ct);
        var fresh = await world.Store.PlaceBetAsync(bet with { RequestId = Guid.NewGuid() }, Ct);

        // The same bet (its time moved with the round by the test's shift to the close).
        Assert.Equal((KenoTwentyOfEightyBetVerdict.AlreadyTaken, first.Bet!.Id, first.Bet.RequestId), (again.Verdict, again.Bet!.Id, again.Bet.RequestId));
        Assert.Equal((KenoTwentyOfEightyBetVerdict.Refused, KenoTwentyOfEightyBetRefusal.NotOpen), (untaken.Verdict, untaken.Refusal!.Value));
        Assert.Equal((KenoTwentyOfEightyBetVerdict.Refused, KenoTwentyOfEightyBetRefusal.NotOpen), (fresh.Verdict, fresh.Refusal!.Value));
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The lead's review of 16/12 (CLAUDE.md rule 10): a first attempt has written everything and not yet committed — its answer will be lost —
    /// when the round's close time passes, and the route sends the bet again. The resend waits for the first attempt's key and answers the
    /// bet it took. A look before the ledger finds the round closed and no bet yet: it told "refused" of a stake the escrow then held.
    /// </summary>
    [Fact]
    public async Task A_bet_resent_while_its_first_attempt_still_commits_past_the_close_time_is_the_bet_it_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bet = KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Big, 4_000);
        // The close time a moment ahead: the first attempt takes the bet before it and commits after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(38.5), Ct);
        Task<KenoTwentyOfEightyBetOutcome>? again = null;
        var waited = false;
        db.Ledger.FaultInjector = async (point, _, ct) =>
        {
            if (point != LedgerFaultPoint.BeforeCommit || again is not null)
            {
                return;
            }

            // Everything of the first attempt written, its COMMIT not sent: the close time passes on the database's clock, the resend comes.
            while (!await db.ScalarAsync<bool>($"SELECT clock_timestamp() > closes_at FROM game.keno_twenty_of_eighty_round WHERE id = {round.Id}"))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
            }

            again = Task.Run(() => world.Store.PlaceBetAgainAsync(bet, Ct), Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            waited = !again.IsCompleted;
        };

        var first = await world.Store.PlaceBetAsync(bet, Ct);
        db.Ledger.FaultInjector = null;
        var resent = await again!;

        Assert.True(waited, "The resend answered before the first attempt committed.");
        Assert.Equal(KenoTwentyOfEightyBetVerdict.Taken, first.Verdict);
        Assert.Equal((KenoTwentyOfEightyBetVerdict.AlreadyTaken, first.Bet!.Id), (resent.Verdict, resent.Bet?.Id));
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(4_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_bet_after_the_close_time_or_on_a_round_not_taking_bets_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Odd, 1_000, Ct);

        // Past its close time, not yet closed: the database's clock decides.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(41), Ct);
        var late = await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Odd, 1_000), Ct);
        var unknown = await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id + 1_000, player, TwentyOfEightyBetType.Odd, 1_000), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, Ct)).Closed);
        var closed = await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Odd, 1_000), Ct);

        Assert.All(new[] { late, unknown, closed }, outcome =>
        {
            Assert.Equal(KenoTwentyOfEightyBetVerdict.Refused, outcome.Verdict);
            Assert.Equal(KenoTwentyOfEightyBetRefusal.NotOpen, outcome.Refusal);
            Assert.Null(outcome.Bet);
        });
        Assert.Equal(Funds - 1_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Null(await world.EscrowAsync(round.Id + 1_000, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_bet_the_balance_does_not_cover_or_from_a_login_not_the_players_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(5_000, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var poor = await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Fire, 6_000), Ct);
        var borrowed = await world.Store.PlaceBetAsync(
            KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Fire, 1_000) with { LoginId = other.LoginId }, Ct);
        var exact = await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Fire, 5_000), Ct);

        Assert.Equal((KenoTwentyOfEightyBetVerdict.Refused, KenoTwentyOfEightyBetRefusal.NotEnoughCoins, 5_000L), (poor.Verdict, poor.Refusal!.Value, poor.Balance!.Value));
        Assert.Equal((KenoTwentyOfEightyBetVerdict.Refused, KenoTwentyOfEightyBetRefusal.LoginNotLive), (borrowed.Verdict, borrowed.Refusal!.Value));
        Assert.Equal(KenoTwentyOfEightyBetVerdict.Taken, exact.Verdict);
        Assert.Equal(0, exact.Balance);
        Assert.Equal(0, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round.Id}"));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(1_500)]
    [InlineData(0)]
    [InlineData(50_001_000)]
    public async Task A_stake_that_is_not_a_whole_number_of_K_in_range_is_never_posted(long amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Big, amount), Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, p1, TwentyOfEightyBetType.Big, 10_000, Ct);
        await world.TakeAsync(round.Id, p1, TwentyOfEightyBetType.Earth, 2_000, Ct);
        await world.TakeAsync(round.Id, p2, TwentyOfEightyBetType.Tiger, 3_000, Ct);

        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.False((await world.Store.CloseAsync(lease, round.Id, Ct)).Closed);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var voided = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(KenoTwentyOfEightyRoundStatus.Voided, voided!.Status);
        Assert.Null(voided.Balls);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_round_player WHERE round_id = {round.Id} AND returned IS NOT NULL"));
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_drawn_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Small, 10_000, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(41), Ct);
        // The lease is taken again only now, after the close time: nobody was there to close it.
        await world.ExpireLeaseAsync(Ct);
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
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Small, 10_000, Ct);
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, OneToTwenty, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.keno_twenty_of_eighty_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<KenoTwentyOfEightyEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(KenoTwentyOfEightyRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// Bets racing the close: four players bet 1 K again and again while the close time comes (a second away) and the close runs. Whatever wins each race,
    /// a bet is either in the round and the escrow — placed before the round froze — or refused with nothing moved; the race must have been
    /// run (bets taken AND bets refused).
    /// </summary>
    [Fact]
    public async Task Bets_racing_the_close_are_in_the_round_or_moved_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 4; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds, Ct));
        }

        // The close time one second away on the database's clock.
        var left = await db.ScalarAsync<double>(
            $"SELECT extract(epoch FROM closes_at - clock_timestamp())::float8 FROM game.keno_twenty_of_eighty_round WHERE id = {round.Id}");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(left) - TimeSpan.FromSeconds(1), Ct);

        var outcomes = new ConcurrentBag<(TestPlayer Player, KenoTwentyOfEightyBetOutcome Outcome)>();
        var closed = false;
        async Task BetAsync(TestPlayer player)
        {
            while (!Volatile.Read(ref closed))
            {
                outcomes.Add((player, await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Even, 1_000), Ct)));
            }

            // One more once the close is in: it can only be refused.
            outcomes.Add((player, await world.Store.PlaceBetAsync(KenoTwentyOfEightyWorld.Bet(round.Id, player, TwentyOfEightyBetType.Even, 1_000), Ct)));
        }

        async Task CloseAsync()
        {
            while (!(await world.Store.CloseAsync(lease, round.Id, Ct)).Closed)
            {
                await Task.Delay(10, Ct);
            }

            Volatile.Write(ref closed, true);
        }

        await Task.WhenAll(players.Select(BetAsync).Append(CloseAsync()).ToList());

        var taken = outcomes.Where(o => o.Outcome.Verdict == KenoTwentyOfEightyBetVerdict.Taken).ToList();
        var refused = outcomes.Where(o => o.Outcome.Verdict == KenoTwentyOfEightyBetVerdict.Refused).ToList();
        Assert.NotEmpty(taken);
        Assert.NotEmpty(refused);
        Assert.Equal(outcomes.Count, taken.Count + refused.Count);
        Assert.All(refused, o => Assert.Equal(KenoTwentyOfEightyBetRefusal.NotOpen, o.Outcome.Refusal));
        Assert.Equal(taken.Count * 1_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal((long)taken.Count, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_bet WHERE round_id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.keno_twenty_of_eighty_bet AS b JOIN game.keno_twenty_of_eighty_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.placed_at > r.closed_at"));
        foreach (var player in players)
        {
            var count = taken.Count(o => o.Player == player);
            Assert.Equal(Funds - count * 1_000L, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(count * 1_000L, await world.PositionAsync(round.Id, player));
        }

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_set_result_lays_its_twenty_balls_marks_the_round_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(OneToTwenty);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 10_000, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(KenoTwentyOfEightyLever.SetResult, close.Lever);
        Assert.Equal(OneToTwenty, close.Balls!.Order.Order());
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.keno_twenty_of_eighty_result_override WHERE id = {set} AND status = 2"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(30), Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.CloseAsync(lease, next.Id, Ct)).Lever);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(OneToTwenty);
        var round = await world.OpenAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_twenty_of_eighty_result_override WHERE id = {set} AND status = 1"));
    }

    /// <summary>
    /// Dragon and Tiger 10 K each: the house keeps both stakes only on a Rồng Hổ tie (one draw in ten); of two thousand candidates there is
    /// one, all but certainly (0.9^2000 ≈ 10^-92 that there is none).
    /// </summary>
    [Fact]
    public async Task Auto_lose_at_full_strength_lays_the_draw_the_house_keeps_the_most_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Dragon, 10_000, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Tiger, 10_000, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(KenoTwentyOfEightyLever.AutoLose, close.Lever);
        Assert.Equal(close.Balls!.Total % 100 / 10, close.Balls.Total % 10);
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_off_or_with_no_bet_keeps_the_fair_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var empty = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.CloseAsync(lease, empty.Id, Ct)).Lever);
        await world.SettleAsync(lease, empty.Id, Ct);
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(30), Ct);

        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 10_000, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    /// <summary>
    /// A dial that cannot be read never forces the round, and never stops it: the close goes on with a fair draw — and says so, a warning
    /// with the database's refusal (the lead's review of 16/12): a grant lost would otherwise silence every lever of every round unseen.
    /// </summary>
    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_a_fair_draw_and_say_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 10_000, Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var logger = new RecordingLogger<KenoTwentyOfEightyRoundStore>();
        var store = new KenoTwentyOfEightyRoundStore(db.App, db.Ledger, TimeProvider.System, KenoTwentyOfEightyWorld.SignUpClosed, logger);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(41), Ct);
        var close = await store.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        var line = Assert.Single(logger.Records);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(line.Exception).SqlState);
        Assert.Contains(
            $"round {round.Id}: the database refused its levers ({PostgresErrorCodes.InsufficientPrivilege})", line.Message, StringComparison.Ordinal);
    }
}

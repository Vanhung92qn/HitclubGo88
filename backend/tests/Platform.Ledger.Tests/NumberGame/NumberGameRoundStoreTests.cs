using System.Text.Json.Nodes;
using Games.NumberGame;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.NumberGame;

/// <summary>
/// Number Game 609's rounds in the database (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3, §5.2): a round of three windows each with its
/// own drum and its own rates, one bet a request taken whole and never twice, the close that fixes a ball — the admin's set result and
/// auto-lose in it —, a settlement against the house to the coin, the Warrior bet of the first window paid at the third, voids, the
/// escrow brake, a close racing bets; on real PostgreSQL, through the runtime role, every money result read back from the ledger.
/// Expected amounts are worked out by hand from the contract's table (stake × rate), never by the code under test.
/// </summary>
public sealed class NumberGameRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>A whole number of K, as the client bets.</summary>
    private const long Ten = 10_000;

    private static readonly NumberGameBet Over = new(NumberGameBetKind.Over, 0);
    private static readonly NumberGameBet Under = new(NumberGameBetKind.Under, 0);
    private static readonly NumberGameBet Warrior2 = new(NumberGameBetKind.Warrior2, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_opens_as_three_windows_the_first_of_them_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        Assert.Equal(1, state.Round.Counter);
        Assert.Equal(NumberGameWorld.Turbo, state.Round.TableId);
        Assert.Equal(NumberGameRoundStatus.Running, state.Round.Status);
        Assert.Equal(20, state.Round.SegmentSeconds);
        Assert.Equal(TimeSpan.FromSeconds((20 * 3) + 15), state.Round.EndsAt - state.Round.OpensAt);
        Assert.Equal([1, 2, 3], state.Segments.Select(s => (int)s.Segment));
        Assert.Equal(
            [NumberGameSegmentStatus.Open, NumberGameSegmentStatus.Pending, NumberGameSegmentStatus.Pending],
            state.Segments.Select(s => s.Status));
        Assert.All(state.Segments, s => Assert.Null(s.Ball));
        Assert.Equal(state.Round.OpensAt, state.At(1).OpensAt);
        Assert.Equal(state.Round.OpensAt.AddSeconds(20), state.At(1).ClosesAt);
        Assert.Equal(state.Round.OpensAt.AddSeconds(60), state.At(3).ClosesAt);
        Assert.Empty(state.PublishedBalls);

        // One live round a table, and the table's own rounds only.
        Assert.Null(await world.Store.OpenAsync(lease, NumberGameWorld.Turbo, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, NumberGameWorld.Mini, Ct));
        var again = await world.Store.ReadLatestRoundAsync(NumberGameWorld.Turbo, Ct);
        Assert.Equal(state.Round, again!.Round);
        Assert.Equal(state.Segments, again.Segments);
    }

    [Fact]
    public async Task A_closed_switch_or_a_lease_not_held_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(NumberGameWorld.GameId, open: false, "the tests", "closed", Ct);
        Assert.Null(await world.Store.OpenAsync(lease, NumberGameWorld.Turbo, Ct));

        await new GameSwitchStore(db.App).SetAsync(NumberGameWorld.GameId, open: true, "the tests", "open", Ct);
        Assert.Null(await world.Store.OpenAsync(lease with { Epoch = lease.Epoch + 1 }, NumberGameWorld.Turbo, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, NumberGameWorld.Turbo, Ct));
    }

    [Fact]
    public async Task The_next_round_of_a_table_waits_for_the_gap_after_the_last()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.PlayOnAsync(lease, first.Round.Id, [7, 33, 61], Ct);

        Assert.Equal(NumberGameRoundStatus.Settled, (await world.ReadAsync(first.Round.Id, Ct)).Round.Status);
        Assert.Null(await world.Store.OpenAsync(lease, NumberGameWorld.Turbo, Ct));

        // The gap of the table (15 s) counted from the round's open; the play above moved it 63 s back already.
        await world.ShiftAsync(first.Round.Id, TimeSpan.FromSeconds(20), Ct);
        var second = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        Assert.Equal(2, second.Round.Counter);
    }

    [Fact]
    public async Task A_bet_moves_its_stake_into_the_rounds_escrow_and_the_position_of_the_window_that_settles_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        var outcome = await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);

        var bet = Assert.IsType<NumberGameBetRecord>(outcome.Bet);
        Assert.Equal(state.At(1).Id, bet.SegmentId);
        Assert.Equal(state.At(1).Id, bet.SettleSegmentId);
        Assert.Equal(1, bet.SettleSegment);
        Assert.Equal(191, bet.RateHundredths);
        // The client's own line beside the bet, kept word for word: the bet history gives it back as odddesc (contract §4.4).
        Assert.Equal("[0] @ 1.91;over;Number Wheel;Turbo Number Game", bet.ClientNote);
        Assert.Equal(Funds - Ten, outcome.Balance);
        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Ten, await world.EscrowAsync(state.Round.Id, Ct));
        Assert.Equal(Ten, await world.PositionAsync(state.At(1).Id, player));
        Assert.Equal(bet, await world.Store.ReadBetAsync(bet.RequestId, Ct));
    }

    [Fact]
    public async Task A_warrior_bet_of_the_first_window_waits_in_the_position_of_the_third()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        var bet = (await world.TakeAsync(state.Round.Id, player, Warrior2, Ten, Ct)).Bet!;

        Assert.Equal(state.At(1).Id, bet.SegmentId);
        Assert.Equal(1, bet.Segment);
        Assert.Equal(state.At(3).Id, bet.SettleSegmentId);
        Assert.Equal(3, bet.SettleSegment);
        Assert.Equal(194, bet.RateHundredths);
        Assert.Equal(0, await world.PositionAsync(state.At(1).Id, player));
        Assert.Equal(Ten, await world.PositionAsync(state.At(3).Id, player));
    }

    [Fact]
    public async Task A_settled_window_pays_every_winner_its_stake_times_its_rate_and_the_house_takes_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var winner = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, winner, Over, Ten, Ct);
        await world.TakeAsync(state.Round.Id, loser, Under, Ten, Ct);
        var house = await world.HouseCapitalAsync();

        // Ball 40 is Tài: 38..75 of the 75 (over 37.5). 10 000 × 1.91 = 19 100 back; the other 10 000 stays.
        await world.CloseAndSettleOnAsync(lease, state.Round.Id, 40, Ct);

        Assert.Equal(Funds - Ten + 19_100, await world.BalanceAsync(winner.Main, Ct));
        Assert.Equal(Funds - Ten, await world.BalanceAsync(loser.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(state.Round.Id, Ct));
        Assert.Equal(house + 900, await world.HouseCapitalAsync());
        Assert.Equal(19_100, await world.ReturnedAsync(state.At(1).Id, winner));
        Assert.Equal(0, await world.ReturnedAsync(state.At(1).Id, loser));

        var after = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal(NumberGameSegmentStatus.Settled, after.At(1).Status);
        Assert.Equal(NumberGameSegmentStatus.Open, after.At(2).Status);
        Assert.Equal(NumberGameRoundStatus.Running, after.Round.Status);
        Assert.Equal([40], after.PublishedBalls);
    }

    [Fact]
    public async Task The_third_windows_settlement_pays_the_warrior_bet_and_ends_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Warrior2, Ten, Ct);

        // Ball 2 (60) beats ball 3 (10): Warrior 2 wins, 10 000 × 1.94 = 19 400.
        await world.PlayOnAsync(lease, state.Round.Id, [40, 60, 10], Ct);

        var after = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal(NumberGameRoundStatus.Settled, after.Round.Status);
        Assert.NotNull(after.Round.SettledAt);
        Assert.Equal([40, 60, 10], after.PublishedBalls);
        Assert.Equal(Funds - Ten + 19_400, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(19_400, await world.ReturnedAsync(after.At(3).Id, player));
        Assert.Equal(0, await world.EscrowAsync(state.Round.Id, Ct));
    }

    [Fact]
    public async Task A_window_nobody_bet_on_settles_and_opens_the_next()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        await world.CloseAndSettleOnAsync(lease, state.Round.Id, 7, Ct);

        var after = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal(NumberGameSegmentStatus.Settled, after.At(1).Status);
        Assert.Equal(NumberGameSegmentStatus.Open, after.At(2).Status);
        Assert.Null(await world.EscrowAsync(state.Round.Id, Ct));
    }

    [Fact]
    public async Task A_closed_window_holds_its_ball_back_until_it_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        var close = await world.CloseAsync(lease, state.Round.Id, Ct);

        var closed = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal(NumberGameSegmentStatus.Closed, closed.At(1).Status);
        Assert.Equal(close.Ball, closed.At(1).Ball);
        Assert.Null(closed.At(1).PublishedBall);
        Assert.Empty(closed.PublishedBalls);

        await world.SettleAsync(lease, state.Round.Id, Ct);
        Assert.Equal([(int)close.Ball!.Value], (await world.ReadAsync(state.Round.Id, Ct)).PublishedBalls);
    }

    [Theory]
    [InlineData(NumberGameBetRefusal.RateMoved)]
    [InlineData(NumberGameBetRefusal.GateNotOnOffer)]
    [InlineData(NumberGameBetRefusal.NotEnoughCoins)]
    [InlineData(NumberGameBetRefusal.NotOpen)]
    public async Task A_bet_the_window_will_not_have_moves_nothing(NumberGameBetRefusal why)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var request = await world.BetAsync(state.Round.Id, player, Over, Ten, Ct);
        request = why switch
        {
            // A rate the server does not have for that gate at that window.
            NumberGameBetRefusal.RateMoved => request with { ClientRateHundredths = request.ClientRateHundredths + 1 },
            // Next High is Warrior at the first window of a 75-ball table: it is not on offer there.
            NumberGameBetRefusal.GateNotOnOffer => request with
            {
                Bet = new NumberGameBet(NumberGameBetKind.NextHigh, 0),
                ClientRateHundredths = 194,
            },
            NumberGameBetRefusal.NotEnoughCoins => request with { Amount = 5_000_000 },
            _ => request with { SegmentId = state.At(2).Id },
        };

        var outcome = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(NumberGameBetVerdict.Refused, outcome.Verdict);
        Assert.Equal(why, outcome.Refusal);
        Assert.Null(outcome.Bet);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.PositionAsync(state.At(1).Id, player));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.number_game_bet"));
    }

    [Fact]
    public async Task A_bet_past_the_windows_close_is_refused_on_the_databases_clock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var request = await world.BetAsync(state.Round.Id, player, Over, Ten, Ct);
        await world.ShiftAsync(state.Round.Id, TimeSpan.FromSeconds(21), Ct);

        var outcome = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(NumberGameBetVerdict.Refused, outcome.Verdict);
        Assert.Equal(NumberGameBetRefusal.NotOpen, outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_resend_whose_first_attempt_never_landed_is_refused_once_the_window_is_due()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var request = await world.BetAsync(state.Round.Id, player, Over, Ten, Ct);

        // The window's close has come and the driver has not run it yet: the row still says open. A resend skips the look before the
        // ledger, so only the database's clock under the window's lock can refuse it (contract §5.2: odds_id must still be < endat).
        await world.ShiftAsync(state.Round.Id, TimeSpan.FromSeconds(21), Ct);
        Assert.Equal(NumberGameSegmentStatus.Open, (await world.ReadAsync(state.Round.Id, Ct)).At(1).Status);

        var outcome = await world.Store.PlaceBetAgainAsync(request, Ct);

        Assert.Equal(NumberGameBetVerdict.Refused, outcome.Verdict);
        Assert.Equal(NumberGameBetRefusal.NotOpen, outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.number_game_bet"));
    }

    [Fact]
    public async Task The_same_request_id_takes_the_bet_once_however_often_it_is_sent()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var request = await world.BetAsync(state.Round.Id, player, Over, Ten, Ct);

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAgainAsync(request, Ct);

        Assert.Equal(NumberGameBetVerdict.Taken, first.Verdict);
        Assert.Equal(NumberGameBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(first.Bet, again.Bet);
        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Ten, await world.EscrowAsync(state.Round.Id, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.number_game_bet"));
    }

    [Fact]
    public async Task A_resend_of_a_bet_whose_window_has_closed_still_answers_the_bet_it_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var request = await world.BetAsync(state.Round.Id, player, Over, Ten, Ct);
        var taken = await world.Store.PlaceBetAsync(request, Ct);
        await world.CloseAsync(lease, state.Round.Id, Ct);

        var again = await world.Store.PlaceBetAgainAsync(request, Ct);

        Assert.Equal(NumberGameBetVerdict.AlreadyTaken, again.Verdict);
        // The round's instants were moved to bring the close on: the bet is the same row, placed where it was placed.
        Assert.Equal(taken.Bet! with { PlacedAt = again.Bet!.PlacedAt }, again.Bet);
    }

    [Fact]
    public async Task A_frozen_round_gives_back_every_stake_it_never_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);
        await world.TakeAsync(state.Round.Id, player, Warrior2, Ten, Ct);
        var house = await world.HouseCapitalAsync();

        Assert.True(await world.Store.FreezeForVoidAsync(lease, state.Round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, state.Round.Id, Ct));

        var after = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal(NumberGameRoundStatus.Voided, after.Round.Status);
        Assert.All(after.Segments, s => Assert.Equal(NumberGameSegmentStatus.Voided, s.Status));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(state.Round.Id, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(Ten, await world.ReturnedAsync(after.At(1).Id, player));
        Assert.Equal(Ten, await world.ReturnedAsync(after.At(3).Id, player));
    }

    /// <summary>
    /// The lifetime of a player on the admin's page (game.admin_player_lifetime, V1133) reads this game's own rows, a position a window: a
    /// round voided after its first window paid is one voided round, and nets what the wallet does.
    /// </summary>
    [Fact]
    public async Task A_round_voided_part_way_is_one_round_of_a_players_lifetime_and_nets_what_the_wallet_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);
        await world.TakeAsync(state.Round.Id, player, Warrior2, Ten, Ct);
        async Task<JsonArray> LifetimeAsync() =>
            JsonNode.Parse((await db.ScalarAsync<string>($"SELECT game.admin_player_lifetime({player.Id})::text"))!)!.AsArray();

        await world.CloseAndSettleOnAsync(lease, state.Round.Id, 1, Ct);
        Assert.Empty(await LifetimeAsync()); // still being played
        Assert.True(await world.Store.FreezeForVoidAsync(lease, state.Round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, state.Round.Id, Ct));

        // The first window's Over lost on ball 1; the Warrior bet, waiting for the third, came back.
        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
        var line = Assert.Single(await LifetimeAsync())!;
        Assert.Equal((609, 0L, 1L, 2 * Ten, -Ten), (line["gameId"]!.GetValue<int>(), line["rounds"]!.GetValue<long>(), line["voidedRounds"]!.GetValue<long>(),
            line["staked"]!.GetValue<long>(), line["net"]!.GetValue<long>()));
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_and_never_played_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var first = await world.LeaseAsync("host-a", Ct);
        var state = await world.OpenAsync(first, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);

        // The host goes; the window's close comes and goes; another host takes the lease only afterwards.
        await world.ShiftAsync(state.Round.Id, TimeSpan.FromSeconds(21), Ct);
        await world.ExpireLeaseAsync(Ct);
        var next = await world.LeaseAsync("host-b", Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(next, state.Round.Id, Ct));
        Assert.Equal(new NumberGameClose(false, null, null), await world.Store.CloseSegmentAsync(next, state.At(1).Id, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(next, state.Round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(next, state.Round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.All((await world.ReadAsync(state.Round.Id, Ct)).Segments, s => Assert.Null(s.Ball));
    }

    [Fact]
    public async Task A_closed_window_is_settled_never_voided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.CloseAsync(lease, state.Round.Id, Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(lease, state.Round.Id, Ct));
        Assert.False(await world.Store.FreezeMissedCloseAsync(lease, state.Round.Id, Ct));
        Assert.Equal(NumberGameRoundStatus.Running, (await world.ReadAsync(state.Round.Id, Ct)).Round.Status);
    }

    [Fact]
    public async Task The_admins_set_result_lays_the_balls_of_one_round_and_is_bound_to_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct, NumberGameWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var laid = await world.SetResultAsync(NumberGameWorld.Turbo, 7, 33, 61);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        foreach (var ball in new[] { 7, 33, 61 })
        {
            var close = await world.CloseAsync(lease, state.Round.Id, Ct);
            Assert.Equal((short)ball, close.Ball);
            Assert.Equal(NumberGameLever.SetResult, close.Lever);
            await world.SettleAsync(lease, state.Round.Id, Ct);
        }

        Assert.Equal([7, 33, 61], (await world.ReadAsync(state.Round.Id, Ct)).PublishedBalls);
        Assert.All((await world.ReadAsync(state.Round.Id, Ct)).Segments, s => Assert.True(s.Steered));
        Assert.Equal((short)2, await db.ScalarAsync<short>($"SELECT status FROM game.number_game_result_override WHERE id = {laid}"));
        Assert.Equal(
            state.Round.Id,
            await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.number_game_result_override WHERE id = {laid}"));

        // Spent: the round after it draws its own balls.
        await world.ShiftAsync(state.Round.Id, TimeSpan.FromSeconds(20), Ct);
        var next = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        Assert.Null((await world.CloseAsync(lease, next.Round.Id, Ct)).Lever);
    }

    [Fact]
    public async Task Auto_lose_at_a_hundred_draws_the_ball_the_house_keeps_most_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct, NumberGameWorld.SignUpClosed);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);

        var close = await world.CloseAsync(lease, state.Round.Id, Ct);

        Assert.Equal(NumberGameLever.AutoLose, close.Lever);
        Assert.InRange(close.Ball!.Value, (short)1, (short)37);
        await world.SettleAsync(lease, state.Round.Id, Ct);
        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_leaves_a_window_nobody_bet_on_to_the_drum()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct, NumberGameWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);

        Assert.Null((await world.CloseAsync(lease, state.Round.Id, Ct)).Lever);
        Assert.False((await world.ReadAsync(state.Round.Id, Ct)).At(1).Steered);
    }

    [Fact]
    public async Task A_settlement_whose_positions_do_not_match_its_bets_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);
        await world.CloseAsync(lease, state.Round.Id, Ct);
        await world.LayBallAsync(state.At(1).Id, 40, Ct);

        // A stake the bets do not account for: the brake holds and nothing is paid (CLAUDE.md §3.2 rule 16).
        await world.TamperStakeAsync(state.At(1).Id, 1_000, Ct);

        await Assert.ThrowsAsync<NumberGameEscrowMismatchException>(
            async () => await world.Store.SettleSegmentAsync(lease, state.At(1).Id, Ct));

        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Ten, await world.EscrowAsync(state.Round.Id, Ct));
        Assert.Equal(NumberGameSegmentStatus.Closed, (await world.ReadAsync(state.Round.Id, Ct)).At(1).Status);
    }

    [Fact]
    public async Task A_close_racing_bets_takes_every_one_of_them_or_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 8; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds, Ct));
        }

        var requests = new List<NumberGameBetRequest>();
        foreach (var player in players)
        {
            requests.Add(await world.BetAsync(state.Round.Id, player, Over, Ten, Ct));
        }

        // The window falls due while the bets are in flight: each is taken whole or refused, never half.
        await world.ShiftAsync(state.Round.Id, TimeSpan.FromSeconds(20), Ct);
        var racing = requests.Select(request => world.Store.PlaceBetAsync(request, Ct)).ToList();
        var close = world.Store.CloseSegmentAsync(lease, state.At(1).Id, Ct);
        var outcomes = await Task.WhenAll(racing);
        Assert.True((await close).Closed);

        var taken = outcomes.Count(outcome => outcome.Verdict == NumberGameBetVerdict.Taken);
        Assert.All(outcomes, outcome => Assert.NotEqual(NumberGameBetVerdict.AlreadyTaken, outcome.Verdict));
        Assert.Equal(taken * Ten, await world.EscrowAsync(state.Round.Id, Ct) ?? 0);
        Assert.Equal((long)taken, await db.ScalarAsync<long>("SELECT count(*) FROM game.number_game_bet"));
        Assert.Equal(
            taken * Ten,
            await db.ScalarAsync<long>(
                $"SELECT coalesce(sum(stake), 0)::bigint FROM game.number_game_round_player WHERE segment_id = {state.At(1).Id}"));
    }

    [Fact]
    public async Task A_mini_table_runs_on_thirty_five_balls_and_its_own_rates()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await NumberGameWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Mini, Ct);

        // Mini over 17.5: 18..35 of 35 — 9700 × 35 / (100 × 18) = 1.88.
        var bet = (await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct)).Bet!;
        Assert.Equal(188, bet.RateHundredths);

        await world.CloseAndSettleOnAsync(lease, state.Round.Id, 20, Ct);
        Assert.Equal(Funds - Ten + 18_800, await world.BalanceAsync(player.Main, Ct));
    }
}

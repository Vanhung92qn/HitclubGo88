using Games.Blackjack;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Blackjack.BlackjackWorld;

namespace Platform.Ledger.Tests.Blackjack;

/// <summary>
/// Blackjack's money on real PostgreSQL, through the runtime role, every result read back from the ledger (docs/THIET-KE-BLACKJACK.md §6,
/// M1–M10). Expected amounts are worked out by hand from the rules image: never by the code under test. The room's stake is 1,000.
/// </summary>
public sealed class BlackjackRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The cards of a deal to one seat: its two, then the dealer's up and hole in the deal's order, then what follows.</summary>
    private static Stacked OneSeat(Card first, Card second, Card up, Card hole, params Card[] then) =>
        new([first, up, second, hole, .. then]);

    private static async Task<(BlackjackWorld World, BlackjackLease Lease, TestPlayer Player, long Round)> PlayingAsync(TestDatabase db, long bet = 1_000)
    {
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(round, player, bet, cancellationToken: Ct);
        return (world, lease, player, round);
    }

    // ---- Seats ----

    [Fact]
    public async Task A_player_sits_at_the_lowest_free_seat_once_and_a_full_table_refuses()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(0, await world.Store.SitAsync(Room, first.Id, "a", Funds, Ct));
        Assert.Equal(0, await world.Store.SitAsync(Room, first.Id, "a", Funds, Ct));
        for (var seat = 1; seat < 5; seat++)
        {
            var next = await world.Players.PlayerAsync(Funds, Ct);
            Assert.Equal(seat, await world.Store.SitAsync(Room, next.Id, "b", Funds, Ct));
        }

        var late = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Null(await world.Store.SitAsync(Room, late.Id, "c", Funds, Ct));
        var told = await world.ToldAsync(cancellationToken: Ct);
        Assert.Equal(5, told.Count(row => row.Kind == BlackjackToldKind.PlayerJoined));
    }

    [Fact]
    public async Task A_player_with_money_in_the_round_can_neither_leave_nor_sit_elsewhere()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);

        Assert.False(await world.Store.LeaveAsync(Room, player.Id, Ct));
        Assert.Null(await world.Store.SitAsync(0, player.Id, "a", Funds, Ct));

        // A surrender ends its part of the round: it may go.
        await world.DealAsync(lease, round, OneSeat(C(9), C(7), C(10), C(8)), cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Surrender, cancellationToken: Ct);
        Assert.True(await world.Store.LeaveAsync(Room, player.Id, Ct));
        Assert.Contains(await world.ToldAsync(cancellationToken: Ct), told => told.Kind == BlackjackToldKind.PlayerLeft);
    }

    [Fact]
    public async Task A_round_opens_only_with_someone_alive_at_the_room_the_switch_open_and_the_last_round_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.False(await world.Store.OpenAsync(lease, Room, Ct));
        await world.SeatedAsync(Funds, cancellationToken: Ct);
        Assert.True(await world.Store.OpenAsync(lease, Room, Ct));
        Assert.False(await world.Store.OpenAsync(lease, Room, Ct));

        var otherRoom = await world.SeatedAsync(Funds, 1, Ct);
        await AdminAsync(db, "UPDATE game.game_switch SET open = false WHERE game_id = 13");
        Assert.False(await world.Store.OpenAsync(lease, 1, Ct));
        await AdminAsync(db, "UPDATE game.game_switch SET open = true WHERE game_id = 13");

        await AdminAsync(db, $"UPDATE game.blackjack_seat SET last_seen_at = clock_timestamp() - interval '1 minute' WHERE player_id = {otherRoom.Id}");
        Assert.False(await world.Store.OpenAsync(lease, 1, Ct));

        // The one room that plays with nobody at it, so that a driver is seen to drive; its empty round costs a row and nothing else.
        var always = BlackjackRoundStore.AlwaysPlaying;
        Assert.True(await world.Store.OpenAsync(lease, always, Ct));
        var round = (await world.Store.LookAtRoomsAsync(Ct)).Rooms.Single(room => room.Room == always).RoundId!.Value;
        await world.DealAsync(lease, round, new Stacked(), always, Ct);
        Assert.Equal(0, await world.LedgerTransactionsAsync(round));
        Assert.True(await world.Store.OpenAsync(lease, always, Ct));
    }

    [Fact]
    public async Task A_seat_nobody_watches_ends_unless_its_money_is_in_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, _) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await AdminAsync(db, "UPDATE game.blackjack_seat SET last_seen_at = clock_timestamp() - interval '1 minute'");

        Assert.Equal(1, await world.Store.EndStaleSeatsAsync(Room, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_seat WHERE left_at IS NULL AND player_id = {player.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_seat WHERE left_at IS NULL AND player_id = {other.Id}"));
    }

    // ---- Bets (M1, M2) ----

    [Fact]
    public async Task A_bet_moves_from_the_wallet_to_the_escrow_and_tells_the_total()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);
        await world.BetAsync(round, player, 2_000, cancellationToken: Ct);

        Assert.Equal(Funds - 3_000, await world.GoldAsync(player, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round, Ct));
        var last = (await world.ToldAsync(cancellationToken: Ct)).Last(told => told.Kind == BlackjackToldKind.BetPlaced);
        Assert.Equal(3_000, last.Total);
        Assert.Equal(Funds - 3_000, last.Gold);
    }

    [Fact]
    public async Task A_bet_sent_again_is_applied_once_and_the_same_key_for_another_amount_fails_loudly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);
        var order = new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, 2_000);

        Assert.Null((await world.Store.PlaceBetAsync(order, Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(order, Ct)).Refusal);
        Assert.Equal(Funds - 3_000, await world.GoldAsync(player, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round, Ct));
        Assert.Equal(3_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.blackjack_round_player WHERE round_id = {round}"));

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.PlaceBetAsync(order with { Amount = 5_000 }, Ct));
        Assert.Equal(Funds - 3_000, await world.GoldAsync(player, Ct));
    }

    [Fact]
    public async Task A_bet_after_the_bell_is_refused_and_nothing_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);
        await world.ClockRunsOutAsync(round, Ct);

        var answer = await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, 1_000), Ct);

        Assert.Equal(BlackjackRefusal.WrongPhase, answer.Refusal);
        Assert.Equal(Funds - 1_000, await world.GoldAsync(player, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round, Ct));
    }

    [Theory]
    [InlineData(500, BlackjackRefusal.NotAMultiple)]
    [InlineData(0, BlackjackRefusal.NotAMultiple)]
    [InlineData(100_000, BlackjackRefusal.OverLimit)]
    public async Task A_bet_outside_the_table_is_refused(long amount, BlackjackRefusal refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);

        var answer = await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, amount), Ct);

        Assert.Equal(refusal, answer.Refusal);
        Assert.Equal(Funds - 1_000, await world.GoldAsync(player, Ct));
    }

    [Fact]
    public async Task A_bet_past_the_wallet_or_without_a_seat_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var poor = await world.SeatedAsync(500, cancellationToken: Ct);
        var stranger = await world.Players.PlayerAsync(Funds, Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);

        Assert.Equal(BlackjackRefusal.InsufficientFunds, (await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, poor.Id, 1_000), Ct)).Refusal);
        Assert.Equal(BlackjackRefusal.NotInRound, (await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, stranger.Id, 1_000), Ct)).Refusal);
        Assert.Equal(500, await world.GoldAsync(poor, Ct));
    }

    [Fact]
    public async Task A_pair_bet_needs_a_main_bet_and_a_seat_that_has_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);

        Assert.Equal(BlackjackRefusal.NoMainBet, (await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, other.Id, 1_000, player.Id), Ct)).Refusal);
        Assert.Equal(BlackjackRefusal.TargetHasNoBet, (await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, 1_000, other.Id), Ct)).Refusal);

        await world.PairAsync(round, player, player, 2_000, Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        await world.PairAsync(round, other, player, 1_000, Ct);

        Assert.Equal(Funds - 3_000, await world.GoldAsync(player, Ct));
        Assert.Equal(1_000 + 2_000 + 1_000 + 1_000, await world.EscrowAsync(round, Ct));
        var last = (await world.ToldAsync(cancellationToken: Ct)).Last(told => told.Kind == BlackjackToldKind.PairPlaced);
        Assert.Equal(3_000, last.Total);
        Assert.Equal(1_000, last.Amount);
    }

    [Fact]
    public async Task A_bet_racing_the_close_is_taken_whole_or_refused_and_the_books_agree()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var bets = Enumerable.Range(0, 30).Select(_ => world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, 1_000), Ct)).ToList();
        await world.ClockRunsOutAsync(round, Ct);
        Assert.True(await world.Store.CloseBettingAsync(lease, round, Room, Ct));
        var answers = await Task.WhenAll(bets);

        var taken = answers.Count(answer => answer.Refusal is null);
        Assert.All(answers.Where(answer => answer.Refusal is not null), answer => Assert.Equal(BlackjackRefusal.WrongPhase, answer.Refusal));
        var expected = 1_000 + (taken * 1_000);
        Assert.Equal(expected, await world.EscrowAsync(round, Ct));
        Assert.Equal(Funds - expected, await world.GoldAsync(player, Ct));
        Assert.Equal((long)expected, await db.ScalarAsync<long>($"SELECT bet FROM game.blackjack_round_player WHERE round_id = {round}"));
    }

    // ---- The deal (M3) ----

    [Fact]
    public async Task A_deal_tells_the_up_card_alone_and_the_hole_card_is_nowhere_in_what_is_told()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, _, round) = await PlayingAsync(db);

        await world.DealAsync(lease, round, OneSeat(C(9), C(7), C(10), C(8)), cancellationToken: Ct);

        var dealt = (await world.ToldAsync(cancellationToken: Ct)).Single(told => told.Kind == BlackjackToldKind.Dealt);
        Assert.Equal([C(10).Code], dealt.DealerCards);
        Assert.DoesNotContain(C(8).Code.ToString(System.Globalization.CultureInfo.InvariantCulture), await db.ScalarAsync<string>($"SELECT coalesce(string_agg(body->>'dc', ','), '') FROM game.blackjack_event"), StringComparison.Ordinal);
        Assert.Equal([C(9).Code, C(7).Code], Assert.Single(dealt.Entries!).Hand!.Cards);
        Assert.Equal(1, await world.LedgerTransactionsAsync(round));
    }

    [Fact]
    public async Task What_is_told_before_the_settlement_does_not_depend_on_the_hole_card()
    {
        // The same round twice but for the hole card: everything told until the settlement is the same, byte for byte.
        async Task<string[]> TellAsync(Card hole)
        {
            await using var db = await fixture.CreateDatabaseAsync();
            var (world, lease, player, round) = await PlayingAsync(db);
            await world.PairAsync(round, player, player, 1_000, Ct);
            await world.DealAsync(lease, round, OneSeat(C(9), C(9, 1), C(10), hole), cancellationToken: Ct);
            await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
            await world.MoveAsync(round, player, MoveKind.Split, Stacked.After([C(9), C(9, 1), C(10), hole], C(2), C(3)), Ct);
            await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);
            var read = await db.ScalarAsync<string>("SELECT string_agg(body::text, E'\n' ORDER BY seq) FROM game.blackjack_event");
            // The player's id is the test run's, and the one thing that may differ.
            return read.Replace(player.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "P", StringComparison.Ordinal).Split('\n');
        }

        var one = await TellAsync(C(8));
        var other = await TellAsync(C(7));
        Assert.True(one.Length >= 6, $"{one.Length} rows told");
        Assert.Contains(one, row => row.Contains("\"dc\": [36]", StringComparison.Ordinal));
        Assert.Equal(one, other);
    }

    [Fact]
    public async Task A_pair_that_hits_pays_eleven_to_one_at_the_deal_and_one_that_misses_goes_to_the_house()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        await world.PairAsync(round, other, player, 1_000, Ct);
        await world.PairAsync(round, player, other, 2_000, Ct);
        var houseBefore = await world.HouseAsync(Ct);

        // Player: 8 8 (a pair). Other: 10 K (no pair). Deal order: seat 0, seat 1, dealer, seat 0, seat 1, dealer.
        await world.DealAsync(lease, round, new Stacked(C(8), C(10), C(9), C(8, 1), C(13), C(8, 2)), cancellationToken: Ct);

        Assert.Equal(Funds - 1_000 - 2_000, await world.GoldAsync(player, Ct));
        // The other: 100,000 − 1,000 main − 1,000 pair + 12,000 back.
        Assert.Equal(Funds - 2_000 + 12_000, await world.GoldAsync(other, Ct));
        Assert.Equal(2_000, await world.EscrowAsync(round, Ct));
        // The house: 2,000 kept, 11,000 paid beyond the 1,000 stake.
        Assert.Equal(houseBefore + 2_000 - 11_000, await world.HouseAsync(Ct));

        var dealt = (await world.ToldAsync(cancellationToken: Ct)).Single(told => told.Kind == BlackjackToldKind.Dealt);
        var winner = dealt.Entries!.Single(entry => entry.PlayerId == other.Id);
        Assert.Equal(11_000, winner.PairWinnings);
        Assert.Equal(Funds - 2_000 + 12_000, winner.Gold);
        Assert.Equal([player.Id], winner.WonPairsOn);
        Assert.Null(dealt.Entries!.Single(entry => entry.PlayerId == player.Id).PairWinnings);
    }

    [Fact]
    public async Task A_dealer_blackjack_under_an_up_ten_is_told_by_the_settlement_alone_with_the_deal_in_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.PairAsync(round, player, player, 1_000, Ct);

        await world.DealAsync(lease, round, OneSeat(C(9), C(9, 1), C(13), C(1)), cancellationToken: Ct);
        Assert.DoesNotContain(await world.ToldAsync(cancellationToken: Ct), told => told.Kind == BlackjackToldKind.Dealt);

        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
        var finished = (await world.ToldAsync(cancellationToken: Ct)).Single(told => told.Kind == BlackjackToldKind.Finished);
        Assert.Equal([C(13).Code, C(1).Code], finished.DealerCards);
        var entry = Assert.Single(finished.Entries!);
        Assert.Equal([C(9).Code, C(9, 1).Code], entry.Hand!.Cards);
        Assert.Equal(11_000, entry.PairWinnings);
        Assert.Equal(-1, entry.Result);
        // 100,000 − 1,000 − 1,000 + 12,000 (the pair); the main bet lost.
        Assert.Equal(110_000, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task A_round_nobody_bet_on_ends_without_money_and_idle_seats_are_told_to_go_at_the_fifth()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        for (var i = 0; i < 5; i++)
        {
            var round = await world.OpenAsync(lease, cancellationToken: Ct);
            await world.DealAsync(lease, round, new Stacked(), cancellationToken: Ct);
            Assert.Equal(0, await world.LedgerTransactionsAsync(round));
        }

        var told = await world.ToldAsync(cancellationToken: Ct);
        Assert.Equal(BlackjackRoundStore.IdleWords, told.Single(row => row.Kind == BlackjackToldKind.Dismissed).Words);
        Assert.Contains(told, row => row.Kind == BlackjackToldKind.PlayerLeft && row.PlayerId == player.Id);
        Assert.False(await world.Store.OpenAsync(lease, Room, Ct));
    }

    [Fact]
    public async Task A_stale_lease_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, _, round) = await PlayingAsync(db);
        await world.ClockRunsOutAsync(round, Ct);
        var later = await world.LeaseAsync(cancellationToken: Ct); // The same host again: a newer epoch.
        Assert.NotEqual(lease.Epoch, later.Epoch);

        Assert.False(await world.Store.CloseBettingAsync(lease, round, Room, Ct));
        Assert.True(await world.Store.CloseBettingAsync(later, round, Room, Ct));
    }

    // ---- Moves (M4–M8) ----

    [Fact]
    public async Task Hits_and_a_stand_move_no_money_and_tell_the_cards()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(2), C(3), C(10), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        var transactions = await world.LedgerTransactionsAsync(round);

        await world.MoveAsync(round, player, MoveKind.Hit, Stacked.After([C(10), C(8), C(2), C(3)], C(4)), Ct);

        var told = await world.ToldAsync(cancellationToken: Ct);
        Assert.Equal(player.Id, told.Single(row => row.Kind == BlackjackToldKind.TurnChanged).TurnPlayer);
        var hit = told.Single(row => row.Kind == BlackjackToldKind.Hit);
        Assert.Equal(3, hit.Entry!.Hand!.Cards.Count);
        Assert.Equal(2, hit.Entry.State);

        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);
        Assert.Equal(transactions, await world.LedgerTransactionsAsync(round));
        Assert.Equal(1_000, await world.EscrowAsync(round, Ct));
        // Nobody else to turn to: the last move waits for the settlement's fP.
        Assert.DoesNotContain(await world.ToldAsync(cancellationToken: Ct), row => row.Kind == BlackjackToldKind.TurnChanged && row.Last is not null);
        Assert.Equal((short)BlackjackRoundStatus.DealerTurn, await db.ScalarAsync<short>($"SELECT status FROM game.blackjack_round WHERE id = {round}"));
    }

    [Fact]
    public async Task A_double_charges_the_bet_draws_one_card_and_pays_on_the_doubled_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(5), C(6), C(10), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        await world.MoveAsync(round, player, MoveKind.DoubleDown, Stacked.After([C(10), C(8), C(5), C(6)], C(13)), Ct);

        Assert.Equal(Funds - 2_000, await world.GoldAsync(player, Ct));
        Assert.Equal(2_000, await world.EscrowAsync(round, Ct));
        var told = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Doubled);
        Assert.Equal(2_000, told.Entry!.Hand!.Bet);
        Assert.Equal(Funds - 2_000, told.Entry.Gold);

        // 21 against 18: 1:1 on 2,000.
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
        Assert.Equal(Funds + 2_000, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        var finished = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Finished);
        Assert.Equal(4, finished.Last!.State);
        Assert.Equal(4_000, finished.Last.Returned);
        Assert.Equal(2_000, finished.Last.Net);
        Assert.Empty(finished.Entries!);
    }

    [Fact]
    public async Task A_double_past_the_wallet_is_refused_and_no_card_is_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(1_500, cancellationToken: Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);
        await world.BetAsync(round, player, 1_000, cancellationToken: Ct);
        await world.DealAsync(lease, round, OneSeat(C(5), C(6), C(10), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        var answer = await world.Store.DoubleDownAsync(round, Room, player.Id, 1, Stacked.After([C(10), C(8), C(5), C(6)], C(2)), Ct);

        Assert.Equal(BlackjackRefusal.InsufficientFunds, answer.Refusal);
        Assert.Equal(500, await world.GoldAsync(player, Ct));
        Assert.Equal(2, await db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.blackjack_hand WHERE round_id = {round}"));
    }

    [Fact]
    public async Task A_double_sent_again_when_its_outcome_is_not_known_stays_on_its_hand_and_is_charged_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var dealt = new[] { C(9), C(8), C(10), C(13) };
        await world.DealAsync(lease, round, OneSeat(C(10), C(13), C(9), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Split, Stacked.After(dealt, C(5), C(6)), Ct);

        // The first hand doubled: the commit done, the answer lost; the turn is on the second hand now.
        var hand = await world.Store.ReadTurnHandAsync(round, Ct);
        Assert.Equal(1, hand);
        var cards = Stacked.After([.. dealt, C(5), C(6)], C(2, 1), C(3, 1));
        Assert.Null((await world.Store.DoubleDownAsync(round, Room, player.Id, hand, cards, Ct)).Refusal);
        Assert.Equal(2, await world.Store.ReadTurnHandAsync(round, Ct));
        var gold = await world.GoldAsync(player, Ct);

        // 🔴 The same double again, as the host retries it: applied once. Its hand read afresh, it would have doubled the second hand too.
        Assert.Null((await world.Store.DoubleDownAsync(round, Room, player.Id, hand, cards, Ct)).Refusal);

        Assert.Equal(gold, await world.GoldAsync(player, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round, Ct));
        Assert.Equal(1_000, await db.ScalarAsync<long>($"SELECT bet FROM game.blackjack_hand WHERE round_id = {round} AND hand_no = 2"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT doubled FROM game.blackjack_hand WHERE round_id = {round} AND hand_no = 2"));
        Assert.Equal(2, await world.Store.ReadTurnHandAsync(round, Ct));

        // The second hand's own double is another double: its own hand, its own key, its own money.
        await world.MoveAsync(round, player, MoveKind.DoubleDown, Stacked.After([.. dealt, C(5), C(6), C(2, 1)], C(3, 1)), Ct);
        Assert.Equal(gold - 1_000, await world.GoldAsync(player, Ct));
        Assert.Equal(4_000, await world.EscrowAsync(round, Ct));
        Assert.True(await db.ScalarAsync<bool>($"SELECT doubled FROM game.blackjack_hand WHERE round_id = {round} AND hand_no = 2"));
    }

    [Fact]
    public async Task A_move_cannot_be_a_double_that_does_not_say_its_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, round) = await PlayingAsync(db);

        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.MoveAsync(round, Room, player.Id, MoveKind.DoubleDown, new Stacked(), Ct));
    }

    [Fact]
    public async Task A_bet_under_way_keeps_its_seat_from_a_join_at_another_room()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(Funds, cancellationToken: Ct);
        var round = await world.OpenAsync(lease, cancellationToken: Ct);
        await using var hold = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await hold.BeginTransactionAsync(Ct);
        await using (var locked = new Npgsql.NpgsqlCommand($"SELECT 1 FROM game.blackjack_room WHERE game_id = 13 AND room = {Room} FOR UPDATE", hold, transaction))
        {
            await locked.ExecuteScalarAsync(Ct);
        }

        // The bet first in the room's line, past its accounts; then the join at another room, which must wait its turn at this one to decide.
        var bet = world.BetAsync(round, player, 1_000, cancellationToken: Ct);
        await Task.Delay(300, Ct);
        var join = world.Store.SitAsync(0, player.Id, "a", Funds, Ct);
        await Task.Delay(300, Ct);
        Assert.False(join.IsCompleted);
        await transaction.RollbackAsync(Ct);
        await bet;

        Assert.Null(await join);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_seat WHERE player_id = {player.Id} AND room = {Room} AND left_at IS NULL"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_seat WHERE player_id = {player.Id} AND room = 0 AND left_at IS NULL"));
    }

    [Fact]
    public async Task A_split_charges_the_bet_and_keeps_the_clients_order_of_hands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(10), C(13), C(9), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        await world.MoveAsync(round, player, MoveKind.Split, Stacked.After([C(9), C(8), C(10), C(13)], C(5), C(6)), Ct);

        Assert.Equal(Funds - 2_000, await world.GoldAsync(player, Ct));
        Assert.Equal(2_000, await world.EscrowAsync(round, Ct));
        var split = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Split).Entry!;
        Assert.Equal([C(13).Code, C(6).Code], split.Hand!.Cards);
        Assert.Equal([C(10).Code, C(5).Code], split.SecondHand!.Cards);
        Assert.Equal(Funds - 2_000, split.Gold);
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.blackjack_hand WHERE round_id = {round}"));

        // The first hand stands (1009), the second too: both against the dealer's 17 (9 + 8): 16 loses, 15 loses.
        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);
        Assert.Contains(await world.ToldAsync(cancellationToken: Ct), row => row.Kind == BlackjackToldKind.StoodFirstHand);
        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
        Assert.Equal(Funds - 2_000, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task An_insurance_is_paid_two_to_one_against_a_dealer_blackjack_and_covers_the_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(9), C(9, 1), C(1), C(13)), cancellationToken: Ct);

        await world.MoveAsync(round, player, MoveKind.Insurance, cancellationToken: Ct);
        Assert.Equal(Funds - 1_500, await world.GoldAsync(player, Ct));
        Assert.Equal(1_500, await world.EscrowAsync(round, Ct));

        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));

        // Lost 1,000, the insurance 500 back with 1,000 on top: even.
        Assert.Equal(Funds, await world.GoldAsync(player, Ct));
        var finished = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Finished);
        var entry = Assert.Single(finished.Entries!);
        Assert.Equal(1_500, entry.Returned);
        Assert.Equal(500, entry.Net);
        Assert.Equal(-1, entry.Result);
    }

    [Fact]
    public async Task An_insurance_is_lost_when_the_dealer_has_no_blackjack()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var houseBefore = await world.HouseAsync(Ct);
        await world.DealAsync(lease, round, OneSeat(C(10), C(9), C(1), C(7)), cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Insurance, cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));

        // 19 beats the dealer's soft 18: +1,000 on the bet, −500 on the insurance.
        Assert.Equal(Funds + 500, await world.GoldAsync(player, Ct));
        Assert.Equal(houseBefore - 500, await world.HouseAsync(Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task A_surrender_gives_half_back_the_rest_to_the_house_at_once_and_the_escrow_lets_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        var houseBefore = await world.HouseAsync(Ct);
        await world.DealAsync(lease, round, new Stacked(C(9), C(9, 1), C(10), C(7), C(9, 2), C(8)), cancellationToken: Ct);

        await world.MoveAsync(round, player, MoveKind.Surrender, cancellationToken: Ct);

        Assert.Equal(Funds - 500, await world.GoldAsync(player, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round, Ct));
        Assert.Equal(houseBefore + 500, await world.HouseAsync(Ct));
        var told = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Surrendered);
        Assert.Equal(500, told.Amount);
        Assert.Equal(-500, told.Net);
        Assert.Equal(Funds - 500, told.Gold);

        // Sent again: applied once.
        Assert.Null((await world.Store.MoveAsync(round, Room, player.Id, MoveKind.Surrender, new Stacked(), Ct)).Refusal);
        Assert.Equal(Funds - 500, await world.GoldAsync(player, Ct));

        // And it is no entry of the settlement.
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, other, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
        var finished = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Finished);
        Assert.Empty(finished.Entries!);
        Assert.Equal(other.Id, finished.Last!.PlayerId);
        Assert.Equal(Funds - 500, await world.GoldAsync(player, Ct));
    }

    [Fact]
    public async Task Even_money_pays_one_to_one_from_the_house_at_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var houseBefore = await world.HouseAsync(Ct);
        await world.DealAsync(lease, round, OneSeat(C(1), C(13), C(1, 1), C(8)), cancellationToken: Ct);

        await world.MoveAsync(round, player, MoveKind.EvenMoney, cancellationToken: Ct);

        Assert.Equal(Funds + 1_000, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Equal(houseBefore - 1_000, await world.HouseAsync(Ct));
        var told = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.EvenMoney);
        Assert.Equal(1_000, told.Amount);

        // Everyone has left the round: checking is over before its bar, and the settlement moves no money.
        Assert.True(await world.Store.EndCheckingAsync(lease, round, Room, Ct));
        var transactions = await world.LedgerTransactionsAsync(round);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
        Assert.Equal(transactions, await world.LedgerTransactionsAsync(round));
        Assert.Equal(Funds + 1_000, await world.GoldAsync(player, Ct));
    }

    [Fact]
    public async Task A_move_of_the_wrong_seat_or_the_wrong_phase_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        Assert.Equal(BlackjackRefusal.WrongPhase, (await world.Store.MoveAsync(round, Room, player.Id, MoveKind.Hit, new Stacked(), Ct)).Refusal);

        await world.DealAsync(lease, round, new Stacked(C(9), C(9, 1), C(10), C(7), C(9, 2), C(8)), cancellationToken: Ct);
        Assert.Equal(BlackjackRefusal.WrongPhase, (await world.Store.MoveAsync(round, Room, player.Id, MoveKind.Hit, new Stacked(), Ct)).Refusal);

        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        Assert.Equal(BlackjackRefusal.NotYourTurn, (await world.Store.MoveAsync(round, Room, other.Id, MoveKind.Stand, new Stacked(), Ct)).Refusal);
        Assert.Equal(BlackjackRefusal.NotYourTurn, (await world.Store.DoubleDownAsync(round, Room, other.Id, 1, new Stacked(), Ct)).Refusal);
        Assert.Equal(BlackjackRefusal.WrongPhase, (await world.Store.MoveAsync(round, Room, player.Id, MoveKind.Surrender, new Stacked(), Ct)).Refusal);
        Assert.Equal(Funds - 1_000, await world.GoldAsync(other, Ct));
    }

    [Fact]
    public async Task A_turn_whose_clock_ran_out_stands_and_the_next_seat_plays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        await world.DealAsync(lease, round, new Stacked(C(9), C(9, 1), C(10), C(7), C(9, 2), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        Assert.False(await world.Store.StandForTurnAsync(lease, round, Room, Ct));
        await world.ClockRunsOutAsync(round, Ct);
        Assert.True(await world.Store.StandForTurnAsync(lease, round, Room, Ct));

        var turned = (await world.ToldAsync(cancellationToken: Ct)).Last(row => row.Kind == BlackjackToldKind.TurnChanged);
        Assert.Equal(other.Id, turned.TurnPlayer);
        Assert.Equal(player.Id, turned.Last!.PlayerId);
        Assert.Equal(3, turned.Last.State);
    }

    // ---- The settlement (M9) ----

    [Fact]
    public async Task A_blackjack_pays_three_to_two_a_push_returns_the_bet_and_the_house_takes_the_difference()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var pusher = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, pusher, 2_000, cancellationToken: Ct);
        var loser = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, loser, 3_000, cancellationToken: Ct);
        var houseBefore = await world.HouseAsync(Ct);

        // Seats: A K (a blackjack), 10 8 (18), 10 6 (16). Dealer: 10 8 (18).
        await world.DealAsync(lease, round, new Stacked(C(1), C(10), C(10, 1), C(10, 2), C(13), C(8), C(6), C(8, 1)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, pusher, MoveKind.Stand, cancellationToken: Ct);
        await world.MoveAsync(round, loser, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));

        Assert.Equal(Funds + 1_500, await world.GoldAsync(player, Ct));
        Assert.Equal(Funds, await world.GoldAsync(pusher, Ct));
        Assert.Equal(Funds - 3_000, await world.GoldAsync(loser, Ct));
        Assert.Equal(houseBefore + 1_500, await world.HouseAsync(Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));

        var finished = (await world.ToldAsync(cancellationToken: Ct)).Single(row => row.Kind == BlackjackToldKind.Finished);
        Assert.Equal([C(10, 2).Code, C(8, 1).Code], finished.DealerCards);
        Assert.Equal(loser.Id, finished.Last!.PlayerId);
        Assert.Equal(-3_000, finished.Last.Net);
        Assert.Equal(2, finished.Entries!.Count);
        Assert.Equal(2_500L, await db.ScalarAsync<long>($"SELECT returned FROM game.blackjack_round_player WHERE round_id = {round} AND player_id = {player.Id}"));
        Assert.Equal((short)HandResult.Blackjack, await db.ScalarAsync<short>($"SELECT result FROM game.blackjack_hand WHERE round_id = {round} AND player_id = {player.Id}"));
    }

    [Fact]
    public async Task The_dealer_draws_in_the_settlement_and_a_round_is_settled_once_however_many_drivers_try()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(10), C(9), C(2), C(3)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);

        // Eight at once, each with its own stack: 2 3 then 4 5 6 = 20 beats 19.
        var tries = Enumerable.Range(0, 8).Select(_ =>
            world.Store.SettleAsync(lease, round, Room, Stacked.After([C(10), C(2), C(9), C(3)], C(4), C(5), C(6)), Ct));
        var settled = await Task.WhenAll(tries);

        Assert.Contains(true, settled);
        Assert.Equal(Funds - 1_000, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BlackjackRound} AND reference_id = {round} AND kind = 21"));
        Assert.Equal(1, (await world.ToldAsync(cancellationToken: Ct)).Count(row => row.Kind == BlackjackToldKind.Finished));
        Assert.False(await world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_what_the_hands_say_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(10), C(9), C(10, 1), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Stand, cancellationToken: Ct);

        // The bet's row says 1,000; a row that lies about the hand: it stands at 5,000.
        await AdminAsync(db, $"UPDATE game.blackjack_hand SET bet = 5000 WHERE round_id = {round}");
        await Assert.ThrowsAsync<BlackjackEscrowMismatchException>(() => world.Store.SettleAsync(lease, round, Room, new Stacked(), Ct));

        Assert.Equal(Funds - 1_000, await world.GoldAsync(player, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round, Ct));
        Assert.Equal((short)BlackjackRoundStatus.DealerTurn, await db.ScalarAsync<short>($"SELECT status FROM game.blackjack_round WHERE id = {round}"));
    }

    [Fact]
    public async Task A_round_goes_on_under_another_store_as_if_nothing_had_happened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(5), C(6), C(10), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        // Another host: its own store, the lease offered and taken.
        var other = new BlackjackRoundStore(db.App, db.Ledger, GameId);
        Assert.True(await world.Store.OfferLeaseAsync(lease, Ct));
        var taken = await other.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(taken);

        Assert.Null((await other.DoubleDownAsync(round, Room, player.Id, 1, Stacked.After([C(10), C(8), C(5), C(6)], C(10, 1)), Ct)).Refusal);
        Assert.True(await other.SettleAsync(taken, round, Room, new Stacked(), Ct));
        Assert.Equal(Funds + 2_000, await world.GoldAsync(player, Ct));
    }

    // ---- The void (M10) ----

    [Fact]
    public async Task A_void_before_the_deal_gives_every_stake_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.PairAsync(round, player, player, 1_000, Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round, Ct));
        Assert.Equal(BlackjackRefusal.WrongPhase, (await world.Store.PlaceBetAsync(new BlackjackBetOrder(Guid.NewGuid(), round, Room, player.Id, 1_000), Ct)).Refusal);
        Assert.True(await world.Store.VoidAsync(lease, round, Room, Ct));

        Assert.Equal(Funds, await world.GoldAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Contains(await world.ToldAsync(cancellationToken: Ct), row => row.Kind == BlackjackToldKind.Voided);
    }

    [Fact]
    public async Task A_void_gives_back_what_stands_and_leaves_what_is_done_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        var other = await world.SeatedAsync(Funds, cancellationToken: Ct);
        await world.BetAsync(round, other, 1_000, cancellationToken: Ct);
        await world.PairAsync(round, other, player, 1_000, Ct);

        // Player 9 9, a pair: the other's pair bet is paid at the deal. The player surrenders; the other stays in.
        await world.DealAsync(lease, round, new Stacked(C(9), C(5), C(10), C(9, 1), C(6), C(8)), cancellationToken: Ct);
        await world.MoveAsync(round, player, MoveKind.Surrender, cancellationToken: Ct);
        var playerGold = await world.GoldAsync(player, Ct);
        var houseAfterMoves = await world.HouseAsync(Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round, Room, Ct));

        Assert.Equal(playerGold, await world.GoldAsync(player, Ct));
        // The other: −1,000 −1,000, +12,000 at the deal, +1,000 the main bet back.
        Assert.Equal(Funds + 11_000, await world.GoldAsync(other, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Equal(houseAfterMoves, await world.HouseAsync(Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BlackjackRound} AND reference_id = {round} AND kind = 22"));
    }

    [Fact]
    public async Task A_snapshot_never_reads_the_hole_card_and_shows_the_round_as_it_stands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, lease, player, round) = await PlayingAsync(db);
        await world.DealAsync(lease, round, OneSeat(C(5), C(6), C(10), C(8)), cancellationToken: Ct);
        await world.EndCheckingAsync(lease, round, cancellationToken: Ct);

        var read = await world.Store.ReadTableAsync(Room, Ct);

        Assert.Equal(1_000, read.Stake);
        Assert.Equal(round, read.RoundId);
        Assert.Equal(BlackjackRoundStatus.Playing, read.Status);
        Assert.Equal(C(10).Code, read.DealerUp);
        Assert.Equal(0, read.TurnSeat);
        var mine = Assert.Single(read.Players);
        Assert.Equal(player.Id, mine.PlayerId);
        Assert.Equal([C(5).Code, C(6).Code], Assert.Single(mine.Hands).Cards);
        Assert.Single(read.Seats);
        Assert.True(read.Remaining > TimeSpan.Zero);
    }

    [Fact]
    public async Task What_is_told_is_read_in_order_after_a_number_and_forgotten_when_old()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, player, _) = await PlayingAsync(db);
        await world.Store.PostChatAsync(Room, player.Id, "hello", Ct);

        var rows = await world.Store.ReadToldAsync(Room, 0, 100, Ct);
        Assert.Equal(rows.Select(row => row.Seq).Order(), rows.Select(row => row.Seq));
        Assert.Equal("hello", rows[^1].Told.Words);
        Assert.Empty(await world.Store.ReadToldAsync(Room, rows[^1].Seq, 100, Ct));

        await AdminAsync(db, "UPDATE game.blackjack_event SET at = clock_timestamp() - interval '2 hours'");
        Assert.Equal(rows.Count, await world.Store.ForgetToldAsync(TimeSpan.FromHours(1), Ct));
    }

    /// <summary>A statement as the owner: what a test does to the world, never what the code under test may.</summary>
    private static async Task AdminAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}

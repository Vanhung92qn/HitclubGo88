using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// The reads behind Bau Cua's history, honour board and table seats (BauCuaHistoryStore), on real PostgreSQL as the runtime
/// role: a round's dice never leave before its result phase, voided and live rounds are never listed, a player's settled
/// rounds gate by gate, the top winners of a window and the biggest bettors of a round. Expected amounts are worked out by
/// hand from the classic odds (1/2/3 matching dice -> 2x/3x/4x, stake included), never by the code under test.
/// </summary>
public sealed class BauCuaHistoryStoreTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    // Deer shows twice (back 3x), crab once (back 2x), the other four lose.
    private static readonly Dice DeerDeerCrab = new(Animal.Deer, Animal.Deer, Animal.Crab);

    // Fish shows twice (back 3x), shrimp once (back 2x), the other four lose.
    private static readonly Dice FishFishShrimp = new(Animal.Fish, Animal.Fish, Animal.Shrimp);

    // Shrimp on all three dice (back 4x), the other five lose.
    private static readonly Dice ThreeShrimps = new(Animal.Shrimp, Animal.Shrimp, Animal.Shrimp);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The last results ----

    /// <summary>
    /// 🔴 The game's fairness: a round's dice are in its row from the open, and they leave only once its result phase has
    /// started on the database's clock — not while it is open, not a second before its result while its bets are frozen.
    /// </summary>
    [Fact]
    public async Task A_rounds_dice_are_listed_only_once_its_result_phase_has_started_and_not_a_second_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // Open and betting, its dice in its row since the open: not listed.
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 10_000)));
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));

        // Closed, its result phase a second away on the database's clock (its close time was a second before now): not listed.
        await RevealInAsync(world, round.Id, TimeSpan.FromSeconds(1));
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));

        // Two seconds on, its result phase started a second ago: listed — closed, not yet settled — with what the client shows.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        var listed = Assert.Single(await history.ReadLastResultsAsync(100, Ct));
        Assert.Equal(round.Gn, listed.Gn);
        Assert.Equal(DeerDeerCrab, listed.Dice);
        Assert.Equal(await db.ScalarAsync<DateTime>($"SELECT opens_at FROM game.baucua_round WHERE id = {round.Id}"), listed.OpensAt.UtcDateTime);
        Assert.Equal(BauCuaRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);

        // Settled, it stays; the next round opens and is not listed beside it.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.BettingAsync(lease, ThreeShrimps, Ct);
        Assert.Equal([round.Gn], (await history.ReadLastResultsAsync(100, Ct)).Select(r => r.Gn));
    }

    [Fact]
    public async Task A_voided_round_is_never_listed_nor_a_live_one_past_its_result_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // Round 1: frozen before its close and refunded; then its whole schedule passes. It has no result to show.
        var voided = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(voided.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 10_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));
        await world.ShiftAsync(voided.Id, TimeSpan.FromMinutes(2), Ct);
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));

        // Round 2: still open with its whole schedule passed — nobody closed it (a missed close): live, not listed.
        var missed = await world.BettingAsync(lease, FishFishShrimp, Ct);
        await world.BetAsync(missed.Id, Ct, BauCuaWorld.Request(player, 1, (Fish, 10_000)));
        await world.ShiftAsync(missed.Id, TimeSpan.FromMinutes(2), Ct);
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));

        // A lease taken after its close time freezes it to be refunded, then refunds it: never listed.
        var late = await world.LeaseAsync(cancellationToken: Ct);
        Assert.True(await world.Store.FreezeMissedCloseAsync(late, missed.Id, Ct));
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));
        Assert.True(await world.Store.VoidAsync(late, missed.Id, Ct));
        Assert.Empty(await history.ReadLastResultsAsync(100, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));

        // Round 3, played to its result: the only one listed — the read does find rounds.
        var played = await world.BettingAsync(late, ThreeShrimps, Ct);
        await SettleAsync(world, late, played.Id);
        var listed = Assert.Single(await history.ReadLastResultsAsync(100, Ct));
        Assert.Equal((3L, ThreeShrimps), (listed.Gn, listed.Dice));
    }

    [Fact]
    public async Task The_last_results_are_the_newest_rounds_played_to_their_result_newest_first_as_many_as_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        // An hour ago, to the second: the database keeps microseconds.
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3_600);

        // Game numbers 1 to 6, a minute apart, each with dice of its own; 4 voided; 7 open, its times long passed.
        for (var gn = 1; gn <= 6; gn++)
        {
            await InsertRoundAsync(db, gn, gn == 4 ? Ended.Voided : Ended.Settled, DiceOf(gn), start + TimeSpan.FromMinutes(gn));
        }

        await InsertRoundAsync(db, 7, Ended.Open, DiceOf(7), start + TimeSpan.FromMinutes(7));

        // The newest three played: 6, 5 and — 4 was voided — 3.
        var newest = await history.ReadLastResultsAsync(3, Ct);
        Assert.Equal([6L, 5L, 3L], newest.Select(r => r.Gn));
        Assert.Equal([DiceOf(6), DiceOf(5), DiceOf(3)], newest.Select(r => r.Dice));
        Assert.Equal([start + TimeSpan.FromMinutes(6), start + TimeSpan.FromMinutes(5), start + TimeSpan.FromMinutes(3)], newest.Select(r => r.OpensAt));

        Assert.Equal([6L, 5L, 3L, 2L, 1L], (await history.ReadLastResultsAsync(100, Ct)).Select(r => r.Gn));
        Assert.Equal([6L], (await history.ReadLastResultsAsync(1, Ct)).Select(r => r.Gn));
    }

    // ---- A player's history ----

    [Fact]
    public async Task A_players_history_holds_its_settled_rounds_newest_first_each_gate_with_its_stake_and_what_it_returned()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);

        // Round 1: deer, deer, crab. A stakes Deer 10,000 in two requests — 4,000 beside Gourd 5,000, then 6,000 more (a
        // request ADDS) —; B Crab 2,000.
        var first = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(first.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 4_000), (Gourd, 5_000)), BauCuaWorld.Request(b, 1, (Crab, 2_000)));
        await world.BetAsync(first.Id, Ct, BauCuaWorld.Request(a, 2, (Deer, 6_000)));
        await SettleAsync(world, lease, first.Id);

        // Round 2: three shrimps. A stakes Shrimp 1,000 and Fish 2,000.
        var second = await world.BettingAsync(lease, ThreeShrimps, Ct);
        await world.BetAsync(second.Id, Ct, BauCuaWorld.Request(a, 1, (Shrimp, 1_000), (Fish, 2_000)));
        await SettleAsync(world, lease, second.Id);

        // Round 3: A bets, and the round is not settled — not in its history.
        var third = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(third.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 1_000)));

        var page1 = await history.ReadPlayerHistoryAsync(a.Id, 0, 1, Ct);
        Assert.Equal(2, page1.Total);
        var newest = Assert.Single(page1.Rounds);
        Assert.Equal(second.Gn, newest.Gn);
        Assert.Equal(ThreeShrimps, newest.Dice);
        // Fish lost; Shrimp on all three dice: 1,000 x 4 = 4,000.
        Assert.Equal([new BauCuaGateResult(Fish, 2_000, 0), new BauCuaGateResult(Shrimp, 1_000, 4_000)], newest.Gates);
        Assert.Equal((3_000L, 4_000L, 1_000L), (newest.Stake, newest.Returned, newest.Net));

        var page2 = await history.ReadPlayerHistoryAsync(a.Id, 1, 1, Ct);
        Assert.Equal(2, page2.Total);
        var older = Assert.Single(page2.Rounds);
        Assert.Equal(first.Gn, older.Gn);
        Assert.Equal(DeerDeerCrab, older.Dice);
        // Deer on two dice: 10,000 x 3 = 30,000; Gourd lost. B's Crab is not A's.
        Assert.Equal([new BauCuaGateResult(Deer, 10_000, 30_000), new BauCuaGateResult(Gourd, 5_000, 0)], older.Gates);
        Assert.Equal((15_000L, 30_000L, 15_000L), (older.Stake, older.Returned, older.Net));
        Assert.Equal([20_000L, -5_000L], older.Gates.Select(g => g.Net));
        // When A first bet in the round — its first batch — not when the round opened.
        Assert.Equal(
            await db.ScalarAsync<DateTime>($"SELECT first_bet_at FROM game.baucua_round_player WHERE round_id = {first.Id} AND player_id = {a.Id}"),
            older.FirstBetAt.UtcDateTime);
        Assert.NotEqual(await db.ScalarAsync<DateTime>($"SELECT opens_at FROM game.baucua_round WHERE id = {first.Id}"), older.FirstBetAt.UtcDateTime);

        var past = await history.ReadPlayerHistoryAsync(a.Id, 2, 1, Ct);
        Assert.Equal(2, past.Total);
        Assert.Empty(past.Rounds);

        Assert.Equal([second.Gn, first.Gn], (await history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Rounds.Select(r => r.Gn));
        var other = await history.ReadPlayerHistoryAsync(b.Id, 0, 10, Ct);
        Assert.Equal(1, other.Total);
        // Crab on one die: 2,000 x 2 = 4,000.
        Assert.Equal([new BauCuaGateResult(Crab, 2_000, 4_000)], Assert.Single(other.Rounds).Gates);
    }

    [Fact]
    public async Task A_round_whose_bets_do_not_add_up_to_what_its_settlement_wrote_fails_the_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);

        // Deer, deer, crab. A: Deer 10,000 back 30,000, Gourd 5,000 lost. B: Crab 2,000 back 4,000.
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 10_000), (Gourd, 5_000)), BauCuaWorld.Request(b, 1, (Crab, 2_000)));
        await SettleAsync(world, lease, round.Id);
        var read = Assert.Single((await history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Rounds);
        Assert.Equal((15_000L, 30_000L), (read.Stake, read.Returned));

        // What the settlement wrote, one coin above what the bets give back: the read fails rather than show either.
        await TamperAsync(db, $"UPDATE game.baucua_round_player SET returned = returned + 1 WHERE round_id = {round.Id} AND player_id = {a.Id}");
        var returned = await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct));
        Assert.EndsWith("add up to 15000 staked and 30000 returned, the settlement wrote 15000 and 30001.", returned.Message);
        // B's history is B's own: still read.
        Assert.Equal(1, (await history.ReadPlayerHistoryAsync(b.Id, 0, 10, Ct)).Total);

        // Put back, it reads again; then the lost bet one coin above the position's stake: the stakes do not add up.
        await TamperAsync(db, $"UPDATE game.baucua_round_player SET returned = returned - 1 WHERE round_id = {round.Id} AND player_id = {a.Id}");
        Assert.Equal(1, (await history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct)).Total);
        await TamperAsync(db, $"UPDATE game.baucua_bet SET amount = amount + 1 WHERE round_id = {round.Id} AND player_id = {a.Id} AND gate = {Gourd}");
        var staked = await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadPlayerHistoryAsync(a.Id, 0, 10, Ct));
        Assert.EndsWith("add up to 15001 staked and 30000 returned, the settlement wrote 15000 and 30000.", staked.Message);
    }

    // ---- The top winners ----

    [Fact]
    public async Task The_top_winners_are_the_positive_nets_of_the_rounds_settled_within_the_window_best_first_without_test_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var b = await world.Players.PlayerAsync(1_000_000, Ct);
        var c = await world.Players.PlayerAsync(1_000_000, Ct);
        var d = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);
        await MarkTestAccountAsync(db, tester.Id);

        // Round 1: deer, deer, crab. A Deer 10,000: back 30,000, +20,000. C Crab 50,000: back 100,000, +50,000.
        var first = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(first.Id, Ct, BauCuaWorld.Request(a, 1, (Deer, 10_000)), BauCuaWorld.Request(c, 1, (Crab, 50_000)));
        await SettleAsync(world, lease, first.Id);

        // Round 2: fish, fish, shrimp. A Fish 10,000: back 30,000, +20,000. B Fish 1,000 and Deer 5,000: back 3,000, -3,000.
        // C Deer 1,000: -1,000. D Shrimp 2,000: back 4,000, +2,000. The test account Fish 100,000: +200,000, in nobody's ranking.
        var second = await world.BettingAsync(lease, FishFishShrimp, Ct);
        await world.BetAsync(
            second.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Fish, 10_000)),
            BauCuaWorld.Request(b, 1, (Fish, 1_000), (Deer, 5_000)),
            BauCuaWorld.Request(c, 1, (Deer, 1_000)),
            BauCuaWorld.Request(d, 1, (Shrimp, 2_000)),
            BauCuaWorld.Request(tester, 1, (Fish, 100_000)));
        await SettleAsync(world, lease, second.Id);

        // A window that starts after round 2 opened and before it was settled: round 2 is in it, round 1 is not.
        var secondOpened = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT opens_at FROM game.baucua_round WHERE id = {second.Id}"), TimeSpan.Zero);
        var later = await history.ReadTopWinnersAsync(secondOpened + TimeSpan.FromMilliseconds(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(a.Id, $"name{a.Id}", 20_000L), (d.Id, $"name{d.Id}", 2_000L)], later.Select(w => (w.PlayerId, w.DisplayName, w.Net)));

        // A window that starts between round 1's settlement and round 2's opening: round 1 opened before it — the newest that
        // did — and was settled before it too: not in it.
        var firstSettled = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.baucua_round WHERE id = {first.Id}"), TimeSpan.Zero);
        Assert.True(firstSettled < secondOpened);
        var between = await history.ReadTopWinnersAsync(firstSettled + TimeSpan.FromMilliseconds(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(a.Id, 20_000L), (d.Id, 2_000L)], between.Select(w => (w.PlayerId, w.Net)));

        // Both rounds: C 49,000, A 40,000, D 2,000; B is down 3,000.
        var both = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);
        Assert.Equal([(c.Id, 49_000L), (a.Id, 40_000L), (d.Id, 2_000L)], both.Select(w => (w.PlayerId, w.Net)));
        Assert.Equal([c.Id], (await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 1, Ct)).Select(w => w.PlayerId));

        // A window that ends before round 2 opened: round 1 alone.
        var earlier = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), secondOpened, 10, Ct);
        Assert.Equal([(c.Id, 50_000L), (a.Id, 20_000L)], earlier.Select(w => (w.PlayerId, w.Net)));
    }

    [Fact]
    public async Task A_crowd_pool_is_never_a_top_winner()
    {
        // P7c: a crowd pool (kind 3) bets the house's money — on no list of winners, Bau Cua's included.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(1_000_000, Ct);
        var pool = await world.Players.PlayerAsync(1_000_000, Ct);
        await MarkCrowdAsync(db, pool.Id);

        // Deer, deer, crab: A Crab 10,000: back 20,000, +10,000. The pool Deer 50,000: back 150,000, +100,000 — the best net,
        // on nobody's list.
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Crab, 10_000)), BauCuaWorld.Request(pool, 1, (Deer, 50_000)));
        await SettleAsync(world, lease, round.Id);

        var top = await history.ReadTopWinnersAsync(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), DateTimeOffset.UtcNow + TimeSpan.FromHours(1), 10, Ct);

        Assert.Equal([(a.Id, 10_000L)], top.Select(w => (w.PlayerId, w.Net)));
    }

    // ---- The crowd's names (what CrowdNames splits between the games) ----

    [Fact]
    public async Task The_crowds_names_are_every_kind_3_player_but_the_crowds_pools_and_test_accounts_in_id_order()
    {
        // A pool is of the crowd (kind 3) and holds real money (P7c): CrowdNames does not know it (docs/THIET-KE-BOT-CHUNG.md
        // §2.1), so the caller leaves it out — never a seat, a guest or a racer. Nor a test account, nor a player.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var first = await world.Players.PlayerAsync(0, Ct);
        var tester = await world.Players.PlayerAsync(0, Ct);
        var pool = await world.Players.PlayerAsync(1_000_000, Ct);
        var second = await world.Players.PlayerAsync(0, Ct);
        foreach (var name in new[] { first.Id, tester.Id, pool.Id, second.Id })
        {
            await MarkCrowdAsync(db, name);
        }

        await MarkTestAccountAsync(db, tester.Id);
        await using (var pools = db.Admin.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {pool.Id})"))
        {
            await pools.ExecuteNonQueryAsync(Ct);
        }

        var names = await history.ReadCrowdIdentitiesAsync(Ct);

        Assert.Equal([first.Id, second.Id], names.Select(name => name.Id));
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name.DisplayName)));
        Assert.All(names, name => Assert.Equal(name.Id, name.Identity.Id));
        Assert.DoesNotContain(names, name => name.Id == player.Id);
    }

    // ---- The biggest bettors of a round ----

    [Fact]
    public async Task A_rounds_top_bettors_are_its_players_by_stake_ties_by_id_as_many_as_asked_without_test_accounts_or_the_crowd()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var history = new BauCuaHistoryStore(db.App, BauCuaWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // Ids rise in the order players are made: t1 < t2 < t3 < t4.
        var t1 = await world.Players.PlayerAsync(1_000_000, Ct);
        var t2 = await world.Players.PlayerAsync(1_000_000, Ct);
        var t3 = await world.Players.PlayerAsync(1_000_000, Ct);
        var t4 = await world.Players.PlayerAsync(1_000_000, Ct);
        var z = await world.Players.PlayerAsync(1_000_000, Ct);
        var w = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);
        var pool = await world.Players.PlayerAsync(1_000_000, Ct);
        await MarkTestAccountAsync(db, tester.Id);
        await MarkCrowdAsync(db, pool.Id);
        await using (var pick = db.Admin.CreateCommand($"UPDATE identity.player SET avatar_id = 37 WHERE id = {z.Id}"))
        {
            Assert.Equal(1, await pick.ExecuteNonQueryAsync(Ct));
        }

        // Four players stake 5,000 each, the highest id first (T4 over two gates): tied, they come by id, lowest first —
        // whatever order their rows were written in or are read in (a hash join hands them over in its own order). Z stakes
        // 10,000, then 2,000 more (a request ADDS): 12,000. W 1,000. The test account and the pool stake the most of all,
        // and are not seated.
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(t4, 1, (Deer, 3_000), (Crab, 2_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(t3, 1, (Gourd, 5_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(t2, 1, (Fish, 5_000)));
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(t1, 1, (Shrimp, 5_000)),
            BauCuaWorld.Request(z, 1, (Fish, 10_000)),
            BauCuaWorld.Request(w, 1, (Shrimp, 1_000)),
            BauCuaWorld.Request(tester, 1, (Fish, 50_000)),
            BauCuaWorld.Request(pool, 1, (Deer, 80_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(z, 2, (Fish, 2_000)));

        var top = await history.ReadTopBettorsAsync(round.Id, 10, Ct);
        Assert.Equal(
            [
                (z.Id, $"name{z.Id}", 12_000L),
                (t1.Id, $"name{t1.Id}", 5_000L),
                (t2.Id, $"name{t2.Id}", 5_000L),
                (t3.Id, $"name{t3.Id}", 5_000L),
                (t4.Id, $"name{t4.Id}", 5_000L),
                (w.Id, $"name{w.Id}", 1_000L),
            ],
            top.Select(bettor => (bettor.PlayerId, bettor.DisplayName, bettor.Stake)));
        // Z alone picked a face.
        Assert.Equal([37, null, null, null, null, null], top.Select(bettor => (int?)bettor.AvatarId));
        // As many as asked: the cut falls inside the tie, by id too.
        Assert.Equal([z.Id, t1.Id, t2.Id], (await history.ReadTopBettorsAsync(round.Id, 3, Ct)).Select(bettor => bettor.PlayerId));
        Assert.Equal([z.Id], (await history.ReadTopBettorsAsync(round.Id, 1, Ct)).Select(bettor => bettor.PlayerId));

        // The next round's bettors are its own: W alone. The last round keeps its six.
        await SettleAsync(world, lease, round.Id);
        var next = await world.BettingAsync(lease, ThreeShrimps, Ct);
        await world.BetAsync(next.Id, Ct, BauCuaWorld.Request(w, 1, (Shrimp, 7_000)));
        Assert.Equal([(w.Id, 7_000L)], (await history.ReadTopBettorsAsync(next.Id, 10, Ct)).Select(bettor => (bettor.PlayerId, bettor.Stake)));
        Assert.Equal([z.Id, t1.Id, t2.Id, t3.Id, t4.Id, w.Id], (await history.ReadTopBettorsAsync(round.Id, 10, Ct)).Select(bettor => bettor.PlayerId));
    }

    // ---- Helpers ----

    /// <summary>Dice of their own for game number <paramref name="gn"/>.</summary>
    private static Dice DiceOf(long gn) => new((Animal)(gn % 6), (Animal)((gn + 1) % 6), (Animal)((gn + 3) % 6));

    /// <summary>
    /// Moves every instant of the round (BauCuaWorld.ShiftAsync) so that its result phase starts <paramref name="fromNow"/>
    /// from now on the database's clock: how far it is now is read there first.
    /// </summary>
    private static async Task RevealInAsync(BauCuaWorld world, long roundId, TimeSpan fromNow)
    {
        var untilReveal = await world.Db.ScalarAsync<TimeSpan>($"SELECT reveals_at - clock_timestamp() FROM game.baucua_round WHERE id = {roundId}");
        await world.ShiftAsync(roundId, untilReveal - fromNow, Ct);
    }

    /// <summary>Closes the betting round, then settles it once its result has shown; its end then passes, so the next opens.</summary>
    private static async Task SettleAsync(BauCuaWorld world, BauCuaLease lease, long roundId)
    {
        // On BauCuaWorld.Schedule: 2 s into betting + 22 s is past the close (21 s), + 10 s past the settlement (31 s), + 10 s
        // past the end (33 s).
        await PassAsync(world.Db, TimeSpan.FromSeconds(22));
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        await PassAsync(world.Db, TimeSpan.FromSeconds(10));
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
        await PassAsync(world.Db, TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Time passes for EVERY round — all its instants, settled_at included, move <paramref name="span"/> into the past, and the
    /// lease's stamp with them — as the owner with the triggers off: the rounds keep the order the real ones have (the next
    /// opens after the last was settled), which the top winners' read relies on. (BauCuaWorld.ShiftAsync moves one round.)
    /// </summary>
    private static async Task PassAsync(TestDatabase db, TimeSpan span)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        string[] statements =
        [
            """
            UPDATE game.baucua_round
               SET opens_at = opens_at - $1, betting_at = betting_at - $1, closes_at = closes_at - $1, reveals_at = reveals_at - $1,
                   settles_at = settles_at - $1, ends_at = ends_at - $1, closed_at = closed_at - $1, settled_at = settled_at - $1,
                   voided_at = voided_at - $1
            """,
            $"UPDATE game.lease SET acquired_at = acquired_at - $1 WHERE game_id = {BauCuaWorld.GameId}",
        ];
        foreach (var statement in statements)
        {
            await using var update = new NpgsqlCommand(statement, connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = span });
            await update.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A change to one row the runtime role could never make: as the owner, with the triggers off.</summary>
    private static async Task TamperAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var change = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A test account is one of the harness's: its name says so (V011's check).</summary>
    private static async Task MarkTestAccountAsync(TestDatabase db, long playerId)
    {
        await using var mark = db.Admin.CreateCommand(
            $"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {playerId}");
        Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>One of the crowd (kind 3, P7c).</summary>
    private static async Task MarkCrowdAsync(TestDatabase db, long playerId)
    {
        await using var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {playerId}");
        Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
    }

    private enum Ended
    {
        Open,
        Settled,
        Voided,
    }

    /// <summary>
    /// A round of 2012 written whole by the owner — its schedule BauCuaWorld.Schedule's from <paramref name="opensAt"/>, as V021's checks
    /// require, and BauCuaWorld.Cells, as V640's do.
    /// </summary>
    private static async Task InsertRoundAsync(TestDatabase db, long gn, Ended ended, Dice dice, DateTimeOffset opensAt)
    {
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO game.baucua_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           closed_at, settled_at, voided_at, die1, die2, die3, reel1, reel2, reel3, reel4)
            SELECT 2012, $1, $2, 1000, t, t + interval '1 s', t + interval '21 s', t + interval '23 s', t + interval '31 s', t + interval '33 s',
                   CASE WHEN $2 = 1 THEN NULL ELSE t + interval '21 s' END,
                   CASE WHEN $2 = 3 THEN t + interval '31 s' END,
                   CASE WHEN $2 = 4 THEN t + interval '22 s' END,
                   $4, $5, $6, $7, $8, $9, $10
              FROM (SELECT $3::timestamptz AS t) AS v
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = ended switch { Ended.Open => (short)1, Ended.Settled => (short)3, _ => (short)4 } });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = opensAt.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)dice.First });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)dice.Second });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)dice.Third });
        foreach (var cell in BauCuaWorld.Cells.Animals)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)cell });
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}

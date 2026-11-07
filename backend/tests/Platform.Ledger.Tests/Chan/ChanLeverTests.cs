using System.Globalization;
using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Chắn's levers on a real PostgreSQL (docs/THIET-KE-CHAN.md §15, step 11.2): chosen at the flip in the flip's own transaction, written
/// once (<c>game.chan_steer</c>), an order applied once, nothing while the lab is open; a steered round replays to what was played (the host
/// reads it back, the reconciliation settles it again from its cards).
/// </summary>
public sealed class ChanLeverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_heaven_win_order_waits_while_the_lab_is_open_then_deals_its_player_twenty_winning_cards_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var world = await ChanWorld.CreateAsync(db, Ct);
        var labClosed = false;
        var store = Levered(db, () => labClosed, 408_21);
        var (owner, other, table, first) = await ChanRounds.StartedAsync(world, 2, 1_000, new CryptoRandomSource());
        var order = await OrderAsync(db, other.Id, ChanOrderKind.HeavenWin);

        // The lab open: the flip deals the deck drawn at the start; the order waits.
        await FlipAsync(store, table, owner, other, first);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.chan_steer WHERE round_id = {first}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.chan_hand_order WHERE id = {order} AND status = 1"));
        Assert.True(await store.VoidAsync(first, Ct));

        // The lab closed: the next flip applies it — once, with the steer of that round.
        labClosed = true;
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        var (answer, second) = await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct);
        Assert.True(answer.Done, $"start: {answer}");
        await FlipAsync(store, table, owner, other, second!.Value);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.chan_steer WHERE round_id = {second} AND lever = {(short)ChanLever.HeavenWin} AND order_id = {order} AND target_player = {other.Id}"));
        Assert.Equal(second.Value, await db.ScalarAsync<long>($"SELECT round_id FROM game.chan_hand_order WHERE id = {order} AND status = 2"));

        var live = (await store.ReadTableAsync(table, Ct))!.Round!;
        var place = live.PlaceOf(other.Id);
        Assert.Equal(ChanLever.HeavenWin, live.Steer!.Lever);
        Assert.Equal(place, live.Round.Dealer);
        Assert.True(HandShape.IsWin(LaidPairs.None, live.Round.Seats[place].Hand.Select(card => card.Face)));

        // It wins as dealt, calls, is paid; the round played again from its steer settles the same (the reconciliation is clean).
        var winner = await PlayOutAsync(world, store, table, second.Value, new Seeded(new Random(408_22)));
        Assert.Equal(place, winner);
        Assert.Empty(Chan(await compaction.Reconciler().RunAsync(Ct)));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.chan_steer"));
    }

    [Fact]
    public async Task At_one_hundred_percent_the_auto_lose_feeds_the_bot_and_starves_the_person_and_the_rounds_reconcile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var world = await ChanWorld.CreateAsync(db, Ct);
        var store = Levered(db, () => true, 408_23);
        var group = await world.GroupAsync(2, WinRule.Free, 2, 1_000, Ct);
        var (person, table) = await world.SeatedAsync(group.Id, ChanRounds.Funds, Ct);
        var (bot, _) = await world.SeatedAsync(group.Id, ChanRounds.Funds, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        await ExecuteAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (408, true, 100, 'admin:tester')");

        var brain = new Seeded(new Random(408_24));
        var shuffle = new Seeded(new Random(408_25));
        int personWins = 0, botWins = 0, rounds = 6;
        for (var round = 0; round < rounds; round++)
        {
            var read = (await store.ReadTableAsync(table, Ct))!;
            var starter = read.Owner!.PlayerId;
            var waiting = read.Seats.Single(seat => seat.PlayerId != starter).PlayerId;
            Assert.True((await world.Store.ReadyAsync(waiting, Ct)).Done);
            var (answer, roundId) = await world.Store.StartAsync(table, starter, shuffle, Ct);
            Assert.True(answer.Done, $"start {round}: {answer}");
            var winner = await PlayOutAsync(world, store, table, roundId!.Value, brain);

            var steered = (await store.ReadTableAsync(table, Ct))!.Round!;
            Assert.Equal(steered.Id, roundId);
            Assert.Equal(ChanLever.AutoLose, steered.Steer!.Lever);
            Assert.Equal(new[] { steered.PlaceOf(bot.Id) }, steered.Steer.Policy.Fed);
            Assert.Equal(new[] { steered.PlaceOf(person.Id) }, steered.Steer.Policy.Starved);
            personWins += winner == steered.PlaceOf(person.Id) ? 1 : 0;
            botWins += winner == steered.PlaceOf(bot.Id) ? 1 : 0;
            await world.ShiftAsync(roundId.Value, TimeSpan.FromMilliseconds(ChanClock.Results), Ct);
        }

        Assert.True(botWins >= rounds - 2 && personWins <= 1, $"the bot won {botWins}, the person {personWins} of {rounds}");
        Assert.Empty(Chan(await compaction.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task The_bias_deals_the_test_account_the_stronger_hand_and_win_early_and_never_win_set_their_policies()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ChanWorld.CreateAsync(db, Ct);
        var store = Levered(db, () => true, 408_26);
        await ExecuteAsync(db, "UPDATE game.chan_settings SET bias_percent = 100, updated_by = 'admin:tester' WHERE game_id = 408");
        var strongerTimes = 0;
        for (var round = 0; round < 4; round++)
        {
            var (owner, other, table, roundId) = await ChanRounds.StartedAsync(world, 2, 1_000, new CryptoRandomSource());
            await ExecuteAsync(db, $"UPDATE identity.player SET label = 6 WHERE id = {other.Id}");
            await FlipAsync(store, table, owner, other, roundId);
            var live = (await store.ReadTableAsync(table, Ct))!.Round!;
            Assert.Equal(ChanLever.Bias, live.Steer!.Lever);
            Assert.True(live.Steer.Policy.IsNone);
            var test = DealSteering.Strength(live.Round.Seats[live.PlaceOf(other.Id)].Hand);
            var plain = DealSteering.Strength(live.Round.Seats[live.PlaceOf(owner.Id)].Hand);
            strongerTimes += test > plain ? 1 : 0;
        }

        Assert.True(strongerTimes >= 3, $"the test account held the stronger hand {strongerTimes} times of 4");

        // The orders win over the bias: win early feeds its player and starves the other; never win starves its player.
        var (a, b, early, earlyRound) = await ChanRounds.StartedAsync(world, 2, 2_000, new CryptoRandomSource());
        var earlyOrder = await OrderAsync(db, a.Id, ChanOrderKind.WinEarly);
        await FlipAsync(store, early, a, b, earlyRound);
        var fed = (await store.ReadTableAsync(early, Ct))!.Round!;
        Assert.Equal((ChanLever.WinEarly, earlyOrder), (fed.Steer!.Lever, fed.Steer.OrderId!.Value));
        Assert.Equal(new[] { fed.PlaceOf(a.Id) }, fed.Steer.Policy.Fed);
        Assert.Equal(new[] { fed.PlaceOf(b.Id) }, fed.Steer.Policy.Starved);

        var (c, d, never, neverRound) = await ChanRounds.StartedAsync(world, 2, 5_000, new CryptoRandomSource());
        await OrderAsync(db, d.Id, ChanOrderKind.NeverWin);
        await FlipAsync(store, never, c, d, neverRound);
        var starved = (await store.ReadTableAsync(never, Ct))!.Round!;
        Assert.Equal(ChanLever.NeverWin, starved.Steer!.Lever);
        Assert.Empty(starved.Steer.Policy.Fed);
        Assert.Equal(new[] { starved.PlaceOf(d.Id) }, starved.Steer.Policy.Starved);

        // A steer is written once, its deck every card once, its seats the round's (the database says so too).
        var (_, _, _, bare) = await ChanRounds.StartedAsync(world, 2, 1_000, new CryptoRandomSource());
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => ExecuteAsync(db,
            $"INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) SELECT {neverRound}, 1, deck, '{{}}', '{{}}' FROM game.chan_round WHERE id = {neverRound}"));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => ExecuteAsync(db,
            $"INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) VALUES ({bare}, 1, array_fill(0::smallint, ARRAY[100]), '{{}}', '{{}}')"));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => ExecuteAsync(db,
            $"INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) SELECT {bare}, 5, deck, '{{0}}', '{{2}}' FROM game.chan_round WHERE id = {bare}"));
        await ExecuteAsync(db, $"INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) SELECT {bare}, 5, deck, '{{0}}', '{{1}}' FROM game.chan_round WHERE id = {bare}");
        Assert.Equal(earlyRound, await db.ScalarAsync<long>($"SELECT round_id FROM game.chan_hand_order WHERE id = {earlyOrder}"));
    }

    internal static ChanRoundStore Levered(TestDatabase db, Func<bool> labClosed, int seed) =>
        new(db.App, db.Ledger, ChanWorld.GameId) { LeversOn = labClosed, Random = new Seeded(new Random(seed)) };

    private static async Task<long> OrderAsync(TestDatabase db, long playerId, ChanOrderKind kind) =>
        await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture,
            $"INSERT INTO game.chan_hand_order (game_id, player_id, kind, created_by) VALUES (408, {playerId}, {(short)kind}, 'admin:tester') RETURNING id"));

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    // The drawer (whoever it is) picks the first group as the stock and the second as the dealer's: the flip.
    internal static async Task FlipAsync(ChanRoundStore store, long table, TestPlayer owner, TestPlayer other, long roundId)
    {
        var round = (await store.ReadTableAsync(table, Ct))!.Round!;
        Assert.Equal(roundId, round.Id);
        var drawer = round.PlayerIds[round.Round.Setup.Drawer];
        Assert.Contains(drawer, new[] { owner.Id, other.Id });
        Assert.Equal(ChanMoveOutcome.Applied, (await store.MoveAsync(table, drawer, Guid.NewGuid().ToString("N"), new Move.ChooseStock(1), Ct)).Outcome);
        Assert.Equal(ChanMoveOutcome.Applied, (await store.MoveAsync(table, drawer, Guid.NewGuid().ToString("N"), new Move.ChooseFlip(2), Ct)).Outcome);
    }

    // Every seat played by the Mốc brain from its own sight, the clock let run when nobody can move; the round settled. Its winner, if any.
    internal static async Task<int?> PlayOutAsync(ChanWorld world, ChanRoundStore store, long table, long roundId, IRandomSource brain)
    {
        for (var guard = 0; ; guard++)
        {
            Assert.True(guard < 3_000, "the round never ends");
            var live = (await store.ReadTableAsync(table, Ct))!.Round!;
            Assert.Equal(roundId, live.Id);
            if (live.Round.Stage == Stage.Ended)
            {
                Assert.True(await store.SettleAsync(roundId, Ct));
                return live.Round.Winner;
            }

            var moved = false;
            foreach (var awaited in live.Round.Awaited)
            {
                if (ChanBrain.Decide(SeatSight.Of(live.Round, awaited.Seat), brain) is { } move)
                {
                    await store.MoveAsync(table, live.PlayerIds[awaited.Seat], Guid.NewGuid().ToString("N"), move, Ct);
                    moved = true;
                    break;
                }
            }

            if (!moved)
            {
                await world.ShiftAsync(roundId, TimeSpan.FromSeconds(13), Ct);
                await store.TickAsync(roundId, Ct);
            }
        }
    }

    private static List<ReconciliationCheck> Chan(ReconciliationReport report) =>
        [.. report.Violations.Select(violation => violation.Check).Where(check => check.ToString().StartsWith("Chan", StringComparison.Ordinal))];

    internal sealed class Seeded(Random random) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}

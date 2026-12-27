using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;
using Games.Slots.Witcher;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The cc30 slot family's money path (docs/HOP-DONG-SLOT-CC30.md §5, §7) on real PostgreSQL, through the Witcher: a paid spin is
/// one balanced transaction that seeds and feeds the pool; later steps move money only when they pay, each one version of the
/// session, each command once; a pop pays all its pool and brings it back to its seed; a session killed anywhere applies nothing,
/// and the same command applies it once.
/// </summary>
public sealed class Cc30SlotSessionStoreTests(PostgresFixture fixture)
{
    // "50": a coin of 5,000, 20 coins a spin.
    private const string Fifty = "50";
    private const long Bet = 100_000;
    private const long Funds = 10_000_000;

    /// <summary>
    /// The seed of the Witcher's ONE pool: 10,000 coins of bet level 1, which every bet level plays for (WitcherGame.PoolLevel;
    /// V960 and V961). What a spin of 100,000 feeds it is 1 % of its own bet, as TDATA trialJpl rises 1,000 a spin.
    /// </summary>
    private const long Seed = 500_000;

    private const long Share = 1_000;

    /// <summary>The one pool's bet level: a session of any level moves it.</summary>
    private const int Pool = WitcherGame.PoolLevel;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_paid_spin_is_one_balanced_transaction_that_seeds_and_feeds_the_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseAsync(Ct);

        await world.OrderAsync(player, WitcherOrders.Nothing, null);
        var first = await world.SpinAsync(player, Fifty, Ct);

        Assert.Equal((1, PlayCommand.NormalSpin, true, 0L, 0L), (first.Version, first.Command, first.Finished, first.Paid, first.SessionWon));
        Assert.Equal(Funds - Bet, await world.BalanceAsync(player.Main, Ct));

        // Its first spin brings the pool to its seed, the house paying; the spin's share goes on top.
        Assert.Equal(Seed + Share, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        Assert.Equal(house + Bet - Share - Seed, await world.HouseAsync(Ct));
        Assert.Equal(
            $"1:{Share}:0:{Seed}:0:0",
            await db.ScalarAsync<string>($"SELECT command || ':' || contribution || ':' || won || ':' || top_up || ':' || jackpot_won || ':' || boost FROM game.cc30_slot_step WHERE session_id = {first.SessionId}"));
        // Finished at once, version 1, laid by the operator's order (2).
        Assert.Equal("2:1:2", await db.ScalarAsync<string>($"SELECT status || ':' || version || ':' || outcome_from FROM game.cc30_slot_session WHERE id = {first.SessionId}"));

        // The next spin only feeds it.
        await world.OrderAsync(player, WitcherOrders.Nothing, null);
        var second = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(Seed + (2 * Share), await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        Assert.Equal(house + (2 * Bet) - (2 * Share) - Seed, await world.HouseAsync(Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT top_up FROM game.cc30_slot_step WHERE session_id = {second.SessionId}"));
        Assert.Equal(2L, await world.AssertBooksBalanceAsync());
        Assert.Equal(1L, await world.TransactionsAsync(first.SessionId));
    }

    /// <summary>
    /// 🔴 Every bet level plays for the SAME pool. The family keeps a pool at each bet level; this version keeps one, because its
    /// client reads one key (WitcherGame.PoolLevel, V961). A spin at each of the five levels feeds that one pool 1 % of what IT
    /// staked - never a share of the level the pool belongs to - and the pool is seeded once, by the first spin of any level.
    /// Each session writes down which pool it played for, so the reconciliation reads the right one.
    /// </summary>
    [Fact]
    public async Task Every_bet_level_feeds_the_one_pool_and_says_so_in_its_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid}"));
        var holds = Seed;
        foreach (var bet in WitcherGame.Ladder.All)
        {
            await world.OrderAsync(player, WitcherOrders.Nothing, null);
            await world.SpinAsync(player, bet.Id, Ct);
            holds += bet.TotalBet / 100;
            Assert.Equal(holds, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        }

        Assert.Equal(
            "1:1,2:1,3:1,4:1,5:1",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || pool_level, ',' ORDER BY bet_level) FROM game.cc30_slot_session WHERE game_id = {WitcherGame.Gid}"));
        Assert.Equal(5L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_paid_spin_sent_again_is_answered_from_its_step_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(player, Fifty, Ct);

        var first = (await world.Store.SpinAsync(order, Ct)).Played!;
        var balance = await world.BalanceAsync(player.Main, Ct);
        var again = (await world.Store.SpinAsync(order, Ct)).Played!;
        // The same command from another socket, which took its own session id: still the first one's step.
        var elsewhere = (await world.Store.SpinAsync(order with { SessionId = await world.Store.NextSessionIdAsync(Ct), PublicId = Guid.NewGuid() }, Ct)).Played!;

        foreach (var answer in new[] { again, elsewhere })
        {
            Assert.Equal((first.SessionId, first.PublicId, first.Version, first.Paid, first.Finished), (answer.SessionId, answer.PublicId, answer.Version, answer.Paid, answer.Finished));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(first.Shown), JsonNode.Parse(answer.Shown)));
        }

        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await world.AssertBooksBalanceAsync());
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
    }

    [Fact]
    public async Task A_paid_spin_sent_again_on_another_socket_while_the_first_holds_the_wallet_is_answered_from_its_step()
    {
        // A client back on a new socket sends its ng again while the first attempt is still on its way: the seat there gives it a
        // session id of its own, its look before the transaction finds no step, and it queues behind the first on the wallet. The first
        // opens a session (three Scatters, the free game waits): the second must be answered from that step — not refused because a
        // session waits, for a spin that took the player's money.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var first = await world.SpinOrderAsync(player, Fifty, Ct);
        var again = first with { SessionId = await world.Store.NextSessionIdAsync(Ct), PublicId = Guid.NewGuid() };

        // The wallet held as another transaction of the player holds it: both attempts look, find nothing and queue on its lock.
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT 1 FROM ledger.account WHERE id = {player.Main.Value} FOR UPDATE", holder, holding))
        {
            await hold.ExecuteScalarAsync(Ct);
        }

        var one = Task.Run(() => world.Store.SpinAsync(first, Ct), Ct);
        var two = Task.Run(() => world.Store.SpinAsync(again, Ct), Ct);
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (await db.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < 2)
        {
            Assert.True(DateTime.UtcNow < until, "the two attempts never queued on the wallet");
            await Task.Delay(50, Ct);
        }

        await holding.CommitAsync(Ct);
        var results = await Task.WhenAll(one, two).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.All(results, result => Assert.Null(result.Refusal));
        var played = results.Select(result => result.Played!).ToList();
        Assert.Equal(played[0].PublicId, played[1].PublicId);
        Assert.Equal((1, false), (played[1].Version, played[1].Finished));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE player_id = {player.Id}"));
        Assert.Equal(Funds - Bet + played[0].Paid, await world.BalanceAsync(player.Main, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_paid_spin_while_a_session_waits_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var opened = await world.SpinAsync(player, Fifty, Ct);
        Assert.False(opened.Finished);
        var balance = await world.BalanceAsync(player.Main, Ct);

        var refused = await world.Store.SpinAsync(await world.SpinOrderAsync(player, Fifty, Ct), Ct);
        Assert.Equal(Cc30SlotRefusal.SessionOpen, refused.Refusal);
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.Equal(1L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_refused_paid_spin_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var poor = await world.Players.PlayerAsync(Bet - 1, Ct);

        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, "51", Ct), Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, "60", Ct), Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync((await world.SpinOrderAsync(player, Fifty, Ct)) with { CommandId = "" }, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InsufficientFunds, (await world.Store.SpinAsync(await world.SpinOrderAsync(poor, Fifty, Ct), Ct)).Refusal);

        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(WitcherGame.Gid, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal(Cc30SlotRefusal.GameClosed, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, Fifty, Ct), Ct)).Refusal);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(WitcherGame.Gid, open: true, "the tests", "open for the tests", Ct));

        await world.Players.RevokeAsync(player.LoginId, Ct);
        Assert.Equal(Cc30SlotRefusal.SessionEnded, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, Fifty, Ct), Ct)).Refusal);

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Bet - 1, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.Equal(0L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task The_jackpot_pops_on_the_paid_spin_itself_and_brings_the_pool_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseAsync(Ct);

        // One spin first, so the pool holds its seed and one share before the pop.
        await world.OrderAsync(player, WitcherOrders.Nothing, null);
        await world.SpinAsync(player, Fifty, Ct);

        await world.OrderAsync(player, WitcherOrders.Jackpot, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Fifty, Ct);

        Assert.True(spin.Finished);
        Assert.Equal(JackpotTier.Grand, spin.JackpotTier);
        Assert.Equal(Seed + (2 * Share), spin.JackpotWon);               // its seed, both spins' shares, its own among them
        Assert.Equal(0, spin.Boost);                                     // the Witcher's pop has nothing on top
        Assert.Equal(spin.Won + spin.JackpotWon, spin.SessionWon);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND status = 2 AND applied_session_id = {spin.SessionId}"));

        // The pool goes back to its seed, the house filling it.
        Assert.Equal(Seed, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        Assert.Equal(Funds - (2 * Bet) + spin.SessionWon, await world.BalanceAsync(player.Main, Ct));
        // Two spins in, two shares out, the seed paid twice (once to fill the pool, once to fill it again after the pop) and the
        // ways of the popping spin paid: what the pool held when it popped came from the house's first filling and those shares.
        Assert.Equal(house + (2 * Bet) - (2 * Share) - (2 * Seed) - spin.Won, await world.HouseAsync(Ct));
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());
        Assert.Equal(1L, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(2L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task Each_free_spin_pays_as_it_lands_and_the_free_game_is_eight_steps()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        var steps = await world.PlayOutAsync(player, option: 0, Ct);

        Assert.Equal(WitcherSpin.FreeSpins, steps.Count);
        Assert.All(steps, step => Assert.Equal(PlayCommand.FreeSpin, step.Command));
        Assert.All(steps, step => Assert.Null(step.JackpotTier));        // a free spin never pops
        Assert.True(steps[^1].Finished);
        var paid = steps.Sum(step => step.Paid);
        Assert.Equal(spin.Paid + paid, steps[^1].SessionWon);
        Assert.Equal(Funds - Bet + spin.Paid + paid, await world.BalanceAsync(player.Main, Ct));

        // Only the steps that paid moved money: the paid spin's own transaction, plus one for each paying free spin.
        Assert.Equal(1 + steps.Count(step => step.Paid > 0), await world.TransactionsAsync(spin.SessionId));
        Assert.Equal([.. Enumerable.Range(1, steps.Count + 1)], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // The pool is fed by the paid spin alone: a free spin is not a bet.
        Assert.Equal(Seed + Share, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_step_out_of_turn_or_without_a_session_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.NormalSpin, 0, Ct)).Refusal);

        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);
        Assert.NotNull((await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Played);
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_step_sent_again_is_answered_from_its_step_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);

        var free = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, free)).Played!;
        var balance = await world.BalanceAsync(player.Main, Ct);
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var again = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, free)).Played!;

        Assert.Equal((first.Version, first.Paid, first.SessionWon), (again.Version, again.Paid, again.SessionWon));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(first.Shown), JsonNode.Parse(again.Shown)));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // A command id used once is never another command's: the free spin's id sent as a pick is refused.
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct, free)).Refusal);
    }

    [Fact]
    public async Task Twenty_free_spins_at_once_play_one_step_each_and_one_spin_sent_twenty_times_plays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct))));
        var played = results.Where(result => result.Played is not null).Select(result => result.Played!).OrderBy(step => step.Version).ToList();
        Assert.All(results.Where(result => result.Played is null), result => Assert.Contains(result.Refusal, new Cc30SlotRefusal?[] { Cc30SlotRefusal.NoSession, Cc30SlotRefusal.Busy }));
        Assert.Equal([.. Enumerable.Range(2, played.Count)], played.Select(step => step.Version));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal([.. Enumerable.Range(1, versions.Length)], versions);
        Assert.Equal(1 + played.Count, versions.Length);
        Assert.InRange(played.Count, 1, WitcherSpin.FreeSpins);
        Assert.Equal(spin.Paid + played.Sum(step => step.Paid), await db.ScalarAsync<long>($"SELECT won FROM game.cc30_slot_session WHERE id = {spin.SessionId}"));

        // One command sent twenty times at once: one step, twenty times the same answer.
        var other = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(other, WitcherOrders.FreeGame, null);
        var second = await world.SpinAsync(other, Fifty, Ct);
        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(other, PlayCommand.FreeSpin, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(2, result.Played!.Version));
        Assert.Equal([1, 2], (await world.VersionsAsync(second.SessionId)).AsEnumerable());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Two_pops_of_the_pool_pay_one_after_the_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(first, WitcherOrders.Jackpot, JackpotTier.Grand);
        await world.OrderAsync(second, WitcherOrders.Jackpot, JackpotTier.Grand);

        // Both pop at once: whichever lands first takes the pool as it stands, the other the seed it was brought back to, plus
        // its own share.
        var played = await Task.WhenAll(
            Task.Run(() => world.SpinAsync(first, Fifty, Ct), Ct),
            Task.Run(() => world.SpinAsync(second, Fifty, Ct), Ct));
        var pops = played.Select(step => step.JackpotWon).Order().ToArray();

        Assert.Equal([Seed + Share, Seed + Share], pops);
        Assert.Equal(Seed, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        Assert.Equal(2L, await world.AssertBooksBalanceAsync());
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paid_spin_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // The spin that pops: the bet in, the pool out and its seed back, all in the one transaction being killed.
        await world.OrderAsync(player, WitcherOrders.Jackpot, JackpotTier.Grand);
        var order = await world.SpinOrderAsync(player, Fifty, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        // The killed attempt applied nothing; the store asks again with the same key (an outcome not known, or the database out
        // of reach), so the call may come back played. Either way the command is applied once, by this call or the next.
        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.SpinAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
            Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step"));
        }

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        var played = (first ?? await world.Store.SpinAsync(order, Ct)).Played!;
        var again = (await world.Store.SpinAsync(order, Ct)).Played!;
        Assert.Equal(played.SessionId, again.SessionId);
        Assert.Equal(Seed + Share, played.JackpotWon);
        Assert.Equal(Seed, await world.PoolAsync(Pool, JackpotTier.Grand, Ct));
        Assert.Equal(Funds - Bet + played.Paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.Equal(1L, await world.AssertBooksBalanceAsync());
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_step_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // A draw that lays the same paying symbol on every cell, so the free spin being killed certainly pays: a free spin that
        // paid nothing would open no transaction, and the fault would never fire.
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, new EveryDrawTheSame(7));
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, WitcherOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);

        var order = new Cc30StepOrder(WitcherGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.FreeSpin, 0);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.AdvanceAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(1, (await world.Store.OpenSessionOfAsync(player.Id, WitcherGame.Gid, Ct))!.Version);
        }

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        var won = (first ?? await world.Store.AdvanceAsync(order, Ct)).Played!;
        Assert.Equal(won.Version, (await world.Store.AdvanceAsync(order, Ct)).Played!.Version);
        Assert.Equal(2, won.Version);
        Assert.True(won.Paid > 0, "The free spin of this draw pays.");
        Assert.False(won.Finished);
        Assert.Equal(balance + won.Paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(spin.SessionId));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task An_auto_lose_draws_spins_that_pay_and_open_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.AutoLoseAsync(10_000);

        for (var spin = 0; spin < 10; spin++)
        {
            var played = await world.SpinAsync(player, Fifty, Ct);
            Assert.Equal((0L, true), (played.Paid, played.Finished));
        }

        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session WHERE outcome_from = 3"));
        Assert.Equal(Funds - (10 * Bet), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_order_the_version_cannot_lay_waits_and_never_touches_a_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // The Witcher's free game names no jackpot (WitcherGame.Fits): the order fits no bet, so it waits and the spin is drawn.
        await world.OrderAsync(player, WitcherOrders.FreeGame, JackpotTier.Grand);
        var drawn = await world.SpinAsync(player, Fifty, Ct);

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND status = 1"));
        Assert.Equal((short)1, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {drawn.SessionId}"));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>
    /// 🔴 A free spin asked for by a session that owes a RESPIN plays the respin, and the step is written as the respin it is. That
    /// is what a client that comes back to an open session asks for: it reads the board off the join and, with free spins left,
    /// enters the free game and asks fg even where the board owes a respin first (K/T578/MainGameWriter9831.js:12-85 branches into
    /// makeScriptEnterFree on subState 82; only a board with no free spins left takes makeScriptRespinGame and its rg). Refused, the
    /// session stayed open and the client asked twice a second for ever (e2e/genb-ngokhong-flow.mjs, step 6b).
    /// </summary>
    [Fact]
    public async Task A_free_spin_asked_of_a_session_that_owes_a_respin_plays_the_respin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: NgoKhongGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // The ordered jackpot's free game kills all six Yêu Vương, and every blow that kills one destroys its cell, so the board
        // owes a respin (NgoKhongSpin.Cascades). "10" is the cheapest rung: a spin of 1,000.
        await world.OrderAsync(player, NgoKhongOrders.Jackpot, JackpotTier.Grand);
        var spun = await world.SpinAsync(player, "10", Ct);
        var open = await world.Store.OpenSessionOfAsync(player.Id, NgoKhongGame.Gid, Ct);
        while (open is { Next: not PlayCommand.Respin })
        {
            Assert.NotNull((await world.StepAsync(player, open.Next, 0, Ct)).Played);
            open = await world.Store.OpenSessionOfAsync(player.Id, NgoKhongGame.Gid, Ct);
        }

        Assert.NotNull(open);
        var owed = open.Version;
        var commandId = Cc30SlotWorld.NewCommandId();
        var played = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, commandId)).Played;

        Assert.NotNull(played);
        Assert.Equal((spun.SessionId, owed + 1, PlayCommand.Respin), (played.SessionId, played.Version, played.Command));
        Assert.Equal((short)PlayCommand.Respin, await db.ScalarAsync<short>(
            $"SELECT command FROM game.cc30_slot_step WHERE session_id = {played.SessionId} AND version = {played.Version}"));

        // And the same request sent again - a socket back from a drop resends it - is answered with the step it played, not refused.
        var again = await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, commandId);
        Assert.Equal(played.Version, again.Played?.Version);
        Assert.Null(again.Refusal);

        // The session is playable to its end from there, and its books balance.
        await world.PlayOutAsync(player, 0, Ct);
        Assert.Null(await world.Store.OpenSessionOfAsync(player.Id, NgoKhongGame.Gid, Ct));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>Every draw the same, clamped below the bound asked for: a test double, never money's.</summary>
    private sealed class EveryDrawTheSame(int draw) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => Math.Min(draw, exclusiveMax - 1);
    }
}

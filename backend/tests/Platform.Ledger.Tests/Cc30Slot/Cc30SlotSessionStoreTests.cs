using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The cc30 slot family's money path (docs/THIET-KE-SLOT-CC30.md §5, §7) on real PostgreSQL, through Na Tra: a paid spin is one
/// balanced transaction that seeds and feeds the pools; later steps move money only when they pay, each one version of the
/// session, each command once; a pop pays all its pool and brings it back to its seed; a session killed anywhere applies
/// nothing, and the same command applies it once.
/// </summary>
public sealed class Cc30SlotSessionStoreTests(PostgresFixture fixture)
{
    // "55": a coin of 2,500, 88 coins a spin.
    private const string FiftyFive = "55";
    private const long Bet = 220_000;
    private const long Funds = 10_000_000;

    // The seeds of bet level 5 and what a spin of 220,000 feeds them (V280; TDATA trialJpl).
    private static readonly long[] Seeds = [500_000, 5_000_000, 50_000_000, 500_000_000];
    private static readonly long[] Shares = [1_100, 440, 220, 440];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_paid_spin_is_one_balanced_transaction_that_seeds_and_feeds_the_pools()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseAsync(Ct);

        await world.OrderAsync(player, NaTraOrders.Nothing, null);
        var first = await world.SpinAsync(player, FiftyFive, Ct);

        Assert.Equal((1, PlayCommand.NormalSpin, true, 0L, 0L), (first.Version, first.Command, first.Finished, first.Paid, first.SessionWon));
        Assert.Equal(Funds - Bet, await world.BalanceAsync(player.Main, Ct));
        for (var tier = 0; tier < 4; tier++)
        {
            // Its first spin brings each pool to its seed, the house paying; the spin's share goes on top.
            Assert.Equal(Seeds[tier] + Shares[tier], await world.PoolAsync(5, JackpotTiers.All[tier], Ct));
        }

        Assert.Equal(house + Bet - Shares.Sum() - Seeds.Sum(), await world.HouseAsync(Ct));
        Assert.Equal(
            $"1:2200:0:{Seeds.Sum()}:0:0",
            await db.ScalarAsync<string>($"SELECT command || ':' || contribution || ':' || won || ':' || top_up || ':' || jackpot_won || ':' || boost FROM game.cc30_slot_step WHERE session_id = {first.SessionId}"));
        // Finished at once, version 1, laid by the operator's order (2).
        Assert.Equal("2:1:2", await db.ScalarAsync<string>($"SELECT status || ':' || version || ':' || outcome_from FROM game.cc30_slot_session WHERE id = {first.SessionId}"));

        // The next spin only feeds them.
        await world.OrderAsync(player, NaTraOrders.Nothing, null);
        var second = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.Equal(Seeds[0] + (2 * Shares[0]), await world.PoolAsync(5, JackpotTier.Mini, Ct));
        Assert.Equal(house + (2 * Bet) - (2 * Shares.Sum()) - Seeds.Sum(), await world.HouseAsync(Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT top_up FROM game.cc30_slot_step WHERE session_id = {second.SessionId}"));
        Assert.Equal(2L, await world.AssertBooksBalanceAsync());
        Assert.Equal(1L, await world.TransactionsAsync(first.SessionId));
    }

    [Fact]
    public async Task A_paid_spin_sent_again_is_answered_from_its_step_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(player, FiftyFive, Ct);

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
        // opens a session (six Scatters, the option waits): the second must be answered from that step — not refused because a session
        // waits, for a spin that took the player's money (the adversarial round of step K, M1).
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, NaTraOrders.FreeOption, null);
        var first = await world.SpinOrderAsync(player, FiftyFive, Ct);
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

        await world.OrderAsync(player, NaTraOrders.FreeOption, null);
        var opened = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.False(opened.Finished);
        var balance = await world.BalanceAsync(player.Main, Ct);

        var refused = await world.Store.SpinAsync(await world.SpinOrderAsync(player, FiftyFive, Ct), Ct);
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

        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, "56", Ct), Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, "85", Ct), Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InvalidBet, (await world.Store.SpinAsync((await world.SpinOrderAsync(player, FiftyFive, Ct)) with { CommandId = "" }, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.InsufficientFunds, (await world.Store.SpinAsync(await world.SpinOrderAsync(poor, FiftyFive, Ct), Ct)).Refusal);

        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(NaTraGame.Gid, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal(Cc30SlotRefusal.GameClosed, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, FiftyFive, Ct), Ct)).Refusal);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(NaTraGame.Gid, open: true, "the tests", "open for the tests", Ct));

        await world.Players.RevokeAsync(player.LoginId, Ct);
        Assert.Equal(Cc30SlotRefusal.SessionEnded, (await world.Store.SpinAsync(await world.SpinOrderAsync(player, FiftyFive, Ct), Ct)).Refusal);

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Bet - 1, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.Equal(0L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task Thien_kiep_pays_its_pool_and_the_bonus_and_brings_the_pool_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.False(spin.Finished);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND status = 2 AND applied_session_id = {spin.SessionId}"));

        var steps = await world.PlayOutAsync(player, option: 0, Ct);
        var last = steps[^1];
        Assert.All(steps, step => Assert.Equal(PlayCommand.MiniGame, step.Command));
        Assert.All(steps[..^1], step => Assert.Equal(0, step.Paid));
        Assert.True(last.Finished);
        Assert.Equal(JackpotTier.Grand, last.JackpotTier);
        Assert.Equal(Seeds[3] + Shares[3], last.JackpotWon);
        var bonus = NaTraGame.ReadShown(last.Shown).Pick!.After.BonusPercent;
        Assert.Equal(Seeds[3] * bonus / 100, last.Boost);
        Assert.Equal(last.JackpotWon + last.Boost + spin.Paid, last.SessionWon);

        Assert.Equal(Seeds[3], await world.PoolAsync(5, JackpotTier.Grand, Ct));
        Assert.Equal(Funds - Bet + last.SessionWon, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal([.. Enumerable.Range(1, steps.Count + 1)], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());
        Assert.Equal(2L, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(2L, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task Each_free_spin_pays_as_it_lands_and_luyen_cong_pays_on_its_last()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);

        foreach (var option in new[] { 1, 2 })
        {
            var player = await world.Players.PlayerAsync(Funds, Ct);
            await world.OrderAsync(player, NaTraOrders.FreeOption, null);
            var spin = await world.SpinAsync(player, FiftyFive, Ct);
            var steps = await world.PlayOutAsync(player, option, Ct);

            Assert.Equal(PlayCommand.FreeSpinOption, steps[0].Command);
            Assert.Equal(0, steps[0].Paid);
            Assert.All(steps.Skip(1), step => Assert.Equal(PlayCommand.FreeSpin, step.Command));
            var paid = steps.Sum(step => step.Paid);
            Assert.Equal(spin.Paid + paid, steps[^1].SessionWon);
            Assert.Equal(Funds - Bet + spin.Paid + paid, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(1 + steps.Count(step => step.Paid > 0), await world.TransactionsAsync(spin.SessionId));
            if (option == 2)
            {
                // Luyện Công pays every fire's coins on its last spin, and nothing before.
                Assert.All(steps[..^1], step => Assert.Equal(0, step.Paid));
                Assert.True(steps[^1].Won > 0);
            }

            Assert.Equal([.. Enumerable.Range(1, steps.Count + 1)], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());
        }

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

        await world.OrderAsync(player, NaTraOrders.FreeOption, null);
        var spin = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpinOption, 3, Ct)).Refusal);
        Assert.NotNull((await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct)).Played);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct)).Refusal);
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());
        await world.PlayOutAsync(player, 1, Ct);

        await world.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Mini);
        var pick = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 15, Ct)).Refusal);
        Assert.NotNull((await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Played);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);
        Assert.Equal([1, 2], (await world.VersionsAsync(pick.SessionId)).AsEnumerable());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_step_sent_again_is_answered_from_its_step_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, NaTraOrders.FreeOption, null);
        var spin = await world.SpinAsync(player, FiftyFive, Ct);

        var choose = Cc30SlotWorld.NewCommandId();
        var chosen = (await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct, choose)).Played!;
        Assert.Equal(chosen.Version, (await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct, choose)).Played!.Version);

        var free = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, free)).Played!;
        var balance = await world.BalanceAsync(player.Main, Ct);
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var again = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, free)).Played!;

        Assert.Equal((first.Version, first.Paid, first.SessionWon), (again.Version, again.Paid, again.SessionWon));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(first.Shown), JsonNode.Parse(again.Shown)));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal([1, 2, 3], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // A command id used once is never another command's: the free spin's id sent as a pick is refused.
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct, free)).Refusal);
    }

    [Fact]
    public async Task Twenty_free_spins_at_once_play_one_step_each_and_one_spin_sent_twenty_times_plays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, NaTraOrders.FreeOption, null);
        var spin = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.NotNull((await world.StepAsync(player, PlayCommand.FreeSpinOption, 1, Ct)).Played);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct))));
        var played = results.Where(result => result.Played is not null).Select(result => result.Played!).OrderBy(step => step.Version).ToList();
        Assert.All(results.Where(result => result.Played is null), result => Assert.Contains(result.Refusal, new Cc30SlotRefusal?[] { Cc30SlotRefusal.NoSession, Cc30SlotRefusal.Busy }));
        Assert.Equal([.. Enumerable.Range(3, played.Count)], played.Select(step => step.Version));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal([.. Enumerable.Range(1, versions.Length)], versions);
        Assert.Equal(2 + played.Count, versions.Length);
        Assert.Equal(spin.Paid + played.Sum(step => step.Paid), await db.ScalarAsync<long>($"SELECT won FROM game.cc30_slot_session WHERE id = {spin.SessionId}"));

        // One command sent twenty times at once: one step, twenty times the same answer.
        var other = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(other, NaTraOrders.FreeOption, null);
        var second = await world.SpinAsync(other, FiftyFive, Ct);
        Assert.NotNull((await world.StepAsync(other, PlayCommand.FreeSpinOption, 2, Ct)).Played);
        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(other, PlayCommand.FreeSpin, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(3, result.Played!.Version));
        Assert.Equal([1, 2, 3], (await world.VersionsAsync(second.SessionId)).AsEnumerable());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Two_pops_of_one_pool_pay_one_after_the_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(first, NaTraOrders.JackpotPick, JackpotTier.Grand);
        await world.OrderAsync(second, NaTraOrders.JackpotPick, JackpotTier.Grand);
        await world.SpinAsync(first, FiftyFive, Ct);
        await world.SpinAsync(second, FiftyFive, Ct);
        Assert.Equal(Seeds[3] + (2 * Shares[3]), await world.PoolAsync(5, JackpotTier.Grand, Ct));

        // Both pick to the end at once: whichever pops first takes the pool as it stands, the other the seed it was brought back to.
        var played = await Task.WhenAll(
            Task.Run(() => world.PlayOutAsync(first, 0, Ct)),
            Task.Run(() => world.PlayOutAsync(second, 0, Ct)));
        var pops = played.Select(steps => steps[^1].JackpotWon).Order().ToArray();
        Assert.Equal([Seeds[3], Seeds[3] + (2 * Shares[3])], pops);
        Assert.Equal(Seeds[3], await world.PoolAsync(5, JackpotTier.Grand, Ct));
        Assert.Equal(4L, await world.AssertBooksBalanceAsync());
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paid_spin_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(player, FiftyFive, Ct);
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
        Assert.Equal(Funds - Bet + played.Paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.Equal(1L, await world.AssertBooksBalanceAsync());
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_step_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Major);
        var spin = await world.SpinAsync(player, FiftyFive, Ct);

        // Every pick but the one that wins moves no money: open them, then kill the winning one.
        var open = (await world.Store.OpenSessionOfAsync(player.Id, NaTraGame.Gid, Ct))!;
        var picks = NaTraGame.Read(open.State).Pick!.Board.Reveals.Count;
        for (var pick = 1; pick < picks; pick++)
        {
            open = (await world.Store.OpenSessionOfAsync(player.Id, NaTraGame.Gid, Ct))!;
            Assert.Equal(0, (await world.StepAsync(player, PlayCommand.MiniGame, Cc30SlotWorld.ArgumentOf(open, 0), Ct)).Played!.Paid);
        }

        open = (await world.Store.OpenSessionOfAsync(player.Id, NaTraGame.Gid, Ct))!;
        var order = new Cc30StepOrder(NaTraGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.MiniGame, Cc30SlotWorld.ArgumentOf(open, 0));
        var pool = await world.PoolAsync(5, JackpotTier.Major, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.AdvanceAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Equal(pool, await world.PoolAsync(5, JackpotTier.Major, Ct));
            Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, NaTraGame.Gid, Ct))!.Version);
        }

        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        var won = (first ?? await world.Store.AdvanceAsync(order, Ct)).Played!;
        Assert.Equal(won.Version, (await world.Store.AdvanceAsync(order, Ct)).Played!.Version);
        Assert.True(won.Finished);
        Assert.Equal(pool, won.JackpotWon);
        Assert.Equal(Seeds[2], await world.PoolAsync(5, JackpotTier.Major, Ct));
        Assert.Equal(Funds - Bet + spin.Paid + won.JackpotWon + won.Boost, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(spin.SessionId));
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
            var played = await world.SpinAsync(player, FiftyFive, Ct);
            Assert.Equal((0L, true), (played.Paid, played.Finished));
        }

        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session WHERE outcome_from = 3"));
        Assert.Equal(Funds - (10 * Bet), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_order_that_does_not_fit_the_bet_waits_for_a_spin_it_fits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Grand);

        // Lam Hỏa is locked at 8 coins (IMG 3): the order waits, the spin is the game's own.
        var locked = await world.SpinAsync(player, "51", Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND status = 1"));
        Assert.NotEqual(2, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {locked.SessionId}"));
        await world.PlayOutAsync(player, 1, Ct);

        var fits = await world.SpinAsync(player, FiftyFive, Ct);
        Assert.Equal((short)2, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.cc30_slot_session WHERE id = {fits.SessionId}"));
        Assert.Equal(JackpotTier.Grand, NaTraGame.ReadShown(fits.Shown).Spin!.Pick!.Winner);
    }
}

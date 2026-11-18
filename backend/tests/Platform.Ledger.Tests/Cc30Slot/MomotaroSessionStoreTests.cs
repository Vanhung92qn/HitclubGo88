using Games.Slots.Momotaro;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Momotaro's dogs' respins and its free game through the family's money path (docs/THIET-KE-SLOT-CC30-RESPIN.md §5, §10.3) on real PostgreSQL:
/// a respin is a later step as a free spin is — its own balanced transaction when it pays, a conditional move of its session, never a pool fed
/// nor the wallet charged; refused out of turn with nothing written; one command once, however often and however many at once; killed anywhere,
/// nothing applied. The Oni bar of a level moves in the transaction of the step that fills it; the Oni King's fall pays the GRAND.
/// </summary>
public sealed class MomotaroSessionStoreTests(PostgresFixture fixture)
{
    // "70": a line bet of 4,000, 100,000 a spin; the GRAND of level 7 is seeded 80,000,000 and fed 1,000 a paid spin.
    private const string Seventy = "70";
    private const long Bet = 100_000;
    private const long Seed = 80_000_000;
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_respin_chain_pays_each_step_in_its_own_balanced_transaction_and_feeds_no_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        long paid = 0;
        long paying = 0;
        long respins = 0;
        for (var session = 0; session < 20; session++)
        {
            await world.OrderAsync(player, MomotaroOrders.Dog, null);
            var spin = await world.SpinAsync(player, Seventy, Ct);
            Assert.False(spin.Finished);
            var steps = await world.PlayOutAsync(player, 0, Ct);
            Assert.Equal(PlayCommand.Respin, steps[0].Command);
            Assert.True(steps[^1].Finished);
            respins += steps.Count(step => step.Command == PlayCommand.Respin);
            paid += spin.Paid + steps.Sum(step => step.Paid);
            var moving = steps.Count(step => step.Paid > 0);
            paying += moving;
            Assert.Equal(1 + moving, await world.TransactionsAsync(spin.SessionId));
        }

        Assert.True(respins >= 20);
        Assert.Equal(Funds - (20 * Bet) + paid, await world.BalanceAsync(player.Main, Ct));
        // The pool holds what the paid spins fed it and what the steps' top-ups put in (its seed, at the first spin), less what pops paid.
        Assert.Equal((20 * 1_000) + await PoolMovesAsync(db), await world.PoolAsync(7, JackpotTier.Grand, Ct));
        Assert.True(await world.PoolAsync(7, JackpotTier.Grand, Ct) >= Seed);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command = 5 AND contribution <> 0"));
        Assert.Equal(respins, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command = 5"));
        Assert.True(paying > 0, "A chain of respins paid nothing in twenty sessions: the test saw no money move.");
        Assert.Equal(20 + paying, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_respin_out_of_turn_is_refused_writes_nothing_and_one_sent_again_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);

        await world.OrderAsync(player, MomotaroOrders.Dog, null);
        var spin = await world.SpinAsync(player, Seventy, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.Respin, 1, Ct)).Refusal);
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        var command = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.Respin, 0, Ct, command)).Played!;
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var again = (await world.StepAsync(player, PlayCommand.Respin, 0, Ct, command)).Played!;
        Assert.Equal((2, Canonical(first.Shown), first.Paid), (again.Version, Canonical(again.Shown), again.Paid));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));

        // A session that waits for a free spin takes no respin.
        await world.PlayOutAsync(player, 0, Ct);
        await SetBarAsync(db, player, 7, 9);
        await world.OrderAsync(player, MomotaroOrders.FreeGame, null);
        var free = await world.SpinAsync(player, Seventy, Ct);
        while ((await world.Store.OpenSessionOfAsync(player.Id, MomotaroGame.Gid, Ct))!.Next == PlayCommand.Respin)
        {
            Assert.NotNull((await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Played);
        }

        var waiting = (await world.Store.OpenSessionOfAsync(player.Id, MomotaroGame.Gid, Ct))!;
        Assert.Equal(PlayCommand.FreeSpin, waiting.Next);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);
        Assert.Equal(waiting.Version, (await world.VersionsAsync(free.SessionId)).Max());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task One_respin_sent_twenty_times_at_once_plays_once_and_twenty_respins_play_one_version_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, MomotaroOrders.Dog, null);
        var spin = await world.SpinAsync(player, Seventy, Ct);

        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.Respin, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(2, result.Played!.Version));
        Assert.Single(same.Select(result => Canonical(result.Played!.Shown)).Distinct());
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // Twenty commands of their own: each version of the session is one step, whatever the chain's length.
        var many = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.Respin, 0, Ct))));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal(Enumerable.Range(1, versions.Length), versions);
        Assert.Equal(versions.Length - 2, many.Count(result => result.Played is not null));
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_respin_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));

        // Respins are drawn: the fault waits for the first that pays (a step that pays nothing posts nothing), sessions after sessions.
        for (var session = 0; session < 200 && !fault.Fired; session++)
        {
            db.Ledger.FaultInjector = null;
            await world.OrderAsync(player, MomotaroOrders.Dog, null);
            await world.SpinAsync(player, Seventy, Ct);
            while (!fault.Fired && await world.Store.OpenSessionOfAsync(player.Id, MomotaroGame.Gid, Ct) is { Next: PlayCommand.Respin } open)
            {
                var balance = await world.BalanceAsync(player.Main, Ct);
                var order = new Cc30StepOrder(MomotaroGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.Respin, 0);
                db.Ledger.FaultInjector = fault.InjectAsync;
                Cc30SlotResult? first = null;
                try
                {
                    first = await world.Store.AdvanceAsync(order, Ct);
                }
                catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
                {
                    Assert.True(fault.Fired);
                    Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
                    Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, MomotaroGame.Gid, Ct))!.Version);
                }

                db.Ledger.FaultInjector = null;
                if (!fault.Fired)
                {
                    continue;
                }

                var played = (first ?? await world.Store.AdvanceAsync(order, Ct)).Played!;
                Assert.Equal(open.Version + 1, played.Version);
                var sentAgain = (await world.Store.AdvanceAsync(order, Ct)).Played!;
                Assert.Equal((played.Version, Canonical(played.Shown)), (sentAgain.Version, Canonical(sentAgain.Shown)));
                Assert.Equal(balance + played.Paid, await world.BalanceAsync(player.Main, Ct));
            }

            await world.PlayOutAsync(player, 0, Ct);
        }

        Assert.True(fault.Fired, $"No respin reached {point} in 200 sessions.");
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_levels_bar_moves_in_the_transaction_of_the_step_that_fills_it_and_its_free_game_pays_the_grand_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // From 0 the order lays four Oni in Momotaro's cross and waits: the bar of level 7 is 4, every other level's none.
        await world.OrderAsync(player, MomotaroOrders.FreeGame, JackpotTier.Grand);
        await world.SpinAsync(player, Seventy, Ct);
        await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(4, await BarAsync(db, player, 7));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = 432"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND game_id = 432 AND status = 1"));

        // Two more spins fill it (4 + 4 + 2): the free game opens, the bar is 0 again, the order done; the King falls, the GRAND pays all it holds.
        await world.SpinAsync(player, Seventy, Ct);
        await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(8, await BarAsync(db, player, 7));
        var spin = await world.SpinAsync(player, Seventy, Ct);
        var pool = await world.PoolAsync(7, JackpotTier.Grand, Ct);
        var steps = await world.PlayOutAsync(player, 0, Ct);
        Assert.Contains(steps, step => step.Command == PlayCommand.FreeSpin);
        Assert.Equal(0, await BarAsync(db, player, 7));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE player_id = {player.Id} AND game_id = 432 AND status = 1"));
        var pop = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal((JackpotTier.Grand, pool), (pop.JackpotTier!.Value, pop.JackpotWon));
        Assert.Equal(Seed, await world.PoolAsync(7, JackpotTier.Grand, Ct));
        Assert.Equal(steps[^1], pop);
        await world.AssertBooksBalanceAsync();
        Assert.True(await world.TransactionsAsync(spin.SessionId) >= 1);
    }

    // A step as it shows, whatever the spelling of its JSON: as written by the rules, or as jsonb reads it back.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(MomotaroGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static Task<int> BarAsync(TestDatabase db, TestPlayer player, int betLevel) => db.ScalarAsync<int>(
        $"SELECT (state ->> 'Progress')::int FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = 432 AND bet_level = {betLevel}");

    private static async Task SetBarAsync(TestDatabase db, TestPlayer player, int betLevel, int bar)
    {
        await using var command = db.App.CreateCommand(
            $"""
            INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 432, {betLevel}, '{MomotaroGame.Write(new MomotaroCarry(bar))}')
            ON CONFLICT (player_id, game_id, bet_level) DO UPDATE SET state = EXCLUDED.state, updated_at = clock_timestamp()
            """);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static Task<long> PoolMovesAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT coalesce(sum(t.top_up - t.jackpot_won), 0)::bigint FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.game_id = 432");
}

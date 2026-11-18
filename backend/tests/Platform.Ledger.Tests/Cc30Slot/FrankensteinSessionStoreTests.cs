using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Frankenstein's free game and its respins through the family's money path (docs/THIET-KE-SLOT-CC30-RESPIN.md §5, §10.2) on real
/// PostgreSQL: a free spin and a respin are later steps — each its own balanced transaction when it pays, a conditional move of its
/// session, never a pool fed nor the wallet charged; a respin is refused out of turn (the paid game has none) with nothing written;
/// one command once, however often and however many at once; killed anywhere, nothing applied; a GRAND popped in a respin pays the
/// pool, puts it back to its seed, and the free game plays on.
/// </summary>
public sealed class FrankensteinSessionStoreTests(PostgresFixture fixture)
{
    // "40": a line bet of 500, 10,000 a spin; the GRAND of level 4 is seeded 7,500,000 and fed 100 a paid spin.
    private const string Forty = "40";
    private const long Bet = 10_000;
    private const long Seed = 7_500_000;
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_free_game_pays_each_paying_step_in_its_own_balanced_transaction_and_its_respins_feed_no_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        long paid = 0;
        long paying = 0;
        long respins = 0;
        for (var session = 0; session < 20; session++)
        {
            await world.OrderAsync(player, FrankensteinOrders.FreeGame, null);
            var spin = await world.SpinAsync(player, Forty, Ct);
            Assert.False(spin.Finished);
            var steps = await world.PlayOutAsync(player, 0, Ct);
            Assert.Equal(FrankensteinGame.FreeSpins, steps.Count(step => step.Command == PlayCommand.FreeSpin));
            Assert.True(steps[^1].Finished);
            respins += steps.Count(step => step.Command == PlayCommand.Respin);
            paid += spin.Paid + steps.Sum(step => step.Paid);
            var moving = steps.Count(step => step.Paid > 0);
            paying += moving;
            Assert.Equal(1 + moving, await world.TransactionsAsync(spin.SessionId));
        }

        Assert.True(respins > 0, "No respin in twenty free games: the test saw none.");
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command = 5 AND won > 0") > 0, "No respin paid its cash.");
        Assert.Equal(Funds - (20 * Bet) + paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal((20 * 100) + await PoolMovesAsync(db), await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command IN (3, 5) AND contribution <> 0"));
        Assert.Equal(respins, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command = 5"));
        Assert.Equal(20 + paying, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_respin_out_of_turn_is_refused_writes_nothing_and_one_sent_again_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);

        // The paid game has no respin: a paid spin ends its session or waits for a free spin.
        await world.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Forty, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 1, Ct)).Refusal);
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // The order's chain: the free spins up to it, then a respin waits — and a free spin is refused.
        var open = await PlayToARespinAsync(world, player);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(open.Version, (await world.VersionsAsync(spin.SessionId)).Max());

        var command = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.Respin, 0, Ct, command)).Played!;
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var again = (await world.StepAsync(player, PlayCommand.Respin, 0, Ct, command)).Played!;
        Assert.Equal((first.Version, Canonical(first.Shown), first.Paid), (again.Version, Canonical(again.Shown), again.Paid));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        await world.PlayOutAsync(player, 0, Ct);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_grand_popped_in_a_respin_pays_the_pool_puts_it_back_to_its_seed_and_the_free_game_plays_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Forty, Ct);
        var pool = await world.PoolAsync(4, JackpotTier.Grand, Ct);
        Assert.Equal(Seed + 100, pool);
        var before = await world.BalanceAsync(player.Main, Ct);

        var steps = await world.PlayOutAsync(player, 0, Ct);
        var pop = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal((PlayCommand.Respin, JackpotTier.Grand, pool), (pop.Command, pop.JackpotTier!.Value, pop.JackpotWon));
        Assert.Equal(15, FrankensteinSymbols.MiniPinsOf(FrankensteinGame.ReadShown(pop.Shown).Matrix));
        Assert.Equal(FrankensteinGame.FreeSpins, steps.Count(step => step.Command == PlayCommand.FreeSpin));
        Assert.Equal(Seed, await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(before + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(steps[^1].SessionWon, spin.Paid + steps.Sum(step => step.Paid));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task One_respin_sent_twenty_times_at_once_plays_once_and_twenty_respins_play_one_version_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Forty, Ct);
        var open = await PlayToARespinAsync(world, player);

        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.Respin, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(open.Version + 1, result.Played!.Version));
        Assert.Single(same.Select(result => Canonical(result.Played!.Shown)).Distinct());
        Assert.Equal(open.Version + 1, (await world.VersionsAsync(spin.SessionId)).Max());

        // Twenty commands of their own: each version of the session is one step, however long the chain.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.Respin, 0, Ct))));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal(Enumerable.Range(1, versions.Length), versions);
        await world.PlayOutAsync(player, 0, Ct);
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_respin_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));

        // The order's chain ends on the GRAND: a respin that pays, every session. The fault waits for the first respin that posts.
        for (var session = 0; session < 20 && !fault.Fired; session++)
        {
            db.Ledger.FaultInjector = null;
            await world.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
            await world.SpinAsync(player, Forty, Ct);
            await PlayToARespinAsync(world, player);
            while (!fault.Fired && await world.Store.OpenSessionOfAsync(player.Id, FrankensteinGame.Gid, Ct) is { Next: PlayCommand.Respin } open)
            {
                var balance = await world.BalanceAsync(player.Main, Ct);
                var order = new Cc30StepOrder(FrankensteinGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.Respin, 0);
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
                    Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, FrankensteinGame.Gid, Ct))!.Version);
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

        Assert.True(fault.Fired, $"No respin reached {point} in 20 sessions.");
        await world.AssertBooksBalanceAsync();
    }

    // Free spins until the session waits for a respin: the GRAND order's chain is sure to come.
    private static async Task<Cc30OpenSession> PlayToARespinAsync(Cc30SlotWorld world, TestPlayer player)
    {
        while (true)
        {
            var open = (await world.Store.OpenSessionOfAsync(player.Id, FrankensteinGame.Gid, Ct))!;
            if (open.Next == PlayCommand.Respin)
            {
                return open;
            }

            Assert.NotNull((await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Played);
        }
    }

    // A step as it shows, whatever the spelling of its JSON: as written by the rules, or as jsonb reads it back.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(FrankensteinGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static Task<long> PoolMovesAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT coalesce(sum(t.top_up - t.jackpot_won), 0)::bigint FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.game_id = 433");
}

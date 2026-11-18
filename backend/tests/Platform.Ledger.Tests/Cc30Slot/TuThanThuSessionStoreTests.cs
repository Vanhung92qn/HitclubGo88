using Games.Slots.Cc30;
using Games.Slots.TuThanThu;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Tứ Thần Thú's chains through the family's money path (docs/THIET-KE-SLOT-CC30-CASCADE.md §5, C1) on real PostgreSQL: every tumble and
/// every guardian is a later step — its own balanced transaction when it pays, none when it pays nothing, a conditional move of its
/// session, never a pool fed nor the wallet charged; the GRAND pops at the step its bar reaches 350 and the chain plays on; a step out of
/// turn is refused with nothing written; one command once, however often and however many at once; killed anywhere, nothing applied.
/// </summary>
public sealed class TuThanThuSessionStoreTests(PostgresFixture fixture)
{
    // "40": a coin of 1,000, 20,000 a spin; the GRAND of level 4 is seeded 20,000,000 and fed 200 a paid spin.
    private const string Forty = "40";
    private const long Bet = 20_000;
    private const long Seed = 20_000_000;
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_chain_pays_each_step_in_its_own_balanced_transaction_and_feeds_no_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        long paid = 0;
        long paying = 0;
        long later = 0;
        for (var session = 0; session < 10; session++)
        {
            // Led to Chu Tước: chains of twenty steps and more, every guardian among them.
            await world.OrderAsync(player, TuThanThuOrders.Phoenix, null);
            var spin = await world.SpinAsync(player, Forty, Ct);
            Assert.False(spin.Finished);
            var steps = await world.PlayOutAsync(player, 0, Ct);
            Assert.All(steps, step => Assert.Equal(PlayCommand.FreeSpin, step.Command));
            Assert.True(steps[^1].Finished);
            Assert.Equal(4, TuThanThuGame.ReadShown(steps[^1].Shown).After.Ran);
            later += steps.Count;
            paid += spin.Paid + steps.Sum(step => step.Paid);
            var moving = steps.Count(step => step.Paid > 0);
            paying += moving;
            Assert.Equal(1 + moving, await world.TransactionsAsync(spin.SessionId));
        }

        Assert.True(later >= 10 * 8, $"{later} later steps");
        Assert.Equal(Funds - (10 * Bet) + paid, await world.BalanceAsync(player.Main, Ct));

        // The pool holds what the paid spins fed it and the top-ups (its seed, at the first spin), less what pops paid; no later step fed it.
        Assert.Equal((10 * 200) + await PoolMovesAsync(db), await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command <> 1 AND contribution <> 0"));
        Assert.Equal(later, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.game_id = 411 AND t.command = 3"));

        // Its bar starts at 0 each paid spin: nothing is carried between sessions.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_carry WHERE game_id = 411"));
        Assert.Equal(10 + paying, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task The_grand_pops_at_the_step_whose_bar_reaches_350_pays_the_whole_pool_and_the_chain_plays_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SpinAsync(player, Forty, Ct);
        await world.PlayOutAsync(player, 0, Ct);
        var pool = await world.PoolAsync(4, JackpotTier.Grand, Ct);
        Assert.True(pool >= Seed);

        await world.OrderAsync(player, TuThanThuOrders.Jackpot, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Forty, Ct);
        var before = await world.BalanceAsync(player.Main, Ct);
        var steps = await world.PlayOutAsync(player, 0, Ct);
        var popped = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal(JackpotTier.Grand, popped.JackpotTier);
        Assert.Equal(pool + 200, popped.JackpotWon);
        Assert.True(TuThanThuGame.ReadShown(popped.Shown).After.Collected >= TuThanThuGame.JackpotAt);
        Assert.Equal(popped.Won + popped.JackpotWon, popped.Paid);

        // The pool is back at its seed in the pop's transaction; the steps after it still pay.
        Assert.Equal(Seed, await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(before + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1 + steps.Count(step => step.Paid > 0), await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.cc30_slot_step WHERE session_id = {spin.SessionId} AND jackpot_tier IS NOT NULL AND command <> 3"));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_step_out_of_turn_is_refused_writes_nothing_and_one_sent_again_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);

        await world.OrderAsync(player, TuThanThuOrders.Dragon, null);
        var spin = await world.SpinAsync(player, Forty, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 1, Ct)).Refusal);
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        var command = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, command)).Played!;
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var again = (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, command)).Played!;
        Assert.Equal((2, Canonical(first.Shown), first.Paid), (again.Version, Canonical(again.Shown), again.Paid));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));

        // A session played out takes no later step.
        await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task One_step_sent_twenty_times_at_once_plays_once_and_twenty_steps_play_one_version_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, TuThanThuOrders.Phoenix, null);
        var spin = await world.SpinAsync(player, Forty, Ct);

        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(2, result.Played!.Version));
        Assert.Single(same.Select(result => Canonical(result.Played!.Shown)).Distinct());
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // Twenty commands of their own: each version of the session is one step, whatever the chain's length.
        var many = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct))));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal(Enumerable.Range(1, versions.Length), versions);
        Assert.Equal(versions.Length - 2, many.Count(result => result.Played is not null));
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_step_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));

        // Later steps are drawn: the fault waits for the first that pays (a step that pays nothing posts nothing).
        for (var session = 0; session < 50 && !fault.Fired; session++)
        {
            db.Ledger.FaultInjector = null;
            await world.OrderAsync(player, TuThanThuOrders.Dragon, null);
            await world.SpinAsync(player, Forty, Ct);
            while (!fault.Fired && await world.Store.OpenSessionOfAsync(player.Id, TuThanThuGame.Gid, Ct) is { } open)
            {
                var balance = await world.BalanceAsync(player.Main, Ct);
                var order = new Cc30StepOrder(TuThanThuGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.FreeSpin, 0);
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
                    Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, TuThanThuGame.Gid, Ct))!.Version);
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

        Assert.True(fault.Fired, $"No later step reached {point} in 50 sessions.");
        await world.AssertBooksBalanceAsync();
    }

    // A step as it shows, whatever the spelling of its JSON: as written by the rules, or as jsonb reads it back.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(TuThanThuGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static Task<long> PoolMovesAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT coalesce(sum(t.top_up - t.jackpot_won), 0)::bigint FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.game_id = 411");
}

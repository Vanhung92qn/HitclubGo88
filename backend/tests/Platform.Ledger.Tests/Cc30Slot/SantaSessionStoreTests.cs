using Games.Slots.Cc30;
using Games.Slots.Santa;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Santa's sessions through the family's money path (docs/THIET-KE-SLOT-CC30-CASCADE.md §5, SA1, SA2) on real PostgreSQL: the bought free
/// game is a paid spin of extra level 1, charged its price — 100 total bets — and feeding the level's GRAND 1% of that price; a purse short
/// of it is refused with nothing written; every tumble (<c>rg</c>) and every free spin (<c>fg</c>) is a later step, its own balanced
/// transaction when it pays, never a pool fed; the two take turns and the wrong one is refused; the GRAND pops on a sleigh's free spin and
/// the game plays on; one command once, however often and however many at once; killed anywhere, nothing applied.
/// </summary>
public sealed class SantaSessionStoreTests(PostgresFixture fixture)
{
    // "40": a coin of 500, 10,000 a spin; "41" the free game bought at that level, 1,000,000. The GRAND of level 4 is seeded 5,000,000.
    private const string Forty = "40";
    private const string Bought = "41";
    private const long Bet = 10_000;
    private const long Price = 1_000_000;
    private const long Seed = 5_000_000;
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task A_bought_free_game_is_charged_its_price_feeds_the_grand_one_percent_of_it_and_pays_each_step_in_its_own_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        long paid = 0;
        long later = 0;
        long paying = 0;
        for (var session = 0; session < 5; session++)
        {
            var spin = await world.SpinAsync(player, Bought, Ct);
            Assert.Equal(("41", 1), (spin.BetId, spin.ExtraLevel));
            Assert.False(spin.Finished);
            Assert.Equal(3, SantaGame.ReadShown(spin.Shown).Grid.Count(cell => cell.Symbol == SantaSymbols.Scatter));
            var steps = await world.PlayOutAsync(player, 0, Ct);
            Assert.Contains(steps, step => step.Command == PlayCommand.FreeSpin);
            Assert.True(SantaGame.ReadShown(steps[^1].Shown).After.Free!.Total >= SantaGame.FreeSpins);
            later += steps.Count;
            paid += spin.Paid + steps.Sum(step => step.Paid);
            var moving = steps.Count(step => step.Paid > 0);
            paying += moving;
            Assert.Equal(1 + moving, await world.TransactionsAsync(spin.SessionId));
            Assert.Equal(Price, await db.ScalarAsync<long>($"SELECT total_bet FROM game.cc30_slot_session WHERE id = {spin.SessionId}"));
            Assert.Equal(Price / 100, await db.ScalarAsync<long>($"SELECT contribution FROM game.cc30_slot_step WHERE session_id = {spin.SessionId} AND version = 1"));
        }

        Assert.True(later >= 5 * SantaGame.FreeSpins, $"{later} later steps");
        Assert.Equal(Funds - (5 * Price) + paid, await world.BalanceAsync(player.Main, Ct));

        // The pool holds what the bought spins fed it (1% of each price) and the top-ups, less what pops paid; no later step fed it.
        Assert.Equal((5 * Price / 100) + await PoolMovesAsync(db), await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_step WHERE command <> 1 AND contribution <> 0"));

        // Santa carries nothing between sessions.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_carry WHERE game_id = 431"));
        Assert.Equal(5 + paying, await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_purse_short_of_the_price_is_refused_with_nothing_written_and_still_spins_at_the_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Price - 1, Ct);

        var refused = await world.Store.SpinAsync(await world.SpinOrderAsync(player, Bought, Ct), Ct);
        Assert.Equal(Cc30SlotRefusal.InsufficientFunds, refused.Refusal);
        Assert.Equal(Price - 1, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session WHERE game_id = 431"));

        var spin = await world.SpinAsync(player, Forty, Ct);
        Assert.Equal(("40", Bet), (spin.BetId, await db.ScalarAsync<long>($"SELECT total_bet FROM game.cc30_slot_session WHERE id = {spin.SessionId}")));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Tumbles_and_free_spins_take_turns_the_wrong_one_is_refused_writing_nothing_and_one_sent_again_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.Respin, 0, Ct)).Refusal);

        var (tumbles, spins) = (0, 0);
        for (var session = 0; session < 10 && (tumbles == 0 || spins == 0); session++)
        {
            await world.OrderAsync(player, SantaOrders.FreeGame, null);
            var spin = await world.SpinAsync(player, Forty, Ct);
            while (await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct) is { } open)
            {
                // The other later command, an argument, a pick: each refused, the session where it was.
                var other = open.Next == PlayCommand.Respin ? PlayCommand.FreeSpin : PlayCommand.Respin;
                Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, other, 0, Ct)).Refusal);
                Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, open.Next, 1, Ct)).Refusal);
                Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);
                Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct))!.Version);

                var command = Cc30SlotWorld.NewCommandId();
                var balance = await world.BalanceAsync(player.Main, Ct);
                var first = (await world.StepAsync(player, open.Next, 0, Ct, command)).Played!;
                Assert.Equal((open.Version + 1, open.Next), (first.Version, first.Command));
                var transactions = await world.TransactionsAsync(spin.SessionId);
                var again = (await world.StepAsync(player, open.Next, 0, Ct, command)).Played!;
                Assert.Equal((first.Version, Canonical(first.Shown), first.Paid), (again.Version, Canonical(again.Shown), again.Paid));
                Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
                Assert.Equal(balance + first.Paid, await world.BalanceAsync(player.Main, Ct));
                tumbles += first.Command == PlayCommand.Respin ? 1 : 0;
                spins += first.Command == PlayCommand.FreeSpin ? 1 : 0;
            }

            var versions = await world.VersionsAsync(spin.SessionId);
            Assert.Equal(Enumerable.Range(1, versions.Length), versions);
        }

        Assert.True(tumbles > 0 && spins > 0, $"{tumbles} tumbles, {spins} free spins");
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task The_grand_pops_on_a_sleigh_spin_pays_the_whole_pool_back_to_its_seed_and_the_free_game_plays_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SpinAsync(player, Forty, Ct);
        await world.PlayOutAsync(player, 0, Ct);
        var pool = await world.PoolAsync(4, JackpotTier.Grand, Ct);
        Assert.True(pool >= Seed);

        await world.OrderAsync(player, SantaOrders.FreeGame, JackpotTier.Grand);
        var spin = await world.SpinAsync(player, Forty, Ct);
        var before = await world.BalanceAsync(player.Main, Ct);
        var steps = await world.PlayOutAsync(player, 0, Ct);
        var popped = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal((JackpotTier.Grand, pool + (Bet / 100)), (popped.JackpotTier!.Value, popped.JackpotWon));
        var shown = SantaGame.ReadShown(popped.Shown);
        Assert.True(shown.Jackpot && shown.Grid.Any(cell => cell.Symbol == SantaSymbols.Jackpot));
        Assert.Equal(popped.Won + popped.JackpotWon, popped.Paid);

        // The pool is back at its seed in the pop's transaction; the free game goes on to its end.
        Assert.Equal(Seed, await world.PoolAsync(4, JackpotTier.Grand, Ct));
        Assert.Equal(before + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1 + steps.Count(step => step.Paid > 0), await world.TransactionsAsync(spin.SessionId));
        Assert.True(steps[^1].Finished);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_bought_free_game_takes_no_auto_lose_and_an_order_of_nothing_waits_for_a_paid_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // Auto-lose at 100%: a paid spin is blank, a bought one opens its free game all the same.
        await world.AutoLoseAsync(10_000);
        var lost = await world.SpinAsync(player, Forty, Ct);
        Assert.Equal((0L, true), (lost.Won, lost.Finished));
        // Its first step may tumble before the spin's last opens the free game: what the bought spin is, is its three Scatters and its free spins.
        var bought = await world.SpinAsync(player, Bought, Ct);
        Assert.Equal(3, SantaGame.ReadShown(bought.Shown).Grid.Count(cell => cell.Symbol == SantaSymbols.Scatter));
        Assert.Contains(await world.PlayOutAsync(player, 0, Ct), step => step.Command == PlayCommand.FreeSpin);
        await world.AutoLoseAsync(0);

        // "Nothing" does not fit a bought free game: it waits, and the next paid spin of the bet takes it.
        await world.OrderAsync(player, SantaOrders.Nothing, null);
        var again = await world.SpinAsync(player, Bought, Ct);
        Assert.Equal(3, SantaGame.ReadShown(again.Shown).Grid.Count(cell => cell.Symbol == SantaSymbols.Scatter));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_force WHERE game_id = 431 AND player_id = {player.Id} AND status = 1"));
        Assert.Contains(await world.PlayOutAsync(player, 0, Ct), step => step.Command == PlayCommand.FreeSpin);
        var nothing = await world.SpinAsync(player, Forty, Ct);
        Assert.Equal((0L, true), (nothing.Won, nothing.Finished));
        Assert.Equal(nothing.SessionId, await db.ScalarAsync<long>($"SELECT applied_session_id FROM game.cc30_slot_force WHERE game_id = 431 AND player_id = {player.Id}"));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task One_step_sent_twenty_times_at_once_plays_once_and_twenty_steps_play_one_version_each()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var spin = await world.SpinAsync(player, Bought, Ct);
        var next = (await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct))!.Next;

        var command = Cc30SlotWorld.NewCommandId();
        var same = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.StepAsync(player, next, 0, Ct, command))));
        Assert.All(same, result => Assert.Equal(2, result.Played!.Version));
        Assert.Single(same.Select(result => Canonical(result.Played!.Shown)).Distinct());
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // Twenty commands of their own, each the one the session waits for when it reads it: each version of the session is one step.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
        {
            if (await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct) is { } open)
            {
                await world.StepAsync(player, open.Next, 0, Ct);
            }
        })));
        var versions = await world.VersionsAsync(spin.SessionId);
        Assert.Equal(Enumerable.Range(1, versions.Length), versions);
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_paying_step_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));

        // Later steps are drawn: the fault waits for the first that pays (a step that pays nothing posts nothing).
        for (var session = 0; session < 20 && !fault.Fired; session++)
        {
            db.Ledger.FaultInjector = null;
            await world.SpinAsync(player, Bought, Ct);
            while (!fault.Fired && await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct) is { } open)
            {
                var balance = await world.BalanceAsync(player.Main, Ct);
                var order = new Cc30StepOrder(SantaGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), open.Next, 0);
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
                    Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, SantaGame.Gid, Ct))!.Version);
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

        Assert.True(fault.Fired, $"No later step reached {point} in 20 bought free games.");
        await world.AssertBooksBalanceAsync();
    }

    // A step as it shows, whatever the spelling of its JSON: as written by the rules, or as jsonb reads it back.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(SantaGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static Task<long> PoolMovesAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT coalesce(sum(t.top_up - t.jackpot_won), 0)::bigint FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.game_id = 431");
}

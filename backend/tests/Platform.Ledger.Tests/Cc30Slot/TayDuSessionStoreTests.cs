using Games.Slots.Cc30;
using Games.Slots.TayDu;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// Tây Du through the family's money path (docs/THIET-KE-SLOT-CC30-WAYS.md §4; THIET-KE-SLOT-CC30.md §5) on real PostgreSQL, the store as
/// it is: Đại Náo Thiên Cung's spins in the middle move no money, its last pays the raw win times the multiplier in one balanced
/// transaction — killed anywhere, nothing applied, and the same command applies it once; Tiệc Bàn Đào's third alike pops its pool whole,
/// the house only putting it back at its seed; picks out of turn, twice or past the board are refused with nothing written.
/// </summary>
public sealed class TayDuSessionStoreTests(PostgresFixture fixture)
{
    // "50": a coin of 1,000, 100,000 a spin.
    private const string Fifty = "50";
    private const long Bet = 100_000;
    private const long Funds = 1_000_000_000;

    private static readonly CoinBet FiftyBet = TayDuGame.Ladder.Of(Fifty)!.Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Fact]
    public async Task The_free_games_middle_spins_move_nothing_and_its_last_pays_the_raw_win_times_the_multiplier_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TayDuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, TayDuOrders.FreeGame, null);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.True(TayDuGame.ReadShown(spin.Shown).Spin!.OpensFreeGame);

        var steps = await world.PlayOutAsync(player, 0, Ct);
        var free = steps.Where(step => step.Command == PlayCommand.FreeSpin).ToList();
        Assert.Equal(TayDuFree.Spins, free.Count);
        Assert.All(free.SkipLast(1), step => Assert.Equal(0, step.Paid));
        var game = TayDuGame.ReadShown(free[^1].Shown).After.Free!;
        Assert.Equal(FiftyBet.Pay(game.RawCoins * game.Multiplier), free[^1].Paid);
        Assert.True(free[^1].Finished);

        // The paid spin's transaction, the last free spin's when it pays, a pop's if the spin opened Tiệc Bàn Đào too: none for the middle.
        var paying = steps.Count(step => step.Paid > 0);
        Assert.Equal(1 + paying, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(Funds - Bet + spin.Paid + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1 + paying, await world.AssertBooksBalanceAsync());
        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Cc30Slot", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task The_last_free_spin_killed_anywhere_applies_nothing_and_the_same_command_pays_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TayDuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // A free game that wins: the order again until its seven middle spins have won something to pay at the last.
        Cc30OpenSession open;
        while (true)
        {
            await world.OrderAsync(player, TayDuOrders.FreeGame, null);
            await world.SpinAsync(player, Fifty, Ct);
            while ((open = (await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct))!) is { Next: PlayCommand.MiniGame })
            {
                Assert.NotNull((await world.StepAsync(player, PlayCommand.MiniGame, world.ArgumentFor(open, 0), Ct)).Played);
            }

            while (TayDuGame.Read(open.State).Free!.Left > 1)
            {
                Assert.Equal(0, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Played!.Paid);
                open = (await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct))!;
            }

            if (TayDuGame.Read(open.State).Free!.RawCoins > 0)
            {
                break;
            }

            await world.PlayOutAsync(player, 0, Ct);
        }

        var balance = await world.BalanceAsync(player.Main, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var order = new Cc30StepOrder(TayDuGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.FreeSpin, 0);
        db.Ledger.FaultInjector = fault.InjectAsync;
        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.AdvanceAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct))!.Version);
        }

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The last free spin never reached {point}.");
        var played = (first ?? await world.Store.AdvanceAsync(order, Ct)).Played!;
        var sentAgain = (await world.Store.AdvanceAsync(order, Ct)).Played!;
        var game = TayDuGame.ReadShown(played.Shown).After.Free!;
        Assert.Equal((open.Version + 1, true), (played.Version, played.Finished));
        Assert.Equal(FiftyBet.Pay(game.RawCoins * game.Multiplier), played.Paid);
        Assert.Equal((played.Version, Canonical(played.Shown), played.Paid), (sentAgain.Version, Canonical(sentAgain.Shown), sentAgain.Paid));
        Assert.Equal(balance + played.Paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Null(await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [InlineData(JackpotTier.Minor)]
    [InlineData(JackpotTier.Grand)]
    public async Task Tiec_ban_dao_pops_its_pool_whole_and_the_house_only_puts_it_back_at_its_seed(JackpotTier tier)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TayDuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, TayDuOrders.Peaches, tier);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(PlayCommand.MiniGame, (await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct))!.Next);

        var seed = TayDuGame.Pools.Seed(tier, FiftyBet);
        var pool = await world.PoolAsync(5, tier, Ct);
        Assert.Equal(seed + TayDuGame.Pools.Contribution(tier, FiftyBet), pool);
        var steps = new List<Cc30SlotPlayed>();
        long houseMove = 0;
        while (await world.Store.OpenSessionOfAsync(player.Id, TayDuGame.Gid, Ct) is { } open)
        {
            var house = await world.HouseAsync(Ct);
            var played = (await world.StepAsync(player, open.Next, world.ArgumentFor(open, 0), Ct)).Played!;
            steps.Add(played);
            if (played.JackpotTier is not null)
            {
                houseMove = await world.HouseAsync(Ct) - house;
            }
        }

        var pop = Assert.Single(steps, step => step.JackpotTier is not null);
        Assert.Equal((tier, pool, 0L, 0L), (pop.JackpotTier!.Value, pop.JackpotWon, pop.Boost, pop.Won));
        Assert.Equal(pool, pop.Paid);
        Assert.Equal(-seed, houseMove);
        Assert.All(steps.Where(step => step.Command == PlayCommand.MiniGame && step != pop), step => Assert.Equal(0, step.Paid));
        Assert.Equal(seed, await world.PoolAsync(5, tier, Ct));

        var paying = steps.Count(step => step.Paid > 0);
        Assert.Equal(1 + paying, await world.TransactionsAsync(spin.SessionId));
        Assert.Equal(Funds - Bet + spin.Paid + steps.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1 + paying, await world.AssertBooksBalanceAsync());
        var report = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Cc30Slot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Picks_out_of_turn_twice_or_past_the_board_are_refused_and_one_sent_again_is_answered_from_its_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TayDuGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, TayDuOrders.Peaches, JackpotTier.Major);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 10, Ct)).Refusal);
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        var command = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.MiniGame, 4, Ct, command)).Played!;
        var again = (await world.StepAsync(player, PlayCommand.MiniGame, 4, Ct, command)).Played!;
        Assert.Equal((2, Canonical(first.Shown)), (again.Version, Canonical(again.Shown)));
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 4, Ct)).Refusal);

        // The pick that pops, sent again, pops nothing more.
        var steps = await world.PlayOutAsync(player, 0, Ct);
        var pop = steps.Single(step => step.JackpotTier is not null);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var resent = await world.Store.AdvanceAsync(new Cc30StepOrder(TayDuGame.Gid, player.Id, pop.CommandId, PlayCommand.MiniGame, 1), Ct);
        Assert.Equal((pop.Version, pop.JackpotWon), (resent.Played!.Version, resent.Played.JackpotWon));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        await world.AssertBooksBalanceAsync();
    }

    // A step's frame as the version reads it back: the column is jsonb, which keeps its keys in its own order.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(TayDuGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);
}

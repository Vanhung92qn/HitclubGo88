using Games.Slots.Cc30;
using Games.Slots.LanSinh;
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
/// Lân Sinh's Lì Xì Phát Lộc through the family's money path (docs/THIET-KE-SLOT-CC30-WAYS.md §3; THIET-KE-SLOT-CC30.md §5) on real
/// PostgreSQL, the store as it is: a pick that reveals moves no money; the third of a tier pops its pool whole, the house adds the two
/// extras and puts the pool back at its seed, all in the pick's own balanced transaction; picks out of turn, twice or past the board
/// are refused with nothing written; one pick once, however often it is sent; killed anywhere, nothing applied. The Lân of a bet level
/// moves in the transaction of the step that shows the Wilds.
/// </summary>
public sealed class LanSinhSessionStoreTests(PostgresFixture fixture)
{
    // "50": a coin of 1,000, 20,000 a spin.
    private const string Fifty = "50";
    private const long Bet = 20_000;
    private const long Funds = 1_000_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Theory]
    [InlineData(JackpotTier.Mini)]
    [InlineData(JackpotTier.Grand)]
    public async Task Li_xi_pops_its_pool_whole_and_the_house_adds_two_extras_in_the_picks_balanced_transaction(JackpotTier tier)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LanSinhGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, LanSinhOrders.Envelopes, tier);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(PlayCommand.MiniGame, (await world.Store.OpenSessionOfAsync(player.Id, LanSinhGame.Gid, Ct))!.Next);

        var seed = LanSinhGame.Pools.Seed(tier, LanSinhGame.Ladder.Of(Fifty)!.Value);
        var pool = await world.PoolAsync(5, tier, Ct);
        Assert.Equal(seed + LanSinhGame.Pools.Contribution(tier, LanSinhGame.Ladder.Of(Fifty)!.Value), pool);
        // Step by step: the house's move over the pick that pops is the two extras and the pool's way back to its seed.
        var steps = new List<Cc30SlotPlayed>();
        long houseMove = 0;
        while (await world.Store.OpenSessionOfAsync(player.Id, LanSinhGame.Gid, Ct) is { } open)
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
        Assert.Equal((tier, pool, 2 * LuckyEnvelopes.ExtraOf(tier) * 1_000L, 0L), (pop.JackpotTier!.Value, pop.JackpotWon, pop.Boost, pop.Won));
        Assert.Equal(pool + pop.Boost, pop.Paid);
        Assert.Equal(-(pop.Boost + seed), houseMove);
        Assert.All(steps.Where(step => step.Command == PlayCommand.MiniGame && step != pop), step => Assert.Equal(0, step.Paid));
        Assert.Equal(seed, await world.PoolAsync(5, tier, Ct));

        // Every step that paid has its own transaction, the pick that pops one of them.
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
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LanSinhGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(Cc30SlotRefusal.NoSession, (await world.StepAsync(player, PlayCommand.MiniGame, 0, Ct)).Refusal);

        await world.OrderAsync(player, LanSinhOrders.Envelopes, JackpotTier.Major);
        var spin = await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.FreeSpin, 0, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 12, Ct)).Refusal);
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, -1, Ct)).Refusal);
        Assert.Equal([1], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        var command = Cc30SlotWorld.NewCommandId();
        var first = (await world.StepAsync(player, PlayCommand.MiniGame, 7, Ct, command)).Played!;
        var again = (await world.StepAsync(player, PlayCommand.MiniGame, 7, Ct, command)).Played!;
        Assert.Equal((2, Canonical(first.Shown)), (again.Version, Canonical(again.Shown)));
        Assert.Equal(Cc30SlotRefusal.OutOfTurn, (await world.StepAsync(player, PlayCommand.MiniGame, 7, Ct)).Refusal);
        Assert.Equal([1, 2], (await world.VersionsAsync(spin.SessionId)).AsEnumerable());

        // The pick that pops, sent again, pops nothing more.
        var steps = await world.PlayOutAsync(player, 0, Ct);
        var pop = steps.Single(step => step.JackpotTier is not null);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var transactions = await world.TransactionsAsync(spin.SessionId);
        var resent = await world.Store.AdvanceAsync(new Cc30StepOrder(LanSinhGame.Gid, player.Id, pop.CommandId, PlayCommand.MiniGame, 0), Ct);
        Assert.Equal((pop.Version, pop.JackpotWon, pop.Boost), (resent.Played!.Version, resent.Played.JackpotWon, resent.Played.Boost));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync(spin.SessionId));
        await world.AssertBooksBalanceAsync();
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task The_pick_that_pops_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LanSinhGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, LanSinhOrders.Envelopes, JackpotTier.Grand);
        await world.SpinAsync(player, Fifty, Ct);

        // Every pick before the third GRAND reveals and pays nothing.
        Cc30OpenSession open;
        while (true)
        {
            open = (await world.Store.OpenSessionOfAsync(player.Id, LanSinhGame.Gid, Ct))!;
            var state = LanSinhGame.Read(open.State).Envelopes!;
            if (state.Opened.Count == state.Board.Reveals.Count - 1)
            {
                break;
            }

            Assert.NotNull((await world.StepAsync(player, PlayCommand.MiniGame, state.Closed[0], Ct)).Played);
        }

        var balance = await world.BalanceAsync(player.Main, Ct);
        var pool = await world.PoolAsync(5, JackpotTier.Grand, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var order = new Cc30StepOrder(LanSinhGame.Gid, player.Id, Cc30SlotWorld.NewCommandId(), PlayCommand.MiniGame, world.ArgumentFor(open, 0));
        db.Ledger.FaultInjector = fault.InjectAsync;
        Cc30SlotResult? first = null;
        try
        {
            first = await world.Store.AdvanceAsync(order, Ct);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(pool, await world.PoolAsync(5, JackpotTier.Grand, Ct));
            Assert.Equal(open.Version, (await world.Store.OpenSessionOfAsync(player.Id, LanSinhGame.Gid, Ct))!.Version);
        }

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The pick that pops never reached {point}.");
        var played = (first ?? await world.Store.AdvanceAsync(order, Ct)).Played!;
        var sentAgain = (await world.Store.AdvanceAsync(order, Ct)).Played!;
        Assert.Equal((open.Version + 1, JackpotTier.Grand, pool), (played.Version, played.JackpotTier!.Value, played.JackpotWon));
        Assert.Equal((played.Version, Canonical(played.Shown)), (sentAgain.Version, Canonical(sentAgain.Shown)));
        Assert.Equal(balance + pool + 1_000_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(20_000_000, await world.PoolAsync(5, JackpotTier.Grand, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_bet_levels_lan_gathers_in_the_steps_transaction_and_li_xi_empties_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LanSinhGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var gathered = 0;
        for (var session = 0; session < 40; session++)
        {
            var spin = await world.SpinAsync(player, Fifty, Ct);
            var steps = new List<Cc30SlotPlayed> { spin };
            steps.AddRange(await world.PlayOutAsync(player, 0, Ct));
            foreach (var step in steps.Where(step => step.Command != PlayCommand.MiniGame))
            {
                var shown = LanSinhGame.ReadShown(step.Shown).Spin!;
                gathered = shown.Envelopes ? 0 : gathered + shown.Wilds;
            }

            Assert.Equal(gathered, await LanAsync(db, player, 5));
        }

        Assert.True(gathered > 0, "Forty sessions showed no Wild: the test saw nothing gathered.");
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = 330 AND bet_level <> 5"));

        // Lì Xì empties the level's Lân in the spin that opens it; another level's stays as it was.
        await world.SpinAsync(player, "60", Ct);
        await world.PlayOutAsync(player, 0, Ct);
        var other = await LanAsync(db, player, 6);
        await world.OrderAsync(player, LanSinhOrders.Envelopes, JackpotTier.Mini);
        await world.SpinAsync(player, Fifty, Ct);
        Assert.Equal(0, await LanAsync(db, player, 5));
        Assert.Equal(other, await LanAsync(db, player, 6));
        await world.PlayOutAsync(player, 0, Ct);
    }

    private static async Task<int> LanAsync(TestDatabase db, TestPlayer player, int betLevel)
    {
        var state = await db.ScalarAsync<string?>(
            $"SELECT state::text FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = 330 AND bet_level = {betLevel}");
        return state is null ? 0 : LanSinhGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [betLevel] = state }), betLevel).Wilds;
    }

    // A step's frame as the version reads it back: the column is jsonb, which keeps its keys in its own order.
    private static string Canonical(string shown) => System.Text.Json.JsonSerializer.Serialize(LanSinhGame.ReadShown(shown), Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);
}

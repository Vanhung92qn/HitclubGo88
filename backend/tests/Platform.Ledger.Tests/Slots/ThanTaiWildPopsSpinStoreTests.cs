using Games.Slots;
using Games.Slots.ThanTai;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// Thần Tài WildPops' five Wilds settled where its spin settles (docs/cong/SO-LUAT-NHOM-A.md §22; lead, 2026-12-15), on real PostgreSQL
/// through the RUNTIME role. Five Wilds pay 8,000 line stakes from the house while the jackpot would pay no more than that. Above it,
/// they take the jackpot in place of their pay: one pop, the pool back to its seed, the books even. The jackpot is read under the
/// spin's lock, so of two spins racing for it one takes it and the other finds it back at its seed. A bot never takes it, and an
/// order asked again tells the same lines. The pool grows only as spins grow it: bot spins at full contribution.
/// </summary>
public sealed class ThanTaiWildPopsSpinStoreTests(PostgresFixture fixture)
{
    private const short Game = SlotMachines.ThanTaiWildPopsGid;
    private const long Stake = 100;
    private const long Funds = 100_000_000;
    private const long Seed = 5_000 * Stake;
    private const long FiveWilds = 8_000 * Stake;

    /// <summary>Line 0, the middle row, five Wilds; the rows above and below Q K J J J, which pay nothing.</summary>
    private static readonly short[] FiveWildsGrid =
    [
        ThanTaiGrid.Queen, ThanTaiGrid.King, ThanTaiGrid.Jack, ThanTaiGrid.Jack, ThanTaiGrid.Jack,
        ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild,
        ThanTaiGrid.Queen, ThanTaiGrid.King, ThanTaiGrid.Jack, ThanTaiGrid.Jack, ThanTaiGrid.Jack,
    ];

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Five_wilds_are_the_house_s_8000_up_to_a_jackpot_of_8000_and_above_it_they_take_the_jackpot_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var books = await world.BooksAsync();

        // (a) The first spin brings the pool to its seed: a pop would pay 500,001, so the house pays the 8,000.
        var first = await FiveWildsAsync(world, player);
        Assert.False(first.Jackpot);
        Assert.Equal([new LineWin(0, FiveWilds, Jackpot: false)], first.Lines);
        Assert.Equal(FiveWilds, first.Won);
        Assert.Equal(Seed + 1, await world.PoolAsync(Game, Stake, Ct));

        // (b) Bots grow it to 799,999: with this spin's 1 a pop would pay 800,000, no more than the 8,000. The house pays.
        await GrowAsync(world, bot, 799_999 - (Seed + 1));
        Assert.Equal(799_999, await world.PoolAsync(Game, Stake, Ct));
        var level = await FiveWildsAsync(world, player);
        Assert.False(level.Jackpot);
        Assert.Equal(FiveWilds, level.Won);
        Assert.Equal(0, level.JackpotWon);
        Assert.Equal(FiveWilds, await world.PoolAsync(Game, Stake, Ct));

        // (c) Now a pop pays 800,001: the line takes the jackpot in place of its pay, the house brings the pool back to its seed.
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var order = await FiveWildsOrderAsync(world, player);
        var popped = (await world.Store.SpinAsync(order, Ct)).Taken!;
        Assert.True(popped.Jackpot);
        Assert.Equal([new LineWin(0, 0, Jackpot: true)], popped.Lines);
        Assert.Equal(0, popped.Won);
        Assert.Equal(FiveWilds + 1, popped.JackpotWon);
        Assert.Equal(balance - Stake + FiveWilds + 1, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(Seed, await world.PoolAsync(Game, Stake, Ct));
        Assert.Equal(
            $"0|{FiveWilds + 1}|1",
            await db.ScalarAsync<string>($"SELECT won || '|' || jackpot_won || '|' || cardinality(paid_lines) FROM game.slot_spin WHERE id = {popped.SpinId}"));

        // (g) Asked again, the order tells the same spin: the line took the jackpot, the money moved once.
        var again = (await world.Store.SpinAsync(order, Ct)).Taken!;
        Assert.Equal(popped.SpinId, again.SpinId);
        Assert.Equal(popped.Lines, again.Lines);
        Assert.Equal((popped.Won, popped.JackpotWon), (again.Won, again.JackpotWon));
        Assert.Equal(balance - Stake + FiveWilds + 1, await world.Players.BalanceAsync(player.Main, Ct));

        // (e) An operator's pop lays a line of Jackpots: it pops as ever, the pool at its seed with this spin's 1.
        await world.OrderAsync(player, Game, null, Ct);
        var forced = (await world.SpinAsync(player, Game, Stake, SlotWorld.OneLine, Ct)).Taken!;
        Assert.True(forced.Jackpot);
        Assert.Equal(Seed + 1, forced.JackpotWon);

        Assert.Equal(books, await world.BooksAsync());
        await ReconcilesAsync(db);
    }

    [Fact]
    public async Task Two_spins_racing_for_the_jackpot_one_takes_it_and_the_other_finds_it_back_at_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await world.BotAsync(Funds, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();

        // The bots' first spin brings the seed: 800,000 in the pool, so the spin that locks it first finds a pop of 800,001.
        await GrowAsync(world, bot, FiveWilds - Seed);
        Assert.Equal(FiveWilds, await world.PoolAsync(Game, Stake, Ct));
        var orders = new[] { await FiveWildsOrderAsync(world, first), await FiveWildsOrderAsync(world, second) };

        // The jackpot held as another spin of it would hold it: both spins start, and both queue on a lock, before either reads it.
        var jackpot = await db.ScalarAsync<long>(
            $"SELECT id FROM ledger.account WHERE kind = {(short)AccountKind.SlotJackpot} AND owner_id = {await world.PoolIdAsync(Game, Stake)}");
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await holder.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT 1 FROM ledger.account WHERE id = {jackpot} FOR UPDATE", holder, holding))
        {
            await hold.ExecuteScalarAsync(Ct);
        }

        var racing = orders.Select(order => Task.Run(() => world.Store.SpinAsync(order, Ct), Ct)).ToArray();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (await db.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < 2)
        {
            Assert.True(DateTime.UtcNow < until, "the two spins never queued on a lock");
            await Task.Delay(50, Ct);
        }

        await holding.CommitAsync(Ct);
        var taken = await Task.WhenAll(racing).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var spins = taken.Select(result => result.Taken!).ToArray();
        var pop = Assert.Single(spins, spin => spin.Jackpot);
        var paid = Assert.Single(spins, spin => !spin.Jackpot);
        Assert.Equal(FiveWilds + 1, pop.JackpotWon);
        Assert.Equal(0, pop.Won);
        Assert.Equal([new LineWin(0, FiveWilds, Jackpot: false)], paid.Lines);
        Assert.Equal(0, paid.JackpotWon);
        Assert.Equal(Seed + 1, await world.PoolAsync(Game, Stake, Ct));
        Assert.Equal(books, await world.BooksAsync());
        await ReconcilesAsync(db);
    }

    [Fact]
    public async Task A_bot_s_five_wilds_keep_their_8000_whatever_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await world.BotAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await GrowAsync(world, bot, FiveWilds - Seed);

        // Every cell a Wild: on its one line the bot's draw is five Wilds, which is no pop, so it stands; a player's would take 800,001.
        var allWilds = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new Zero(), SlotWorld.SignUpClosed);
        var order = await world.SpinOrderAsync(bot, Game, Stake, SlotWorld.OneLine, Ct) with { Bot = new SlotBotTerms(1) };
        var spun = (await allWilds.SpinAsync(order, Ct)).Taken!;

        Assert.Equal(Enumerable.Repeat(ThanTaiGrid.Wild, 15), spun.Symbols);
        Assert.False(spun.Jackpot);
        Assert.Equal([new LineWin(0, FiveWilds, Jackpot: false)], spun.Lines);
        Assert.Equal(FiveWilds, spun.Won);
        Assert.Equal(FiveWilds + 1, await world.PoolAsync(Game, Stake, Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    private static async Task<SlotWorld> WorldAsync(TestDatabase db)
    {
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(Game, Ct);
        return world;
    }

    private static async Task<SlotSpinOrder> FiveWildsOrderAsync(SlotWorld world, TestPlayer player)
    {
        await world.OrderAsync(player, Game, FiveWildsGrid, Ct);
        return await world.SpinOrderAsync(player, Game, Stake, SlotWorld.OneLine, Ct);
    }

    private static async Task<SlotSpinTaken> FiveWildsAsync(SlotWorld world, TestPlayer player) =>
        (await world.Store.SpinAsync(await FiveWildsOrderAsync(world, player), Ct)).Taken!;

    /// <summary>
    /// Bot spins of every line putting this much in the pool, a whole bet (2,500) at most a spin. A bot's draw never pops, so the pool only
    /// grows; the first spin of a pool also brings its seed.
    /// </summary>
    private static async Task GrowAsync(SlotWorld world, TestPlayer bot, long amount)
    {
        while (amount > 0)
        {
            var contribution = Math.Min(amount, Stake * EveryLine.Length);
            var order = await world.SpinOrderAsync(bot, Game, Stake, EveryLine, Ct) with { Bot = new SlotBotTerms(contribution) };
            var spun = (await world.Store.SpinAsync(order, Ct)).Taken!;
            Assert.False(spun.Jackpot);
            amount -= contribution;
        }
    }

    private static async Task ReconcilesAsync(TestDatabase db)
    {
        // A threshold no test reaches: no relay runs here, and the outbox fills with the spins' balance changes.
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>Draws the first symbol of every bag: a Wild on every cell of Thần Tài WildPops.</summary>
    private sealed class Zero : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}

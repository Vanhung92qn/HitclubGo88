using System.Globalization;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The mini slots' spins in the ledger compaction and the statistics (V171): over 30 days a spin goes whole, with its one
/// transaction, each game's newest kept. Not one balance moves, jackpots included, and not one player's lifetime changes by a
/// coin; and a jackpot still explains itself once the spins that fed it are gone.
/// </summary>
public sealed class SlotCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Spins_over_thirty_days_go_whole_each_games_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var player = await slots.Players.PlayerAsync(10_000_000, Ct);

        // A loss, a win and a pop, whose nets take all three shapes of a position; and a pop's top-up on the jackpot.
        await slots.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await slots.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);
        await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await slots.OrderAsync(player, MiniPokerMachine.Gid, null, Ct);
        await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        var newestPoker = (await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.SpinId;

        await slots.OrderAsync(player, KimCuongClassicMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);
        await slots.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        var newestKim = (await slots.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct)).Taken!.SpinId;

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{player.Id} 199 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotSpin);
        Assert.Equal("slots", compacted.Game);
        Assert.Equal(4L, compacted.Rounds);
        Assert.Equal(4L, compacted.RowsDeleted["game.slot_spin"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only each game's newest spin is left, with its one transaction.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{newestPoker},{newestKim}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.slot_spin"));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotSpin}"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// A spin's order asked again once the compaction took the spin (B5, THIET-KE-P7B §3): its key (sl:spin:&lt;request&gt;) and its
    /// row's unique keys went with it, so the claim succeeds and the row fits again under its old id — the spin would be charged and
    /// drawn a second time. The transaction sees that a batch of spins reached the id and refuses: nothing written. A new order spins.
    /// </summary>
    [Fact]
    public async Task A_spin_asked_again_after_its_compaction_is_refused_and_moves_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var slots = await SlotWorld.CreateAsync(db, Ct);
        var player = await slots.Players.PlayerAsync(10_000_000, Ct);
        var first = await slots.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        Assert.NotNull((await slots.Store.SpinAsync(first, Ct)).Taken);
        var newest = (await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.SpinId;
        await world.AgeAsync(Forty);
        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT id FROM game.slot_spin"));
        var balances = await world.BalancesAsync();
        var transactions = await world.TransactionsAsync();

        var again = await slots.Store.SpinAsync(first, Ct);

        Assert.Equal(SlotSpinRefusal.Compacted, again.Refusal);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT id FROM game.slot_spin"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // A new order's id is past every one the compaction took: it spins.
        Assert.NotNull((await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken);
    }
}

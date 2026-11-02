using System.Globalization;
using Games.Slots.KimCuong;
using Games.Slots.MiniPoker;
using Platform.Core.Ledger;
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

        await slots.OrderAsync(player, KimCuongMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);
        await slots.SpinAsync(player, KimCuongMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        var newestKim = (await slots.SpinAsync(player, KimCuongMachine.Gid, 100, SlotWorld.TwentyLines, Ct)).Taken!.SpinId;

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
}

using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The big slots in the ledger compaction and the statistics (V221): over 30 days a spin goes whole as the mini slots' do - a free
/// spin and a bonus round's included - and an X2 gamble that ended goes with its picks, its transactions and its escrow, each
/// game's newest gamble kept and one that plays never taken. Not one balance moves and not one player's lifetime changes by a
/// coin; the books, the free spins and the gambles left reconcile as before.
/// </summary>
public sealed class BigSlotCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Spins_and_gambles_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var session = await BigSlotSession.PlayAsync(db, Ct);
        // A second player's gamble, ended and newer than the one that plays: the newest of the game, kept; the one that plays is
        // no longer the newest, and still never taken.
        var later = await BigSlotSession.PlayAsync(db, Ct);
        Assert.NotNull(await later.Gambles.CollectAsync(later.Player.Id, BigSlotSession.Game, SlotGambleCollector.Player, Ct));
        var newestSpin = await db.ScalarAsync<long>("SELECT max(id) FROM game.slot_spin WHERE game_id = 204");

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{session.Player.Id} 204 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var spins = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotSpin);
        Assert.Equal(11L, spins.Rounds);
        var gambles = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SlotGamble);
        Assert.Equal("x2", gambles.Game);
        // Both players' collected and lost gambles; the newest - the second player's, collected - stays, and so does the one that plays.
        Assert.Equal(4L, gambles.Rounds);
        Assert.Equal(4L, gambles.RowsDeleted["game.slot_gamble"]);
        Assert.Equal(6L, gambles.RowsDeleted["game.slot_gamble_step"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{session.Playing},{later.Playing}"),
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.slot_gamble"));
        Assert.Equal(newestSpin, await db.ScalarAsync<long>("SELECT max(id) FROM game.slot_spin WHERE game_id = 204"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE game_id = 204"));
        // The escrows left are the gambles' left: the one that plays holds its credit, the newest is empty.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{session.Playing}:297000,{later.Playing}:0"),
            await db.ScalarAsync<string>($"SELECT string_agg(owner_id || ':' || balance, ',' ORDER BY owner_id) FROM ledger.account WHERE kind = {(short)AccountKind.SlotGambleEscrow}"));
        Assert.Equal(
            await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotGamble} AND reference_id IN ({session.Playing}, {later.Playing})"),
            await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotGamble}"));

        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        // Forty days on, the gamble that plays was swept by nobody here: told, and told alone, as an operational check.
        Assert.Equal([session.Playing], report.Violations.Where(v => v.Check == ReconciliationCheck.SlotGambleNotLeftBehind).Select(v => v.Subject ?? 0));
    }
}

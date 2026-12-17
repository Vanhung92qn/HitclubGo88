using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// P7b over a card round the house paid into (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.6 item 6; §18.4 row 8): nothing of the compaction
/// changed for it — the batch records every account its transactions touched, the house's capital among them, and what it records sums
/// to zero; the players' main accounts moved as their positions say (the net already holds the bonus). No balance moves, and every
/// check of the books stays clean, before and after.
/// </summary>
public sealed class CardTableHousePaidCompactionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_the_house_paid_into_is_compacted_with_the_house_capital_recorded_and_the_books_stay_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, housePays: true);
        Assert.Equal(3_000L, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {world.HoldRound}"));
        Assert.Empty(await world.BooksViolationsAsync());
        await world.RollUpAsync();
        // The closed table goes in the run, after its round (kind 3): not a candidate before (as CardTableCompactionTests' first).
        Assert.DoesNotContain(world.HoldClosed, await world.CandidatesAsync());
        var balances = await world.BalancesAsync();

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Equal(1L, summary.Compacted.Single(k => k.ReferenceKind == LedgerReferenceKind.TableRound).Rounds);
        Assert.Null(Assert.IsType<CompactedTables>(summary.Tables).Failed);
        Assert.Equal("0 0 0 0 0", await world.RowsOfAsync(world.HoldClosed));
        Assert.Equal(balances, await world.BalancesAsync());

        // What each account of the round lost and gained, to the coin: the mains their hold and their hold and net back (Dan's net
        // holds the 3,000), the stacks their hold in and out, the rake on its pending account, the house's capital its 3,000.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture,
                $"1/{world.Cid!.Id}:100000/106860 1/{world.Dan!.Id}:100000/96000 3/{world.Cid.Id}:100000/100000 3/{world.Dan.Id}:100000/100000 31:3000/0 32:0/140"),
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(a.kind || CASE WHEN a.kind IN (31, 32) THEN '' ELSE '/' || a.owner_id END || ':' || c.debited || '/' || c.credited,
                                  ' ' ORDER BY a.kind, a.owner_id)
                  FROM ledger.compaction_account AS c
                  JOIN ledger.compaction_batch AS b ON b.id = c.batch_id AND b.reference_kind = {LedgerReferenceKind.TableRound}
                  JOIN ledger.account AS a ON a.id = c.account_id
                 WHERE c.game_id = {Tables.CardTableWorld.Game}
                """));
        Assert.Empty(await world.BooksViolationsAsync());
    }
}

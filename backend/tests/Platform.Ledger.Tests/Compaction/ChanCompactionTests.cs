using System.Globalization;
using Games.Chan;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Chan;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Chắn's rounds in the ledger compaction and the statistics (V321, docs/THIET-KE-CHAN.md §11): over 30 days they go whole — their moves,
/// seats, every ledger transaction that names them and their escrow — and the game's newest is kept; an empty escrow of a round never written
/// (a hold refused under its lock) is swept. Not one balance moves and not one player's lifetime changes by a coin when the detail goes. A request
/// sent again after its round was compacted is refused and moves no money.
/// </summary>
public sealed class ChanCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chan_rounds_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var chan = await ChanWorld.CreateAsync(db, Ct);

        // A win as dealt (paid, raked), a draw by the clock (every hold back), a void; then the newest, at another table — kept.
        var (owner, other, won) = await ChanRounds.HeavenWinAsync(chan, 2, 1_000);
        var drawn = await ChanRounds.DrawnAsync(chan, 2, 2_000);
        var voided = await ChanRounds.VoidedAsync(chan, 2, 5_000);
        var (_, _, newest) = await ChanRounds.HeavenWinAsync(chan, 1, 1_000);
        var orphan = await db.Ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, newest + 1_000, Ct);
        var moves = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM game.chan_move WHERE round_id IN ({won}, {drawn}, {voided})"));
        Assert.True(moves > 20, $"{moves} moves");
        var seatMoves = await SeatMovesAsync(db, won, drawn, voided);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();

        // The winner: 4 × 1,000 less 2 % — its hold of 20,000 back with 3,920; the loser its 4,000 lost.
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{owner.Id} 408 1 0 20000 0 0 3920 0 80 1000"), lifetimes);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{other.Id} 408 1 0 20000 0 0 0 4000 0 1000"), lifetimes);
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.True(summary.OrphanEscrowsSwept >= 1);
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.ChanRound);
        Assert.Equal("chan", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.chan_round"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.chan_round_seat"]);
        Assert.Equal(moves, compacted.RowsDeleted["game.chan_move"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the three compacted, nor the orphan.
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.chan_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.ChanRound} AND reference_id <> {newest}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.ChanRoundEscrow} AND (owner_id IN ({won}, {drawn}, {voided}) OR id = {orphan})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.ChanRoundEscrow} AND owner_id = {newest}
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request that names a compacted round, sent again exactly: the seat's moves at its table under the client's command ids,
        // the clock's turns, the settlements (chan:settle:{round}) and the void (chan:void:{round}) — each finds no round, and moves
        // nothing. The hold is not among them: it draws its round's id inside the call (chan:hold:{round}), so the same hold again is a
        // new round, rightly, not a duplicate.
        var transactions = await world.TransactionsAsync();
        var written = await world.WrittenAccountsAsync();
        Assert.Equal(4, seatMoves.Count);
        foreach (var (table, player, command, move) in seatMoves)
        {
            Assert.Equal(ChanMoveOutcome.NotPlaying, (await chan.Store.MoveAsync(table, player, command, MoveText.Parse(move), Ct)).Outcome);
        }

        Assert.Equal((false, false), await chan.Store.TickAsync(won, Ct));
        Assert.Equal((false, false), await chan.Store.TickAsync(drawn, Ct));
        Assert.False(await chan.Store.SettleAsync(won, Ct));
        Assert.False(await chan.Store.SettleAsync(drawn, Ct));
        Assert.False(await chan.Store.VoidAsync(voided, Ct));

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(written, await world.WrittenAccountsAsync());
        // Not even an empty escrow: the settlement and the void read their round before they open an account, and a move moves no money.
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>The seats' moves of the rounds as the store took them: the table, the player, the command id, the move.</summary>
    private static async Task<List<(long Table, long Player, string Command, string Move)>> SeatMovesAsync(TestDatabase db, params long[] rounds)
    {
        var moves = new List<(long, long, string, string)>();
        await using var command = db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT r.table_id, m.player_id, m.command_id, m.move
              FROM game.chan_move AS m JOIN game.chan_round AS r ON r.id = m.round_id
             WHERE m.round_id IN ({string.Join(", ", rounds)}) AND m.kind = {ChanMoveRow.ByPlayer}
             ORDER BY m.round_id, m.seq
            """));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            moves.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3)));
        }

        return moves;
    }
}

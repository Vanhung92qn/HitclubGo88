using System.Globalization;
using Games.CoUp;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.CoUp;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Cờ Úp's rounds in the ledger compaction and the statistics (V331): over 30 days they go whole — with their moves, every ledger
/// transaction that names them and their escrow — and the game's newest is kept. Not one balance moves and not one player's lifetime
/// changes by a coin. The empty escrow a refused start leaves (opened before its transaction, the round never written) is swept. A request sent
/// again after its round was compacted is refused and moves no money.
/// </summary>
public sealed class CoUpCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Co_up_rounds_over_thirty_days_go_whole_with_their_moves_and_the_newest_stays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var coup = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await coup.LeaseAsync(Ct);

        // A checkmate played through the store and settled, a round voided after one move, and the newest — resigned, settled — kept.
        var game = RecordedGame.Find(r => r.End!.Reason == EndReason.Checkmate);
        var (_, mated, red, black) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        await coup.PlayAsync(red, black, game.Moves, Ct);
        Assert.True(await coup.Store.SettleAsync(lease, mated, Ct));

        var (_, voided, voidedRed, _) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await coup.Store.PlayAsync(voidedRed.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.True(await coup.Store.VoidAsync(voided, Ct));

        var (_, newest, resigner, _) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await coup.Store.ResignAsync(resigner.Id, Ct)).Done);
        Assert.True(await coup.Store.SettleAsync(lease, newest, Ct));

        var played = await MovesAsync(db, mated, voided);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Cờ Úp: game 402's rounds of the mated round's players and of the voided one's.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{red.Id} 402 1 0 "), StringComparison.Ordinal));
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{voidedRed.Id} 402 0 1 "), StringComparison.Ordinal));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.CoUpRound);
        Assert.Equal("coup", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.coup_round"]);
        Assert.Equal(game.Moves.Count + 1L, compacted.RowsDeleted["game.coup_move"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its moves, its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.coup_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_move WHERE round_id <> {newest}"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CoUpRound} AND reference_id <> {newest}
            """)));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CoUpRound}"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.CoUpRoundEscrow} AND owner_id IN ({mated}, {voided})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request that names a compacted round, sent again exactly: each move by its player under the client's command id, the
        // settlement (coup:settle:{round}) and the void (coup:void:{round}) — each finds no round in play, and moves nothing. The start is
        // not among them: it draws its round's id inside the call (coup:start:{round}), so the same start again is a new round, rightly,
        // not a duplicate.
        var transactions = await world.TransactionsAsync();
        var written = await world.WrittenAccountsAsync();
        Assert.Equal(game.Moves.Count + 1, played.Count);
        foreach (var (player, command, move) in played)
        {
            Assert.Equal(CoUpAnswer.Refused(CoUpRefusal.WrongPhase), await coup.Store.PlayAsync(player, move, command, Ct));
        }

        Assert.False(await coup.Store.SettleAsync(lease, mated, Ct));
        Assert.False(await coup.Store.VoidAsync(voided, Ct));

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(written, await world.WrittenAccountsAsync());
        // Not even an empty escrow: the settlement and the void read their round before they open an account, and a move moves no money.
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.DoesNotContain(report.Notices, n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal));
    }

    /// <summary>The rounds' moves as the store took them: the player, the command id, the move.</summary>
    private static async Task<List<(long Player, string Command, Move Move)>> MovesAsync(TestDatabase db, params long[] rounds)
    {
        var moves = new List<(long, string, Move)>();
        await using var command = db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT player_id, command_id, from_sq, to_sq FROM game.coup_move WHERE round_id IN ({string.Join(", ", rounds)}) ORDER BY round_id, ply
            """));
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            moves.Add((reader.GetInt64(0), reader.GetString(1), new Move(reader.GetInt16(2), reader.GetInt16(3))));
        }

        return moves;
    }

    /// <summary>
    /// 🔴 The arrangement is the round's secret (docs/THIET-KE-CO-UP.md §9): the roles that read rounds for the compaction and the statistics,
    /// and the admin's own, read its money only — the hosts' role reads it, and the owner of the admin page's two reads (Q18, V335: the page
    /// shows what the face-down pieces are; backoffice_app reaches it only through those functions).
    /// </summary>
    [Fact]
    public async Task The_roles_that_read_a_round_for_the_statistics_cannot_read_its_arrangement()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var role in new[] { "ledger_compactor", "result_setter", "jackpot_asker", "card_table_actor", "backoffice_app" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.coup_round', 'arrangement', 'SELECT')"), role);
        }

        foreach (var role in new[] { "ledger_compactor", "admin_board_reader" })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.coup_round', 'amount', 'SELECT')"), role);
        }

        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('platform_app', 'game.coup_round', 'arrangement', 'SELECT')"));
        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.coup_round', 'arrangement', 'SELECT')"));
    }

    [Fact]
    public async Task The_empty_escrow_a_refused_start_leaves_is_swept_by_the_next_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var coup = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await coup.LeaseAsync(Ct);
        const long Held = 10 * CoUpWorld.Stake;
        var (table, _, second) = await coup.PairedAsync(Held, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:coup:spend"), TransactionKind.Transfer, [new Posting(second.Main, -1), new Posting(house, 1)]),
            Ct);

        Assert.Equal(CoUpStart.ShortOfMoney, await coup.Store.StartRoundAsync(lease, table, Ct));
        const string Orphans = """
            SELECT count(*) FROM ledger.account AS a
             WHERE a.kind = 71 AND NOT EXISTS (SELECT 1 FROM game.coup_round AS r WHERE r.id = a.owner_id)
            """;
        Assert.Equal(1L, await db.ScalarAsync<long>(Orphans));
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, $"{summary.Verdict} {summary.Refusal}");
        Assert.True(summary.OrphanEscrowsSwept >= 1);
        Assert.Equal(0L, await db.ScalarAsync<long>(Orphans));
    }
}

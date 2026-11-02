using System.Globalization;
using Games.TrenDuoi;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TrenDuoi;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Trên Dưới's sessions in the ledger compaction and the statistics (V181): over 30 days they go whole, with their steps, the
/// admin's cards applied to them, every ledger transaction that names them and their escrow; the game's newest is kept. Not one
/// balance moves, jackpots included, and not one player's lifetime changes by a coin.
/// </summary>
public sealed class TrenDuoiCompactionTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 1_000;
    private const int NineOfSpades = 32;
    private const int TenOfSpades = 36;
    private const int EightOfSpades = 28;
    private const int AceOfSpades = 0;
    private const int AceOfHearts = 3;
    private const int AceOfClubs = 1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sessions_over_thirty_days_go_whole_the_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var lever = new TrenDuoiCardLever(db.App, new CryptoRandomSource(), labClosed: true, NullLogger<TrenDuoiCardLever>.Instance);
        var game = await TrenDuoiWorld.CreateAsync(db, Ct, lever: lever);

        // Won and stopped, on a card the admin set.
        var (winner, winnerWatch, stopped) = await game.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await using (var set = db.Admin.CreateCommand($"SELECT game.admin_set_trenduoi_card({winner.Id}, {EightOfSpades}::smallint, 'admin:tests', NULL)"))
        {
            await set.ExecuteNonQueryAsync(Ct);
        }

        await game.GuessAsync(stopped.SessionId, winner.Id, winnerWatch, Direction.Down, Ct);
        await game.StopAsync(stopped.SessionId, winner.Id, winnerWatch, Ct);

        // Lost.
        var (loser, loserWatch, lost) = await game.OpenAsync(Funds, Stake, NineOfSpades, EightOfSpades, Ct);
        await game.GuessAsync(lost.SessionId, loser.Id, loserWatch, Direction.Up, Ct);

        // Three aces, the jackpot paid, then lost: what the jackpot paid is all that came back.
        var (lucky, luckyWatch, popped) = await game.OpenAsync(Funds, Stake, AceOfSpades, AceOfHearts, Ct);
        game.Cards.Next(AceOfClubs, AceOfSpades);
        await game.GuessAsync(popped.SessionId, lucky.Id, luckyWatch, Direction.Down, Ct);
        var hit = (await game.GuessAsync(popped.SessionId, lucky.Id, luckyWatch, Direction.Down, Ct)).Step!;
        Assert.NotNull(hit.Jackpot);
        await game.GuessAsync(popped.SessionId, lucky.Id, luckyWatch, Direction.Down, Ct);
        await game.StopAsync(popped.SessionId, lucky.Id, luckyWatch, Ct);

        // The newest, ended too: kept.
        var (last, lastWatch, newest) = await game.OpenAsync(Funds, Stake, NineOfSpades, EightOfSpades, Ct);
        await game.GuessAsync(newest.SessionId, last.Id, lastWatch, Direction.Up, Ct);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{lucky.Id} 206 "), StringComparison.Ordinal));
        var pool = await game.PoolAsync(Stake, Ct);
        await world.AgeAsync(TimeSpan.FromDays(40));

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.TrenDuoiSession);
        Assert.Equal("trenduoi", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.trenduoi_session"]);
        Assert.True(compacted.RowsDeleted["game.trenduoi_step"] >= 8);
        Assert.Equal(1L, compacted.RowsDeleted["game.trenduoi_result_override"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(pool, await game.PoolAsync(Stake, Ct));

        Assert.Equal(newest.SessionId, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.trenduoi_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TrenDuoiSession} AND reference_id <> {newest.SessionId}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.TrenDuoiSessionEscrow} AND owner_id <> {newest.SessionId}
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // A move sent again after its session went moves nothing.
        Assert.Equal(TrenDuoiUnserved.Stale, (await game.Store.StopAsync(stopped.SessionId, winner.Id, winnerWatch, 1, Ct)).Unserved);
    }

    [Fact]
    public async Task The_roles_that_read_a_session_for_the_statistics_cannot_read_its_next_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var role in new[] { "ledger_compactor", "admin_board_reader" })
        {
            await using var command = db.Admin.CreateCommand(
                $"SELECT has_column_privilege('{role}', 'game.trenduoi_session', 'next_card', 'SELECT') OR has_column_privilege('{role}', 'game.trenduoi_session', 'auto_dir', 'SELECT')");
            Assert.False((bool)(await command.ExecuteScalarAsync(Ct))!, role);
        }
    }
}

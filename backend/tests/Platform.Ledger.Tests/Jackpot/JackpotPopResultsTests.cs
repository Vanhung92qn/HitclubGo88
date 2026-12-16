using Games.Aviator;
using Npgsql;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Jackpot;

/// <summary>
/// 🔴 A pop's results go in a smallint[] (game.jackpot_pop.results, V031) every game shares: a result it cannot hold is refused before
/// anything of the pop is written — never wrapped (an Aviator Classic crash of 119727 was written as -11345 before the check) — and the
/// largest it holds is written as it is. On a Sun Phung round, whose pop the generic close decides.
/// </summary>
public sealed class JackpotPopResultsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_result_a_smallint_cannot_hold_is_refused_before_anything_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorVersions.SunPhungGameId).AskAsync(AviatorVersions.SunPhungGameId, 0, "admin:owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        foreach (var result in new[] { short.MaxValue + 1, short.MinValue - 1, 119_727 })
        {
            await using var connection = await db.App.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CloseAsync(connection, transaction, round, [1, result]));
            Assert.Equal("results", refused.ParamName);

            // Nothing of the pop: still asked, no result, no share.
            Assert.Equal("1|", await ScalarAsync<string>(connection, transaction, $"SELECT status || '|' || coalesce(results::text, '') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
            Assert.Equal(0L, await ScalarAsync<long>(connection, transaction, "SELECT count(*) FROM game.jackpot_share"));
            await transaction.RollbackAsync(Ct);
        }

        // The largest a smallint holds, and the least, are written as they are.
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            Assert.Equal(JackpotPopStatus.Popped, (await CloseAsync(connection, transaction, round, [short.MaxValue, short.MinValue]))!.Status);
            Assert.Equal("2|{32767,-32768}", await ScalarAsync<string>(connection, transaction, $"SELECT status || '|' || results::text FROM game.jackpot_pop WHERE round_id = {round.Id}"));
            await transaction.RollbackAsync(Ct);
        }
    }

    // The round's close as a game with a guest on gate 0 and no wallet calls it, its result as given.
    private static Task<JackpotPop?> CloseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, AviatorRoundRecord round, IReadOnlyList<int> results) =>
        JackpotStore.CloseRoundWithinAsync(
            connection,
            transaction,
            AviatorVersions.SunPhungGameId,
            round.Id,
            round.Gn,
            walletStake: 0,
            anyWallet: false,
            new JackpotClose(30_000, new Dictionary<int, IReadOnlyList<JackpotStake>> { [AviatorRoundStore.JackpotGate] = [new JackpotStake(9_000_000_001, "Khách", 30_000)] }),
            _ => results,
            Ct);

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}

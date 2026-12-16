using Games.LoDe;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// The statements that read Lô Đề's LIVE draws with Siêu Tốc MD5's scheduled ones among them (status 0, V680) — the 2303 driver each
/// turn, the reconciler's escrow, paid and schedule checks — on a table shaped as production's grows: hundreds of thousands of ended
/// 302, 303 and 2303 draws, a handful live. V130's ix_lode_draw_live covers statuses 1 and 2 alone, and <c>status IN (0, 1, 2)</c> does not
/// imply it: without V680's ix_lode_draw_live_md5 they read the whole table. Under the settings a run plans with
/// (<see cref="ExplainedPlan.ReconcilerSettings"/>). Mutation: drop ix_lode_draw_live_md5 ⇒ the ended draws are read, red.
/// </summary>
public sealed class LoDeMd5PlanTests(PostgresFixture fixture)
{
    private const short Md5Game = 2303;

    /// <summary>Ended Lô Đề Nhanh draws (303, voided: no sheet to store), a minute apart over a month and more.</summary>
    private const int EndedNhanh = 300_000;

    /// <summary>Ended Lô Đề draws (302), thirty stations over a thousand days.</summary>
    private const int EndedLoDe = 30_000;

    /// <summary>Ended Siêu Tốc MD5 draws (2303, voided before their opening: no sheet, no commitment), the game the driver reads.</summary>
    private const int EndedMd5 = 100_000;

    /// <summary>What a statement over the live draws may read of game.lode_draw: the live ones, and some slack — far from the ended.</summary>
    private const double MostRead = 1_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_statements_over_live_draws_read_the_live_ones_and_not_the_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Md5Game, open: true, "the tests", "open for the tests", Ct));
        var md5 = new LoDeMd5Store(db.App);
        var lease = await world.LeaseAsync(Md5Game, cancellationToken: Ct);
        foreach (var stream in new[] { "1", "3", "5" })
        {
            Assert.NotNull(await md5.OpenAsync(lease, Plan(900, stream, TimeSpan.FromSeconds(-1)), new CryptoRandomSource(), leversOn: false, Ct));
        }

        for (var ahead = 1; ahead <= 10; ahead++)
        {
            Assert.NotNull(await md5.ScheduleAsync(Md5Game, Plan(900 + ahead, "1", TimeSpan.FromMinutes(ahead)), Ct));
        }

        await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        await SeedEndedAsync(db);
        Assert.Equal(EndedNhanh + EndedLoDe + EndedMd5 + 14L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_draw"));

        var limit = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = 20 };
        var plans = new Dictionary<string, ExplainedPlan>
        {
            ["the 2303 driver's turn"] = await ExplainedPlan.OfAsync(
                db.App, LoDeMd5Store.LiveDrawsSql, [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = Md5Game }], Ct),
            ["LoDeLiveDrawEscrowSql"] = await ExplainedPlan.OfAsync(db.App, LoDeReconciliation.LoDeLiveDrawEscrowSql, [limit], Ct),
            ["LoDeDrawPaidSql"] = await ExplainedPlan.OfAsync(db.App, LoDeReconciliation.LoDeDrawPaidSql, [limit], Ct),
            ["LoDeScheduleSql"] = await ExplainedPlan.OfAsync(db.App, LoDeReconciliation.LoDeScheduleSql, [limit], Ct),
        };

        var said = string.Join("; ", plans.Select(plan => $"{plan.Key}: {plan.Value.RowsRead("lode_draw")} draws read ({plan.Value.Scans})"));
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        Assert.All(plans, plan => Assert.True(plan.Value.RowsRead("lode_draw") <= MostRead, said));
    }

    /// <summary>The ended draws, written as the owner with the triggers off (assert-only; the CHECKs hold), then the table analyzed.</summary>
    private static async Task SeedEndedAsync(TestDatabase db)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using var seed = new NpgsqlCommand(
                $"""
                 SET LOCAL session_replication_role = replica;
                 INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status, closed_at, voided_at)
                 SELECT 303, '60', to_char(x.day, 'YYYYMMDD') || '-' || lpad(x.seq::text, 4, '0'), x.day, 1,
                        x.at, x.at + interval '1 minute', x.at + interval '78 seconds', 4, x.at + interval '1 minute', x.at + interval '78 seconds'
                   FROM generate_series(0, {EndedNhanh - 1}) AS n,
                        LATERAL (SELECT date '2026-01-01' + n / 9000 AS day, n % 9000 + 1 AS seq,
                                        timestamptz '2026-01-01 00:00+07' + n * interval '1 minute' AS at) AS x;
                 INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status, closed_at, voided_at)
                 SELECT 302, 'st' || n % 30, to_char(x.day, 'YYYYMMDD'), x.day, n % 3 + 1,
                        x.at, x.at + interval '1 hour', x.at + interval '2 hours', 4, x.at + interval '1 hour', x.at + interval '2 hours'
                   FROM generate_series(0, {EndedLoDe - 1}) AS n,
                        LATERAL (SELECT date '2023-01-01' + n / 30 AS day, timestamptz '2023-01-01 16:00+07' + (n / 30) * interval '1 day' AS at) AS x;
                 INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status, closed_at, voided_at)
                 SELECT 2303, '1', to_char(x.day, 'YYYYMMDD') || '-' || lpad(x.seq::text, 4, '0'), x.day, 1,
                        x.at, x.at + interval '1 minute', x.at + interval '1 minute', 4, x.at + interval '1 minute', x.at + interval '1 minute'
                   FROM generate_series(0, {EndedMd5 - 1}) AS n,
                        LATERAL (SELECT date '2026-03-01' + n / 9000 AS day, n % 9000 + 1 AS seq,
                                        timestamptz '2026-03-01 00:00+07' + n * interval '1 minute' AS at) AS x;
                 """,
                connection,
                transaction);
            await seed.ExecuteNonQueryAsync(Ct);
            await transaction.CommitAsync(Ct);
        }

        await using var analyze = new NpgsqlCommand("ANALYZE game.lode_draw", connection);
        await analyze.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A draw of the stream (1, 3 or 5 minutes) of 16 December 2026, opening <paramref name="opensIn"/> from now.</summary>
    private static LoDeDrawPlan Plan(int sequence, string stream, TimeSpan opensIn)
    {
        var opens = DateTimeOffset.UtcNow + opensIn;
        var closes = opens + TimeSpan.FromMinutes(int.Parse(stream, System.Globalization.CultureInfo.InvariantCulture));
        return new LoDeDrawPlan(stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 12, 16), sequence), new DateOnly(2026, 12, 16), Region.North, opens, closes, closes);
    }
}

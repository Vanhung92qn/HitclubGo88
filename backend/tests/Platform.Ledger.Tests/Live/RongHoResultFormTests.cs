using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// Rồng Hổ C5 (320) keeps its results in ONE form (docs/THIET-KE-LIVE.md §4.3): the winning gate alone, with what the upstream sent verbatim
/// beside it. V354: the rows the history wrote with the cards rewritten to the gate, the conflicts that were only the two forms of one
/// winner dropped, everything else left, and the write-once trigger back on.
/// </summary>
public sealed class RongHoResultFormTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V354_rewrites_the_historys_form_to_the_gate_drops_the_conflicts_of_one_winner_and_leaves_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        // As the feed wrote them before the one form, through the runtime role: round 1 first by the history (cards), then live
        // (gate) — a conflict of one winner; round 2 the other way round — another; round 3 a real contradiction; round 4 a string
        // that names no gate; a Baccarat round, whose result has dashes too.
        foreach (var (game, round, raw) in new (int, long, string)[]
                 {
                     (320, 1, "dragon-s1v10:s1v9"), (320, 1, "dragon"),
                     (320, 2, "tiger"), (320, 2, "tiger-s2v3:s4v5"),
                     (320, 3, "dragon"), (320, 3, "tiger-s2v3:s4v5"),
                     (320, 4, "phoenix-s1v1:s1v2"),
                     (324, 5, "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-"),
                 })
        {
            _ = await store.SettleAsync(game, round, raw, $$"""{"result":"{{raw}}"}""", null, null, false, At, Ct);
        }

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round_conflict WHERE game_id = 320"));

        await ApplyAsOwnerAsync(db.Admin, EmbeddedSql.Read("V354_live_rongho_result_form.sql"));

        Assert.Equal(
            "1 dragon dragon-s1v10:s1v9|2 tiger tiger|3 dragon dragon|4 phoenix-s1v1:s1v2 phoenix-s1v1:s1v2|5 1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5- 1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",
            await db.ScalarAsync<string>(
                "SELECT string_agg(session_id || ' ' || result_raw || ' ' || (result->>'result'), '|' ORDER BY session_id) FROM game.live_round"));
        Assert.Equal("3", await db.ScalarAsync<string>("SELECT string_agg(session_id::text, ',') FROM game.live_round_conflict"));

        // The write-once trigger is back on: the runtime role still cannot rewrite a result.
        Assert.Equal("O", await db.ScalarAsync<string>("SELECT tgenabled::text FROM pg_trigger WHERE tgname = 'trg_live_round_assert_result_once'"));
        await using var rewrite = db.App.CreateCommand("UPDATE game.live_round SET result_raw = 'tiger' WHERE game_id = 320 AND session_id = 1");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => rewrite.ExecuteNonQueryAsync(Ct));
        Assert.Equal("GAM02", refused.SqlState);
    }

    /// <summary>The migration's SQL in one transaction of the owner, as the migrator runs it.</summary>
    private static async Task ApplyAsOwnerAsync(NpgsqlDataSource owner, string sql)
    {
        await using var connection = await owner.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }
}

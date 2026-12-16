using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The Dealer's own jackpot pops (docs/THIET-KE-LIVE.md §5.15, live-core-7; the owner's choice (b) of 13/11): the worker records every pop of
/// the jackpot games (<see cref="LiveJackpotStore.Games"/>) the mirror holds — by the games' own rules, whatever our table did — once, for
/// ever, a capped page at a time, a late result caught by the overlap; the lanes read them newest first with what our table shared on them.
/// Here Tài Xỉu Jackpot (327): three faces, its slot's pair, the pool the amount at the result. On a real PostgreSQL, as the runtime role.
/// </summary>
public sealed class LiveSunwinPopTests(PostgresFixture fixture)
{
    /// <summary>Tài Xỉu Jackpot, a jackpot game of <see cref="LiveJackpotStore.Games"/>.</summary>
    private const short Game = 327;

    private static readonly LiveRulesCatalog Catalog = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_pop_the_mirror_holds_is_recorded_once_by_the_games_rules_whether_or_not_our_table_had_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // 1 no pop · 2 pops (both amounts) · 3 still open · 4 no jackpot result recorded · 5 pops (the result's amount alone) · 6 unreadable.
        await DealerAsync(db, Game, 1, "3,4,5", "3,4", 500_000, 500_000);
        await DealerAsync(db, Game, 2, "1,1,1", "1,1", 500_000, 500_000);
        await DealerAsync(db, Game, 3, null, null, 600_000, null);
        await DealerAsync(db, Game, 4, "6,6,6", null, 600_000, 600_000);
        await DealerAsync(db, Game, 5, "6,6,6", "6,6", null, 700_000);
        await DealerAsync(db, Game, 6, "x", "1,1", 700_000, 700_000);
        // 10 pops · 11 no pop · 12 a pair the rules call a pop, the Dealer's no (live-core-8: its word first).
        await DealerAsync(db, Game, 10, "1,1,1", "1,1", 900_000, 900_000);
        await DealerAsync(db, Game, 11, "2,3,4", "5,3", 900_000, 900_000);
        await DealerAsync(db, Game, 12, "6,6,6", "6,6", 900_000, 900_000, sunwinPopped: false);
        var recorder = Recorder(db);

        Assert.Equal(3, await recorder.RecordAsync(Ct));

        Assert.Equal(
            [$"327 2 {Gates("1,1,1", "1,1")} 500000 1,1,1 1,1", $"327 5 {Gates("6,6,6", "6,6")} 700000 6,6,6 6,6", $"327 10 {Gates("1,1,1", "1,1")} 900000 1,1,1 1,1"],
            await RowsAsync(db));
        // Its time is the result's as the database recorded it; its opening the Dealer's.
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM game.live_sunwin_pop AS s JOIN game.live_round AS l USING (game_id, session_id)
             WHERE s.popped_at <> l.result_recorded_at OR s.opens_at IS DISTINCT FROM l.bet_open_at
            """));

        // Read again (the overlap): nothing more. The open round's result comes in late, a pop: the next pass records it.
        Assert.Equal(0, await recorder.RecordAsync(Ct));
        await ResultAsync(db, Game, 3, "1,1,1", "1,1");
        Assert.Equal(1, await recorder.RecordAsync(Ct));
        // A restarted worker reads from behind its newest pop: nothing twice.
        Assert.Equal(0, await Recorder(db).RecordAsync(Ct));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_sunwin_pop"));

        // The runtime role writes once: it cannot change or delete a pop.
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async () =>
        {
            await using var change = db.App.CreateCommand("UPDATE game.live_sunwin_pop SET jackpot = 1");
            await change.ExecuteNonQueryAsync(Ct);
        });
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async () =>
        {
            await using var gone = db.App.CreateCommand("DELETE FROM game.live_sunwin_pop");
            await gone.ExecuteNonQueryAsync(Ct);
        });
    }

    [Fact]
    public async Task A_long_backlog_is_read_a_capped_page_at_a_time_and_finished_at_the_next_pass()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var backlog = LiveSunwinPopRecorder.PageSize * LiveSunwinPopRecorder.MostPagesPerPass;
        // One pop inside the first pass's reach, one past it.
        await using (var rounds = db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture,
            $"""
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, result_raw, result_at, result_recorded_at, jackpot_raw, is_jackpot)
            SELECT 327, g, 2, now(), now(), 60,
                   CASE WHEN g IN (10, {backlog + 40}) THEN '1,1,1' ELSE '3,4,5' END, now(), now(),
                   CASE WHEN g IN (10, {backlog + 40}) THEN '1,1' ELSE '1,2' END, g IN (10, {backlog + 40})
              FROM generate_series(1, {backlog + 50}) AS g
            """)))
        {
            await rounds.ExecuteNonQueryAsync(Ct);
        }

        var recorder = Recorder(db);
        Assert.Equal(1, await recorder.RecordAsync(Ct));
        Assert.Equal(["327 10"], await SessionsAsync(db));
        Assert.Equal(1, await recorder.RecordAsync(Ct));
        Assert.Equal(["327 10", $"327 {backlog + 40}"], await SessionsAsync(db));
    }

    [Fact]
    public async Task The_pops_are_read_newest_first_paged_with_what_our_table_shared_on_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var session in new long[] { 21, 22, 23 })
        {
            await DealerAsync(db, Game, session, "1,1,1", "1,1", 800_000 + session, 800_000 + session);
        }

        await DealerAsync(db, Game, 24, "1,2,3", "1,2", 900_000, 900_000);
        Assert.Equal(3, await Recorder(db).RecordAsync(Ct));
        // Our table had a round on 22 and shared it: two players and a guest.
        await using (var ours = db.Admin.CreateCommand(
            """
            INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason)
            VALUES (327, 22, 4242, '{2,1}', '1,1,1', '1,1', 800022, 300, 600000, 0);
            INSERT INTO game.live_jackpot_share (game_id, session_id, wallet, person_id, name, stake, won)
            VALUES (327, 22, true, 1, 'alice', 100, 266674), (327, 22, true, 2, 'bob', 125, 333348), (327, 22, false, 7, 'khach7', 75, 200000);
            """))
        {
            await ours.ExecuteNonQueryAsync(Ct);
        }

        var store = new LiveJackpotStore(db.App, db.Ledger, Catalog);
        var first = await store.ReadSunwinPopsAsync(Game, 0, 2, 2, Ct);

        Assert.Equal(3, first.Total);
        Assert.Equal([23L, 22L], first.Pops.Select(p => p.SessionId));
        Assert.Null(first.Pops[0].Ours);
        Assert.Equal((800_023L, "1,1,1", "1,1"), (first.Pops[0].Jackpot!.Value, first.Pops[0].ResultRaw, first.Pops[0].JackpotRaw));
        var shared = first.Pops[1].Ours;
        Assert.NotNull(shared);
        Assert.Equal((4242L, LiveJackpotReason.Shared, 600_000L), (shared.RoundId, shared.Reason, shared.Paid));
        // At most the shares asked, largest first.
        Assert.Equal([2L, 1L], shared.Shares.Select(s => s.PersonId));
        var second = await store.ReadSunwinPopsAsync(Game, 2, 2, 25, Ct);
        Assert.Equal((3, 21L), (second.Total, second.Pops.Single().SessionId));
        Assert.Empty((await store.ReadSunwinPopsAsync(324, 0, 10, 25, Ct)).Pops);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ReadSunwinPopsAsync(Game, 0, LiveJackpotStore.MostSunwinPopsPerPage + 1, 25, Ct));
    }

    private static LiveSunwinPopRecorder Recorder(TestDatabase db) =>
        new(db.App, Catalog, TimeProvider.System, NullLogger<LiveSunwinPopRecorder>.Instance);

    private static string Gates(string result, string jackpot) =>
        string.Join(",", ((ILiveJackpotRules)Catalog.RulesOf(Game)!).PoppedGates(result, jackpot)!.Distinct().Order());

    /// <summary>
    /// A Dealer round as the feed leaves it: open (no result), or with its result, jackpot result, amounts and Sunwin's own word on whether it
    /// popped (1956's isJackpot; by default what the game's rules say, as Sunwin's own does — live-core-8).
    /// </summary>
    private static async Task DealerAsync(
        TestDatabase db, short game, long session, string? result, string? jackpotRaw, long? amount, long? amountAtResult, bool? sunwinPopped = null)
    {
        var popped = sunwinPopped ?? (result is not null && jackpotRaw is not null
            && ((ILiveJackpotRules)Catalog.RulesOf(game)!).PoppedGates(result, jackpotRaw) is { Count: > 0 });
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, result_raw, result_at, result_recorded_at,
                                         jackpot_raw, jackpot_amount, jackpot_amount_at_result, is_jackpot)
            VALUES ($1, $2, CASE WHEN $3::text IS NULL THEN 1 ELSE 2 END, now() - interval '1 minute', now() - interval '20 seconds', 40, $3,
                    CASE WHEN $3::text IS NULL THEN NULL ELSE now() END, CASE WHEN $3::text IS NULL THEN NULL ELSE clock_timestamp() END, $4, $5, $6, $7)
            """);
        command.Parameters.AddWithValue((int)game);
        command.Parameters.AddWithValue(session);
        command.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = (object?)result ?? DBNull.Value });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = (object?)jackpotRaw ?? DBNull.Value });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = (object?)amount ?? DBNull.Value });
        command.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = (object?)amountAtResult ?? DBNull.Value });
        command.Parameters.AddWithValue(popped);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>A Dealer round's result recorded late, as the feed does from upstream's history.</summary>
    private static async Task ResultAsync(TestDatabase db, short game, long session, string result, string jackpotRaw)
    {
        await using var command = db.Admin.CreateCommand(
            """
            UPDATE game.live_round SET phase = 2, result_raw = $3, result_at = now(), result_recorded_at = clock_timestamp(), jackpot_raw = $4,
                   is_jackpot = true
             WHERE game_id = $1 AND session_id = $2
            """);
        command.Parameters.AddWithValue((int)game);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(result);
        command.Parameters.AddWithValue(jackpotRaw);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static async Task<List<string>> RowsAsync(TestDatabase db)
    {
        var rows = new List<string>();
        await using var command = db.Admin.CreateCommand(
            "SELECT game_id || ' ' || session_id || ' ' || array_to_string(gates, ',') || ' ' || coalesce(jackpot::text, '-') || ' ' || result_raw || ' ' || jackpot_raw FROM game.live_sunwin_pop ORDER BY game_id, session_id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private static async Task<List<string>> SessionsAsync(TestDatabase db)
    {
        var rows = new List<string>();
        await using var command = db.Admin.CreateCommand("SELECT game_id || ' ' || session_id FROM game.live_sunwin_pop ORDER BY game_id, session_id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}

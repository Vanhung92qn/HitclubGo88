using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Infrastructure.Games.Volta;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// The relay's source side on real PostgreSQL, through the runtime role (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1, step 2): every write to the
/// four relayed tables stamps its transaction (written_xid, V550 — the table's BEFORE trigger, whoever writes), and a read hands what is new
/// since a cursor — a transaction not visible in the cursor's snapshot — in one snapshot with the next cursor. The race at the heart of it:
/// a writer that took the smaller number commits AFTER a younger one, and is still handed, at the next read.
/// </summary>
public sealed class LiveRelaySourceTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_writer_that_took_the_smaller_number_and_commits_after_a_younger_one_is_handed_at_the_next_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var source = Source(db);
        var cursor = await FirstAsync(source);

        // A (session 1) takes its transaction first and holds it open; B (session 2) takes a younger one and commits.
        await using var older = await db.App.OpenConnectionAsync(Ct);
        await using var holding = await older.BeginTransactionAsync(Ct);
        await OpenRowAsync(older, holding, 1);
        var a = await XidAsync(older, holding);
        await using (var younger = await db.App.OpenConnectionAsync(Ct))
        await using (var committed = await younger.BeginTransactionAsync(Ct))
        {
            await OpenRowAsync(younger, committed, 2);
            Assert.True(await XidAsync(younger, committed) > a, "the younger writer took the larger number");
            await committed.CommitAsync(Ct);
        }

        var first = await source.ReadAsync(cursor, Ct);
        Assert.False(first.Full);
        Assert.Equal("2", Sessions(first));

        // A commits now — after the read that handed B, and with the number below B's.
        await holding.CommitAsync(Ct);
        var second = await source.ReadAsync(Cursor(first), Ct);
        Assert.Equal("1", Sessions(second));
        Assert.Equal(a, second.Rounds.Single().WrittenXid);

        // Nothing is handed twice; a row written again is handed again, with its new writer.
        var third = await source.ReadAsync(Cursor(second), Ct);
        Assert.Equal("", Sessions(third));
        await new LiveRoundStore(db.App).OpenAsync(305, 2, At, At.AddSeconds(30), 30, false, "Lan", Ct);
        var fourth = await source.ReadAsync(Cursor(third), Ct);
        Assert.Equal("2", Sessions(fourth));
        Assert.Equal("Lan", fourth.Rounds.Single().DealerName);
        Assert.True(fourth.Rounds.Single().WrittenXid > first.Rounds.Single().WrittenXid);
    }

    [Fact]
    public async Task Every_writer_of_the_four_tables_stamps_its_rows_and_the_next_read_hands_them_exactly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var source = Source(db);
        var rounds = new LiveRoundStore(db.App);
        var vault = new LiveTokenVault(db.App);
        var volta = new VoltaMatchStore(db.App);
        var cursor = await FirstAsync(source);

        async Task<LiveRelayChanges> NextAsync()
        {
            var changes = await source.ReadAsync(cursor, Ct);
            Assert.False(changes.Full);
            cursor = Cursor(changes);
            return changes;
        }

        // live_round: open (insert, then the update path), jackpot, result, a history row's open time, a lock, a lightning result.
        await rounds.OpenWithKeyAsync(305, 1, "305-1", At, At.AddSeconds(30), 30, false, "Rully", Ct);
        Assert.Equal("1:1:Rully", Round(await NextAsync()));
        await rounds.OpenWithKeyAsync(305, 1, "305-1", At, At.AddSeconds(30), 30, false, "Lan", Ct);
        Assert.Equal("1:1:Lan", Round(await NextAsync()));
        await rounds.RecordJackpotAsync(305, 1, new LiveJackpotSighting(Amount: 5_000_000, Raw: "3,4"), Ct);
        var jackpot = (await NextAsync()).Rounds.Single();
        Assert.Equal((5_000_000L, "3,4"), (jackpot.JackpotAmount!.Value, jackpot.JackpotRaw!));
        Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(305, 1, "345", """{"result":"345"}""", "B", null, false, At.AddSeconds(40), Ct)).Result);
        var settled = (await NextAsync()).Rounds.Single();
        Assert.Equal(("2:345", "B", """{"result": "345"}"""), ($"{settled.Phase}:{settled.ResultRaw}", settled.BetTypeResult, settled.Result));
        Assert.NotNull(settled.ResultRecordedAt);
        await rounds.SettleFromHistoryAsync(305, 2, At, "111", null, null, null, false, At.AddSeconds(40), Ct);
        Assert.Equal(At, (await NextAsync()).Rounds.Single().BetOpenAt);
        await rounds.OpenWithKeyAsync(435, 3, "77886-3", At, At.AddSeconds(30), 30, false, "Mia", Ct);
        Assert.Equal("3:1:Mia", Round(await NextAsync()));
        Assert.True(await rounds.RecordLockAsync(435, 3, "straight:5=200", Ct));
        var locked = (await NextAsync()).Rounds.Single();
        Assert.Equal("straight:5=200", locked.Lightning);
        Assert.NotNull(locked.LockedAt);
        await rounds.SettleWithLightningAsync(435, 3, "19", "straight:5=200", null, null, false, At.AddSeconds(45), Ct);
        Assert.Equal("19|straight:5=200", (await NextAsync()).Rounds.Single().ResultRaw);

        // A differing result is a conflict, never the round's (and conflicts are not relayed: Q-R4): nothing new.
        Assert.Equal(LiveSettleResult.AlreadyDifferentResult, (await rounds.SettleAsync(305, 1, "666", null, null, null, false, At, Ct)).Result);
        Assert.Equal(0, (await NextAsync()).Count);

        // live_video_token: written, then rewritten.
        await vault.WriteVideoTokenAsync(Ticket("first"), Ct);
        Assert.Equal("first", (await NextAsync()).VideoTokens.Single().Token);
        await vault.WriteVideoTokenAsync(Ticket("second"), Ct);
        Assert.Equal("second", (await NextAsync()).VideoTokens.Single().Token);

        // volta_match: written; seen again unchanged (no write, nothing handed); changed. volta_feed: a frame twice, a jackpot.
        await volta.RecordMatchAsync(Match(null), Ct);
        Assert.Equal(406203L, (await NextAsync()).VoltaMatches.Single().EventId);
        await volta.RecordMatchAsync(Match(null), Ct);
        Assert.Equal(0, (await NextAsync()).Count);
        await volta.RecordMatchAsync(Match("https://cdn/1/x.m3u8"), Ct);
        Assert.Equal("https://cdn/1/x.m3u8", (await NextAsync()).VoltaMatches.Single().VideoLink);
        await volta.RecordFrameAsync(313, "https://player/", Ct);
        Assert.Equal("313:https://player/", Feed(await NextAsync()));
        await volta.RecordFrameAsync(313, null, Ct);
        Assert.Equal("313:https://player/", Feed(await NextAsync()));
        await volta.RecordJackpotAsync(325, 7_000, "1,2,3,4,5", false, Ct);
        Assert.Equal(7_000L, (await NextAsync()).VoltaFeeds.Single().JackpotAmount);
    }

    [Fact]
    public async Task Any_write_to_the_four_tables_is_stamped_with_its_own_transaction_whatever_it_sets_and_is_handed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var source = Source(db);
        await new LiveRoundStore(db.App).OpenAsync(305, 1, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        await new LiveTokenVault(db.App).WriteVideoTokenAsync(Ticket("t"), Ct);
        var volta = new VoltaMatchStore(db.App);
        await volta.RecordMatchAsync(Match(null), Ct);
        await volta.RecordFrameAsync(313, null, Ct);
        var cursor = await FirstAsync(source);

        // Statements that set no stamp, or another one: the code before V550, an operator's psql, a migration. Each row is handed once,
        // with the transaction that wrote it.
        foreach (var statement in new[]
                 {
                     "UPDATE game.live_round SET dealer_name = 'x' WHERE game_id = 305",
                     "INSERT INTO game.live_round (game_id, session_id, phase, written_xid) VALUES (305, 2, 1, '1'::xid8)",
                     "UPDATE game.live_round SET dealer_name = 'y', written_xid = '1'::xid8 WHERE game_id = 305 AND session_id = 1",
                     "UPDATE game.live_video_token SET stream_name = 'x' WHERE game_id = 305",
                     "UPDATE game.volta_match SET home = 'x' WHERE game_id = 313",
                     "UPDATE game.volta_feed SET last_frame_at = now() WHERE game_id = 313",
                 })
        {
            var written = await WriteAsync(db, statement);
            var changes = await source.ReadAsync(cursor, Ct);
            cursor = Cursor(changes);
            var handed = changes.Rounds.Select(r => r.WrittenXid).Concat(changes.VideoTokens.Select(v => v.WrittenXid))
                .Concat(changes.VoltaMatches.Select(m => m.WrittenXid)).Concat(changes.VoltaFeeds.Select(f => f.WrittenXid)).ToList();
            Assert.True(handed.Count == 1 && handed[0] == written, $"{statement}: handed {string.Join(",", handed)}, written by {written}");
        }
    }

    [Fact]
    public async Task A_read_with_no_cursor_or_one_of_another_history_is_full_and_hands_each_games_newest_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var source = Source(db);
        await ExecuteAsync(db, $"""
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet)
            SELECT 305, s, 1, now(), now() + interval '30 seconds', 30 FROM generate_series(1, {LiveRelaySource.RoundsPerGame + 5}) AS s
            UNION ALL
            SELECT 306, s, 1, now(), now() + interval '30 seconds', 30 FROM generate_series(1, 3) AS s
            """);

        var full = await source.ReadAsync(null, Ct);
        Assert.True(full.Full);
        Assert.Equal(LiveRelaySource.RoundsPerGame, full.Rounds.Count(r => r.GameId == 305));
        Assert.Equal((6L, LiveRelaySource.RoundsPerGame + 5L), (full.Rounds.Where(r => r.GameId == 305).Min(r => r.SessionId), full.Rounds.Where(r => r.GameId == 305).Max(r => r.SessionId)));
        Assert.Equal("1,2,3", string.Join(",", full.Rounds.Where(r => r.GameId == 306).Select(r => r.SessionId)));

        var cursor = Cursor(full);
        Assert.Equal(full.SystemIdentifier, cursor.SystemIdentifier);
        Assert.False((await source.ReadAsync(cursor, Ct)).Full);
        // Another cluster (a restore into a new one), or a snapshot beyond this one (a history this cluster does not have): full.
        Assert.True((await source.ReadAsync(cursor with { SystemIdentifier = "1" }, Ct)).Full);
        Assert.True((await source.ReadAsync(cursor with { Snapshot = $"{cursor.Xmax + 1_000_000}:{cursor.Xmax + 1_000_000}:" }, Ct)).Full);
    }

    [Fact]
    public void A_cursor_is_read_back_from_its_wire_form_and_nothing_else_is_taken_for_one()
    {
        var cursor = new LiveRelayCursor("7700737018448371428", "8270583:8270590:8270584,8270587");
        Assert.Equal(cursor, LiveRelayCursor.TryRead(cursor.ToString()));
        Assert.Equal((8270583UL, 8270590UL), (cursor.Xmin, cursor.Xmax));
        Assert.Equal(new LiveRelayCursor("1", "5:5:"), LiveRelayCursor.TryRead("1/5:5:"));
        foreach (var wrong in new[] { null, "", "1", "1/", "/5:5:", "1/5:5", "1/5:5:,", "x/5:5:", "1/5:5:6;7", "1 /5:5:" })
        {
            Assert.Null(LiveRelayCursor.TryRead(wrong));
        }
    }

    [Fact]
    public void The_contract_names_exactly_its_fields()
    {
        var changes = new LiveRelayChanges(
            "a", "n", At, "1", false,
            [new LiveRelayRound(1, 305, 1, 1, At, At, 30, At, "d", "k", false, 1, 2, 3, 4, "j", At, "l", "r", "{}", "b", At, At)],
            [new LiveRelayVideoToken(1, 305, "Nanocosmos", "s", "t", At, At, At, "https://p/", null)],
            [new LiveRelayVoltaMatch(1, 313, 1, "h", "a", null, null, At, null, null, null, null, null)],
            [new LiveRelayVoltaFeed(1, 313, null, At, null, null, false, null)]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(changes));

        Assert.Equal("after full live_round live_video_token next source_time system_identifier volta_feed volta_match waited_ms", Names(json.RootElement));
        Assert.Equal(
            "bet_close_at bet_open_at bet_type_result dealer_name first_seen_at game_id is_jackpot jackpot_accumulation jackpot_amount "
            + "jackpot_amount_at_result jackpot_amount_minor jackpot_raw lightning locked_at phase result result_at result_raw "
            + "result_recorded_at round_key session_id time_bet written_xid",
            Names(json.RootElement.GetProperty("live_round")[0]));
        Assert.Equal(
            "expires_at game_id obtained_at player_page player_page_nosound provider renew_at stream_name token written_xid",
            Names(json.RootElement.GetProperty("live_video_token")[0]));
        Assert.Equal(
            "away away_logo event_id finishes_at game_id hash head_to_head home home_logo result_code starts_at video_link written_xid",
            Names(json.RootElement.GetProperty("volta_match")[0]));
        Assert.Equal(
            "game_id jackpot_amount jackpot_seen_at jackpot_slots jackpot_won last_frame_at video_base written_xid",
            Names(json.RootElement.GetProperty("volta_feed")[0]));
    }

    private static string Names(JsonElement element) =>
        string.Join(" ", element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static LiveRelaySource Source(TestDatabase db) => new(db.App, NullLogger<LiveRelaySource>.Instance);

    private static async Task<LiveRelayCursor> FirstAsync(LiveRelaySource source)
    {
        var first = await source.ReadAsync(null, Ct);
        Assert.True(first.Full);
        return Cursor(first);
    }

    private static LiveRelayCursor Cursor(LiveRelayChanges changes) =>
        LiveRelayCursor.TryRead(changes.Next) ?? throw new InvalidOperationException($"not a cursor: {changes.Next}");

    private static string Sessions(LiveRelayChanges changes) => string.Join(",", changes.Rounds.Select(r => r.SessionId));

    private static string Round(LiveRelayChanges changes) =>
        changes.Rounds.Single() is var r ? $"{r.SessionId}:{r.Phase}:{r.DealerName}" : "";

    private static string Feed(LiveRelayChanges changes) =>
        changes.VoltaFeeds.Single() is var f ? $"{f.GameId}:{f.VideoBase}" : "";

    private static LiveVideoToken Ticket(string token) =>
        new(305, "Nanocosmos", "stream-305", token, At, At.AddMinutes(20), At.AddMinutes(30), "https://player.example/stream", null);

    private static VoltaMatchSighting Match(string? video) =>
        VoltaMatchSighting.Of(313, 406203, "Napoli", "Tottenham", At, null, "https://logo/home.png", null, video, "6ad3c6ba", "_{1,0}_", null)!;

    private static async Task OpenRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long session)
    {
        await using var command = new NpgsqlCommand(
            $"INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet) VALUES (305, {session.ToString(CultureInfo.InvariantCulture)}, 1, now(), now() + interval '30 seconds', 30)",
            connection,
            transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<ulong> XidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_current_xact_id()::text", connection, transaction);
        return ulong.Parse((string)(await command.ExecuteScalarAsync(Ct))!, CultureInfo.InvariantCulture);
    }

    private static async Task<ulong> WriteAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        var xid = await XidAsync(connection, transaction);
        await transaction.CommitAsync(Ct);
        return xid;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}

using System.Globalization;
using System.Text.Json;
using Games.LoDe;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// Lô Đề Nhanh's levers at a draw's close (LoDeDrawStore.CloseAsync with LeveredSheets over V133; docs/THIET-KE-LO-DE.md §11) on
/// real PostgreSQL: a set result is laid — its special prize with every other number drawn, or its whole sheet —, stamped applied
/// in the close's own transaction, and settled on as any sheet; one being written when the close comes is waited for and laid;
/// one left for an earlier draw is cancelled at the next close, saying so, never laid; one whose sheet does not read is
/// cancelled and the draw drawn; auto-lose at full strength lays the one of its candidates the house keeps most on (the
/// candidates replayed here from the same seed); levers off force nothing, and levers that cannot be read force nothing and
/// are logged as an error. And V133's table: only its function writes a set result, one pending a stream, unchanged once
/// finished.
/// </summary>
public sealed class LoDeLeverTests(PostgresFixture fixture)
{
    // Lô Đề Nhanh's (V130): the North's catalog.
    private const short Lo2 = 1;
    private const short DeDacBiet = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_special_is_laid_at_the_close_every_other_number_drawn_stamped_applied_and_settled_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, draw.Id, DeDacBiet, 1_000, 1_000, "45"), Ct)).IsSold);
        Assert.Equal(draw.DrawKey, (await SetAsync(db, "60", "12345", null)).GetProperty("drawKey").GetString());
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(1), leversOn: true), Ct));

        var closed = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal("12345", closed.Sheet!.Special);
        Assert.Equal(AutoLose.WithSpecial(SheetLayout.North, "12345", new Seeded(1)), closed.Sheet);
        Assert.Equal(LoDeSheetSource.Set, closed.SheetFrom);
        Assert.Equal("2 t", await OverrideAsync(db, $"draw_id = {draw.Id}"));
        // Settled on as any sheet: đề 45 came (12345), 98 × the stake back.
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));
        Assert.Equal(99_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_set_whole_sheet_is_laid_as_it_was_set()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var sheet = LoDeWorld.North28Oct2026;
        await SetAsync(db, "60", sheet.Special, sheet.Numbers);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(1), leversOn: true), Ct));

        var closed = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(sheet, closed.Sheet);
        Assert.Equal(LoDeSheetSource.Set, closed.SheetFrom);
        Assert.Equal("2 t", await OverrideAsync(db, $"draw_id = {draw.Id}"));
    }

    [Fact]
    public async Task With_the_levers_off_a_set_result_is_never_read_and_one_left_for_an_earlier_draw_is_cancelled_at_the_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, LoDeWorld.Plan(754), Ct);
        await SetAsync(db, "60", "12345", null);
        await world.MakeDueAsync(first.Id, cancellationToken: Ct);

        // Sign-up open: the levers are off, nothing is read, the draw is drawn and the set result waits.
        Assert.True(await world.Store.CloseAsync(lease, first.Id, new LeveredSheets(new Seeded(1), leversOn: false), Ct));
        Assert.Equal(LoDeSheetSource.Drawn, (await world.Store.ReadDrawAsync(first.Id, Ct))!.SheetFrom);
        Assert.Equal("1 f", await OverrideAsync(db, $"draw_id = {first.Id}"));

        // The stream's next draw closes with its levers on: the set result was for the draw before, and is cancelled, saying so.
        var next = await world.OpenAsync(lease, LoDeWorld.Plan(755), Ct);
        await world.MakeDueAsync(next.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, next.Id, new LeveredSheets(new Seeded(2), leversOn: true), Ct));
        Assert.Equal(LoDeSheetSource.Drawn, (await world.Store.ReadDrawAsync(next.Id, Ct))!.SheetFrom);
        Assert.Equal("3 f", await OverrideAsync(db, $"draw_id = {first.Id}"));
        Assert.Equal(
            $"Kỳ {first.DrawKey} đã đóng khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.",
            await db.ScalarAsync<string>($"SELECT reason FROM game.lode_result_override WHERE draw_id = {first.Id}"));
    }

    [Fact]
    public async Task Auto_lose_at_full_strength_lays_the_candidate_the_house_keeps_most_on_and_at_zero_draws()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754), Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        string[] tens = [.. Enumerable.Range(0, 10).Select(n => n.ToString("D2", CultureInfo.InvariantCulture))];
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, draw.Id, DeDacBiet, 1_000, 10_000, tens), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, draw.Id, Lo2, 1_000, 54_000, "27", "68"), Ct)).IsSold);
        await ArmAutoLoseAsync(db, 100);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(42), leversOn: true), Ct));

        var closed = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(LoDeSheetSource.AutoLose, closed.SheetFrom);
        // The candidates as the chooser drew them: the lever's roll first, then two hundred sheets.
        var tickets = await TicketsAsync(db, draw.Id);
        var replay = new Seeded(42);
        replay.NextBelow(100);
        var nets = Enumerable.Range(0, LeveredSheets.Candidates)
            .Select(_ => Settlement.Settle(PrizeSheet.Draw(SheetLayout.North, replay), tickets).HouseNet)
            .ToList();
        Assert.True(nets.Max() > nets.Min(), "every candidate paid the same: the test proves nothing");
        Assert.Equal(nets.Max(), Settlement.Settle(closed.Sheet!, tickets).HouseNet);

        // At zero the lever never strikes: the next draw is drawn.
        await ArmAutoLoseAsync(db, 0);
        var next = await world.OpenAsync(lease, LoDeWorld.Plan(755), Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, next.Id, DeDacBiet, 1_000, 10_000, tens), Ct)).IsSold);
        await world.MakeDueAsync(next.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, next.Id, new LeveredSheets(new Seeded(43), leversOn: true), Ct));
        Assert.Equal(LoDeSheetSource.Drawn, (await world.Store.ReadDrawAsync(next.Id, Ct))!.SheetFrom);
    }

    [Fact]
    public async Task A_lever_that_cannot_be_read_forces_nothing_its_set_result_waits_and_it_is_logged_as_an_error()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        await SetAsync(db, "60", "12345", null);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        await OwnerAsync(db, "REVOKE SELECT ON game.lode_result_override FROM platform_app");
        var log = new RecordingLogger<LoDeDrawStore>();
        var store = new LoDeDrawStore(db.App, db.Ledger, TimeProvider.System, log);

        Assert.True(await store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(1), leversOn: true), Ct));

        Assert.Equal(LoDeSheetSource.Drawn, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.SheetFrom);
        Assert.Equal("1 f", await OverrideAsync(db, $"draw_id = {draw.Id}"));
        var said = Assert.Single(log.Records);
        Assert.Equal(LogLevel.Error, said.Level);
        Assert.Contains($"{draw.DrawKey} (stream 60)", said.Message, StringComparison.Ordinal);
        Assert.Contains("(42501)", said.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The close comes while a set result for its draw is being written: from its insert, the set's foreign key holds the draw
    /// (KEY SHARE), so the close (FOR UPDATE) waits for the set's commit and lays it. A close that did not wait would draw by the
    /// generator, leaving the set pending for a closed draw.
    /// </summary>
    [Fact]
    public async Task A_close_waits_for_a_set_result_being_written_and_lays_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        await using var admin = await db.Admin.OpenConnectionAsync(Ct);
        await using var setting = await admin.BeginTransactionAsync(Ct);
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_lode_result('60', '12345', NULL, 'admin:tester', NULL)", admin, setting))
        {
            await set.ExecuteNonQueryAsync(Ct);
        }

        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        var closing = world.Store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(1), leversOn: true), Ct);
        Assert.Equal(1, await Backends.WaitForBlockedAsync(db.Admin, admin.ProcessID, atLeast: 1, Ct));
        await setting.CommitAsync(Ct);

        Assert.True(await closing);
        var closed = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(("12345", LoDeSheetSource.Set), (closed.Sheet!.Special, closed.SheetFrom));
        Assert.Equal("2 t", await OverrideAsync(db, $"draw_id = {draw.Id}"));
    }

    [Fact]
    public async Task A_set_result_whose_sheet_does_not_read_is_cancelled_and_the_draw_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        // As the owner, past the function: 27 numbers, the special first, the rest of the wrong digits (the table's CHECK holds).
        await OwnerAsync(db,
            $"""
            INSERT INTO game.lode_result_override (game_id, stream, draw_id, special, numbers, created_by)
            VALUES (303, '60', {draw.Id}, '12345', array_prepend('12345', array_fill('1'::text, ARRAY[26])), 'admin:tester')
            """);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new LeveredSheets(new Seeded(1), leversOn: true), Ct));

        Assert.Equal(LoDeSheetSource.Drawn, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.SheetFrom);
        Assert.Equal(
            "3 Bảng giải của lệnh không đọc được — lệnh bị huỷ, kỳ quay bằng máy.",
            await db.ScalarAsync<string>($"SELECT status || ' ' || reason FROM game.lode_result_override WHERE draw_id = {draw.Id}"));
    }

    [Fact]
    public async Task Only_the_set_function_writes_a_set_result_one_pending_a_stream_refusing_what_does_not_read_and_never_reviving_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // No draw of the stream on sale: refused.
        Assert.Equal("closed", (await SetAsync(db, "60", "12345", null)).GetProperty("refused").GetString());
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        Assert.Equal("special", (await SetAsync(db, "60", "1234", null)).GetProperty("refused").GetString());
        Assert.Equal("numbers", (await SetAsync(db, "60", "12345", ["12345", "1"])).GetProperty("refused").GetString());
        string[] misread = [.. LoDeWorld.North28Oct2026.Numbers];
        misread[0] = "12345";
        misread[26] = "123";
        Assert.Equal("numbers", (await SetAsync(db, "60", "12345", misread)).GetProperty("refused").GetString());
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_result_override"));

        // A set replaces the stream's pending one, saying so.
        await SetAsync(db, "60", "11111", null);
        await SetAsync(db, "60", "22222", null);
        Assert.Equal(
            "11111 3 Thay bằng lệnh mới. | 22222 1 ",
            await db.ScalarAsync<string>("SELECT string_agg(special || ' ' || status || ' ' || coalesce(reason, ''), ' | ' ORDER BY id) FROM game.lode_result_override"));

        // The runtime role neither writes one nor changes what was set, nor what a finished one says; the owner cannot keep two
        // pending, nor revive one.
        var insert = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"INSERT INTO game.lode_result_override (game_id, stream, draw_id, special, created_by) VALUES (303, '60', {draw.Id}, '33333', 'admin:tester')", Ct));
        Assert.Equal("42501", insert.SqlState);
        var change = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync("UPDATE game.lode_result_override SET special = '44444'", Ct));
        Assert.Equal("42501", change.SqlState);
        var rewritten = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            "UPDATE game.lode_result_override SET reason = 'Sửa lại.' WHERE special = '11111'", Ct));
        Assert.Equal("GAM01", rewritten.SqlState);
        var twice = await Assert.ThrowsAsync<PostgresException>(() => OwnerAsync(db,
            $"INSERT INTO game.lode_result_override (game_id, stream, draw_id, special, created_by) VALUES (303, '60', {draw.Id}, '55555', 'admin:tester')"));
        Assert.Equal("23505", twice.SqlState);
        var revived = await Assert.ThrowsAsync<PostgresException>(() => OwnerAsync(db, "UPDATE game.lode_result_override SET status = 1, reason = NULL WHERE special = '11111'"));
        Assert.Equal("GAM01", revived.SqlState);
    }

    /// <summary>A set as the admin page's function writes it (V133), called as the owner: its answer.</summary>
    private static async Task<JsonElement> SetAsync(TestDatabase db, string stream, string special, IReadOnlyList<string>? numbers)
    {
        await using var command = db.Admin.CreateCommand("SELECT game.admin_set_lode_result($1, $2, $3, 'admin:tester', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = stream });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = special });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, Value = numbers is null ? DBNull.Value : numbers.ToArray() });
        using var answer = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(Ct))!);
        return answer.RootElement.Clone();
    }

    /// <summary>"status applied?" of the set result that matches <paramref name="where"/>.</summary>
    private static Task<string> OverrideAsync(TestDatabase db, string where) =>
        db.ScalarAsync<string>($"SELECT status || ' ' || CASE WHEN applied_at IS NULL THEN 'f' ELSE 't' END FROM game.lode_result_override WHERE {where}");

    private static Task ArmAutoLoseAsync(TestDatabase db, int percent) => OwnerAsync(db,
        $"""
        INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (303, {percent > 0}, {percent}, 'admin:tester')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
        """);

    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The draw's tickets as the family's rules settle them, in ascending id (as the close hands them over).</summary>
    private static async Task<IReadOnlyList<Ticket>> TicketsAsync(TestDatabase db, long drawId)
    {
        var tickets = new List<Ticket>();
        await using var command = db.Admin.CreateCommand(
            $"SELECT id, player_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost FROM game.lode_ticket WHERE draw_id = {drawId} ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            tickets.Add(new Ticket(
                reader.GetInt64(0), reader.GetInt64(1), (BetKind)reader.GetInt16(2), reader.GetFieldValue<string[]>(3), reader.GetInt64(4),
                new Price(reader.GetInt16(5), reader.GetInt64(6)), reader.GetInt64(7)));
        }

        return tickets;
    }

    /// <summary>A repeatable source: a test replays the draws a chooser made (never for money — that is CryptoRandomSource).</summary>
    private sealed class Seeded(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}

using Npgsql;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// Xóc Đĩa's chat in the database (V025, its game since V027): a line is written in its room, and read back with the lines of
/// every room of its game by its number — those not seen above a number, whatever order they were committed in — with the
/// time the database stamped it, the database's clock and the newest number. A line is never longer than the client's chat
/// box, never of a room its game does not have, and never rewritten or deleted by the runtime role. Each version's chat is its
/// own, room 0 of game 9 not room 0 of game 14.
/// </summary>
public sealed class XocDiaChatStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_lines_of_every_room_are_read_back_by_number_with_the_databases_clock_and_the_newest_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var chat = new XocDiaChatStore(db.App, XocDiaWorld.GameId);
        var a = await players.PlayerAsync(0, Ct);
        var b = await players.PlayerAsync(0, Ct);
        Assert.Equal(0, await chat.ReadNewestIdAsync(Ct));

        await chat.PostAsync(XocDiaWorld.HoangKimLong, a.Id, "xin chào", Ct);
        await chat.PostAsync(XocDiaWorld.PhongBachHo, b.Id, "chẵn đi", Ct);
        await chat.PostAsync(XocDiaWorld.HoangKimLong, b.Id, "lẻ", Ct);

        var read = await chat.ReadUnseenAsync(0, [], 64, Ct);

        Assert.Equal(
            [(XocDiaWorld.HoangKimLong, a.Id, "xin chào"), (XocDiaWorld.PhongBachHo, b.Id, "chẵn đi"), (XocDiaWorld.HoangKimLong, b.Id, "lẻ")],
            read.Lines.Select(line => (line.Room, line.PlayerId, line.Body)));
        Assert.True(read.Lines.Zip(read.Lines.Skip(1)).All(pair => pair.First.Id < pair.Second.Id));
        Assert.True(read.Lines.Zip(read.Lines.Skip(1)).All(pair => pair.First.WrittenAt <= pair.Second.WrittenAt));
        Assert.Equal(read.Lines[^1].Id, read.Newest);
        Assert.Equal(read.Newest, await chat.ReadNewestIdAsync(Ct));
        Assert.InRange(read.SeenAt, read.Lines[^1].WrittenAt, await NowAsync(db));
    }

    /// <summary>
    /// What a narrator reads four times a second: the lines above a number that it has not read, the oldest first up to its
    /// limit — and the newest number whatever the page, for it to know how far behind it is. An empty answer still carries
    /// the clock and the newest number.
    /// </summary>
    [Fact]
    public async Task The_lines_not_seen_are_read_oldest_first_up_to_the_limit_and_an_empty_read_still_has_the_clock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var chat = new XocDiaChatStore(db.App, XocDiaWorld.GameId);
        var before = await NowAsync(db);
        var empty = await chat.ReadUnseenAsync(0, [], 64, Ct);
        Assert.Empty(empty.Lines);
        Assert.Equal(0, empty.Newest);
        Assert.InRange(empty.SeenAt, before, await NowAsync(db));

        for (var i = 1; i <= 10; i++)
        {
            await chat.PostAsync((short)(i % 4), player.Id, $"line {i}", Ct);
        }

        long[] ids = [.. (await chat.ReadUnseenAsync(0, [], 64, Ct)).Lines.Select(line => line.Id)];
        Assert.Equal(10, ids.Length);

        // Above the second line, the fourth and the fifth read already: the third, and the sixth onwards, four of them.
        var unseen = await chat.ReadUnseenAsync(ids[1], [ids[3], ids[4]], 4, Ct);
        Assert.Equal([ids[2], ids[5], ids[6], ids[7]], unseen.Lines.Select(line => line.Id));
        Assert.Equal(["line 3", "line 6", "line 7", "line 8"], unseen.Lines.Select(line => line.Body));
        Assert.Equal(ids[9], unseen.Newest);

        var none = await chat.ReadUnseenAsync(ids[9], [], 4, Ct);
        Assert.Empty(none.Lines);
        Assert.Equal(ids[9], none.Newest);
        Assert.InRange(none.SeenAt, unseen.SeenAt, await NowAsync(db));
    }

    /// <summary>
    /// A line shows when its INSERT commits, not in the order of the numbers: one whose statement is still open is under a
    /// number BELOW a line already read. A narrator finds it by asking for what it has not seen above a number it keeps lower.
    /// </summary>
    [Fact]
    public async Task A_line_committed_after_a_line_with_a_higher_number_was_read_is_among_the_lines_not_seen()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var chat = new XocDiaChatStore(db.App, XocDiaWorld.GameId);
        var a = await players.PlayerAsync(0, Ct);
        var b = await players.PlayerAsync(0, Ct);
        await using var slow = await db.App.OpenConnectionAsync(Ct);
        await using var open = await slow.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand($"INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES ({XocDiaWorld.GameId}, 1, {a.Id}, 'first')", slow, open))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await chat.PostAsync(XocDiaWorld.HaiHuyenVu, b.Id, "second", Ct);
        var second = Assert.Single((await chat.ReadUnseenAsync(0, [], 64, Ct)).Lines);
        Assert.Equal("second", second.Body);

        await open.CommitAsync(Ct);
        var late = Assert.Single((await chat.ReadUnseenAsync(0, [second.Id], 64, Ct)).Lines);

        Assert.Equal(("first", XocDiaWorld.HoaChuTuoc), (late.Body, late.Room));
        Assert.True(late.Id < second.Id, $"The line committed late has number {late.Id}, not below {second.Id}.");
        // Stamped when it was inserted, not when it showed: how long it has waited counts from its writing.
        Assert.True(late.WrittenAt <= second.WrittenAt);
    }

    [Fact]
    public async Task A_line_longer_than_the_clients_chat_box_or_of_a_fifth_room_is_refused_by_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var chat = new XocDiaChatStore(db.App, XocDiaWorld.GameId);

        await chat.PostAsync(XocDiaWorld.HoaChuTuoc, player.Id, new string('a', 200), Ct);
        var tooLong = await Assert.ThrowsAsync<PostgresException>(() => chat.PostAsync(XocDiaWorld.HoaChuTuoc, player.Id, new string('a', 201), Ct));
        var noRoom = await Assert.ThrowsAsync<PostgresException>(() => chat.PostAsync((short)4, player.Id, "a", Ct));

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_xocdia_chat_body"), (tooLong.SqlState, tooLong.ConstraintName));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_xocdia_chat_room"), (noRoom.SqlState, noRoom.ConstraintName));
    }

    /// <summary>
    /// The family's two versions write their lines in the same room index: each store reads, counts and numbers its own game's
    /// lines only — the newest number included, so a narrator of one never waits on, nor skips past, a line of the other.
    /// </summary>
    [Fact]
    public async Task Each_versions_chat_is_its_own_in_the_same_room_and_its_newest_number_is_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var tuLinh = new XocDiaChatStore(db.App, XocDiaWorld.GameId);
        var classic = new XocDiaChatStore(db.App, XocDiaWorld.ClassicGameId);
        var a = await players.PlayerAsync(0, Ct);
        var b = await players.PlayerAsync(0, Ct);

        await tuLinh.PostAsync(0, a.Id, "mười bốn", Ct);
        await classic.PostAsync(0, b.Id, "chín", Ct);
        await classic.PostAsync(5, b.Id, "bàn thứ sáu", Ct);
        await tuLinh.PostAsync(3, a.Id, "bạch hổ", Ct);
        await classic.PostAsync(0, a.Id, "chín nữa", Ct);

        var ofTuLinh = await tuLinh.ReadUnseenAsync(0, [], 64, Ct);
        var ofClassic = await classic.ReadUnseenAsync(0, [], 64, Ct);

        Assert.Equal([((short)0, a.Id, "mười bốn"), ((short)3, a.Id, "bạch hổ")], ofTuLinh.Lines.Select(line => (line.Room, line.PlayerId, line.Body)));
        Assert.Equal(
            [((short)0, b.Id, "chín"), ((short)5, b.Id, "bàn thứ sáu"), ((short)0, a.Id, "chín nữa")],
            ofClassic.Lines.Select(line => (line.Room, line.PlayerId, line.Body)));
        Assert.Equal(ofTuLinh.Lines[^1].Id, ofTuLinh.Newest);
        Assert.Equal(ofClassic.Lines[^1].Id, ofClassic.Newest);
        Assert.True(ofTuLinh.Newest < ofClassic.Newest);
        Assert.Equal(ofTuLinh.Newest, await tuLinh.ReadNewestIdAsync(Ct));
        Assert.Equal(ofClassic.Newest, await classic.ReadNewestIdAsync(Ct));
        // Above Tứ Linh's last line, Tứ Linh has none, however many the other version wrote after it.
        Assert.Empty((await tuLinh.ReadUnseenAsync(ofTuLinh.Lines[0].Id, [ofTuLinh.Lines[1].Id], 64, Ct)).Lines);
        Assert.Equal(
            "14:0,9:0,9:5,14:3,9:0",
            await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || room, ',' ORDER BY id) FROM game.xocdia_chat"));
    }

    [Fact]
    public async Task A_line_of_a_room_its_game_does_not_have_or_of_a_game_not_of_the_family_is_refused_by_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);

        await new XocDiaChatStore(db.App, XocDiaWorld.ClassicGameId).PostAsync(5, player.Id, "a", Ct);
        PostgresException[] refused =
        [
            await Assert.ThrowsAsync<PostgresException>(() => new XocDiaChatStore(db.App, XocDiaWorld.GameId).PostAsync(4, player.Id, "a", Ct)),
            await Assert.ThrowsAsync<PostgresException>(() => new XocDiaChatStore(db.App, XocDiaWorld.ClassicGameId).PostAsync(6, player.Id, "a", Ct)),
            // Bầu Cua's gid: a game with rooms of its own elsewhere has none here.
            await Assert.ThrowsAsync<PostgresException>(() => new XocDiaChatStore(db.App, 16).PostAsync(0, player.Id, "a", Ct)),
        ];

        Assert.All(refused, no => Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_xocdia_chat_room"), (no.SqlState, no.ConstraintName)));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_chat"));
    }

    /// <summary>
    /// Since V029 a line names its game or is refused: V027's DEFAULT 14 kept the colour that served while it applied writing
    /// Tứ Linh's lines; every colour since names the game of each line, and the default would only file a line that forgot its
    /// game as Tứ Linh's — a classic table's among them.
    /// </summary>
    [Fact]
    public async Task A_line_written_without_its_game_is_refused_by_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await using var forgot = db.App.CreateCommand($"INSERT INTO game.xocdia_chat (room, player_id, body) VALUES (2, {player.Id}, 'cũ')");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => forgot.ExecuteNonQueryAsync(Ct));

        Assert.Equal((PostgresErrorCodes.NotNullViolation, "game_id"), (refused.SqlState, refused.ColumnName));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_chat"));
        Assert.Equal("none", await db.ScalarAsync<string>(
            "SELECT coalesce(column_default, 'none') FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'xocdia_chat' AND column_name = 'game_id'"));
    }

    [Theory]
    [InlineData("UPDATE game.xocdia_chat SET body = 'rewritten'")]
    [InlineData("DELETE FROM game.xocdia_chat")]
    [InlineData("INSERT INTO game.xocdia_chat (id, game_id, room, player_id, body) OVERRIDING SYSTEM VALUE VALUES (1, 14, 0, 1, 'x')")]
    [InlineData("INSERT INTO game.xocdia_chat (game_id, room, player_id, body, created_at) VALUES (14, 0, 1, 'x', now() - interval '1 hour')")]
    [InlineData("UPDATE game.xocdia_chat SET game_id = 9")]
    public async Task The_runtime_role_cannot_rewrite_delete_place_or_date_a_chat_line(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand(sql);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    /// <summary>The database's clock, now.</summary>
    private static async Task<DateTimeOffset> NowAsync(TestDatabase db) =>
        new(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), TimeSpan.Zero);
}

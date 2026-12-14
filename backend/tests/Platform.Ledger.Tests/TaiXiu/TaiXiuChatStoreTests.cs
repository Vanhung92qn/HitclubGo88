using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's chat in the database (V007, docs/THIET-KE-P5.md §4.4): what is written is read back, newest lines first in
/// the limit and oldest first in the answer, under the writers' names as they are now, each with the time the database
/// stamped it and the read with the database's clock; the lines a narrator has not seen are read whatever the order
/// they were committed in — and a line is never longer than the client's input box, nor rewritten or deleted by the
/// runtime role.
/// </summary>
public sealed class TaiXiuChatStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lines_written_are_read_back_newest_within_the_limit_oldest_first_under_the_names_players_have_now()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        var a = await world.PlayerAsync(0, Ct);
        var b = await world.PlayerAsync(0, Ct);

        await chat.PostAsync(a.Id, "xin chào", Ct);
        await chat.PostAsync(b.Id, "tài đi", Ct);
        for (var i = 0; i < 15; i++)
        {
            await chat.PostAsync(a.Id, $"line {i}", Ct);
        }

        await using (var rename = db.Admin.CreateCommand($"UPDATE identity.player SET display_name = 'renamed' WHERE id = {b.Id}"))
        {
            await rename.ExecuteNonQueryAsync(Ct);
        }

        var read = await chat.ReadNewestAsync(16, Ct);
        var newest = read.Lines;

        Assert.Equal(["tài đi", .. Enumerable.Range(0, 15).Select(i => $"line {i}")], newest.Select(line => line.Body));
        Assert.Equal("renamed", newest[0].DisplayName);
        Assert.Equal($"name{a.Id}", newest[1].DisplayName);
        Assert.Equal([b.Id, .. Enumerable.Repeat(a.Id, 15)], newest.Select(line => line.PlayerId));
        Assert.True(newest.Zip(newest.Skip(1)).All(pair => pair.First.Id < pair.Second.Id));
        // Each line with the time the database stamped it, and the read with the database's clock: both from one clock,
        // whatever this host's says.
        Assert.True(newest.Zip(newest.Skip(1)).All(pair => pair.First.WrittenAt <= pair.Second.WrittenAt));
        Assert.InRange(read.SeenAt, newest[^1].WrittenAt, await NowAsync(db));
        Assert.Equal(0, read.Behind);
    }

    [Fact]
    public async Task An_empty_chat_is_read_with_the_databases_clock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        var before = await NowAsync(db);

        var newest = await chat.ReadNewestAsync(15, Ct);
        var unseen = await chat.ReadUnseenAsync(0, [], 64, newest: false, Ct);

        Assert.Empty(newest.Lines);
        Assert.Empty(unseen.Lines);
        Assert.Equal(0, unseen.Behind);
        var after = await NowAsync(db);
        Assert.InRange(newest.SeenAt, before, after);
        Assert.InRange(unseen.SeenAt, newest.SeenAt, after);
    }

    /// <summary>
    /// What a narrator reads four times a second: the lines above an id that it has not read, the oldest first up to its
    /// limit — or, when it skips ahead, the newest — with how many more there are; another game's lines are none of them.
    /// </summary>
    [Fact]
    public async Task The_lines_not_seen_are_read_oldest_first_or_the_newest_of_them_with_how_many_are_left_behind()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        var a = await world.PlayerAsync(0, Ct);
        var b = await world.PlayerAsync(0, Ct);
        for (var i = 1; i <= 10; i++)
        {
            await chat.PostAsync(i % 2 == 0 ? b.Id : a.Id, $"line {i}", Ct);
            if (i == 5)
            {
                // Another game's window: not Tài Xỉu's chat.
                await using var elsewhere = db.App.CreateCommand($"INSERT INTO game.chat_message (game_id, player_id, body) VALUES (101, {a.Id}, 'elsewhere')");
                await elsewhere.ExecuteNonQueryAsync(Ct);
            }
        }

        var all = await chat.ReadUnseenAsync(0, [], 64, newest: false, Ct);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => $"line {i}"), all.Lines.Select(line => line.Body));
        Assert.Equal(0, all.Behind);
        long[] ids = [.. all.Lines.Select(line => line.Id)];

        var oldest = await chat.ReadUnseenAsync(0, [], 4, newest: false, Ct);
        Assert.Equal(ids[..4], oldest.Lines.Select(line => line.Id));
        Assert.Equal(6, oldest.Behind);

        // Above the second line, the fourth and the fifth read already: the third, and the sixth onwards.
        var unseen = await chat.ReadUnseenAsync(ids[1], [ids[3], ids[4]], 4, newest: false, Ct);
        Assert.Equal([ids[2], ids[5], ids[6], ids[7]], unseen.Lines.Select(line => line.Id));
        Assert.Equal(2, unseen.Behind);
        Assert.Equal([a.Id, b.Id, a.Id, b.Id], unseen.Lines.Select(line => line.PlayerId));
        Assert.Equal([$"name{a.Id}", $"name{b.Id}", $"name{a.Id}", $"name{b.Id}"], unseen.Lines.Select(line => line.DisplayName));
        Assert.All(unseen.Lines, line => Assert.InRange(line.WrittenAt, all.Lines[0].WrittenAt, unseen.SeenAt));

        // Skipping ahead: the newest four of the same, oldest first in the answer; the two left behind are older.
        var skipped = await chat.ReadUnseenAsync(ids[1], [ids[3], ids[4]], 4, newest: true, Ct);
        Assert.Equal(ids[6..], skipped.Lines.Select(line => line.Id));
        Assert.Equal(2, skipped.Behind);

        var none = await chat.ReadUnseenAsync(ids[9], [], 4, newest: false, Ct);
        Assert.Empty(none.Lines);
        Assert.Equal(0, none.Behind);
        Assert.InRange(none.SeenAt, skipped.SeenAt, await NowAsync(db));
    }

    /// <summary>
    /// A line shows when its INSERT commits, not in the order of the ids: one whose statement is still open is under an id
    /// BELOW a line already read. Reading "above the highest id read" never found it; a narrator finds it by asking for
    /// what it has not seen above an id it keeps lower.
    /// </summary>
    [Fact]
    public async Task A_line_committed_after_a_line_with_a_higher_id_was_read_is_among_the_lines_not_seen()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        var a = await world.PlayerAsync(0, Ct);
        var b = await world.PlayerAsync(0, Ct);
        await using var slow = await db.App.OpenConnectionAsync(Ct);
        await using var open = await slow.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand($"INSERT INTO game.chat_message (game_id, player_id, body) VALUES (100, {a.Id}, 'first')", slow, open))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await chat.PostAsync(b.Id, "second", Ct);
        var read = await chat.ReadUnseenAsync(0, [], 64, newest: false, Ct);
        var second = Assert.Single(read.Lines);
        Assert.Equal("second", second.Body);

        await open.CommitAsync(Ct);
        var late = Assert.Single((await chat.ReadUnseenAsync(0, [second.Id], 64, newest: false, Ct)).Lines);

        Assert.Equal("first", late.Body);
        Assert.True(late.Id < second.Id, $"The line committed late has id {late.Id}, not below {second.Id}.");
        // Stamped when it was inserted, not when it showed: how long it has waited counts from its writing.
        Assert.True(late.WrittenAt <= second.WrittenAt);
    }

    /// <summary>
    /// The crowd's names chat in the face bots' place (P7d): a crowd name — a player row of kind 3 and nothing else, no login,
    /// no wallet — writes a line as anyone does, read back under its display name.
    /// </summary>
    [Fact]
    public async Task A_crowd_name_with_neither_login_nor_wallet_writes_a_line_read_back_under_its_display_name()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using (var insert = db.Admin.CreateCommand(
            "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES (777, 3, 'crowd777', 'crowdname777', repeat('h', 20), 'zzhhhmmm', '777')"))
        {
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
        }

        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        await chat.PostAsync(777, "tài đi ae", Ct);

        var line = Assert.Single((await chat.ReadNewestAsync(15, Ct)).Lines);
        Assert.Equal((777L, "crowdname777", "tài đi ae"), (line.PlayerId, line.DisplayName, line.Body));
        Assert.Equal(line.Id, Assert.Single((await chat.ReadUnseenAsync(0, [], 64, newest: false, Ct)).Lines).Id);
    }

    [Fact]
    public async Task A_line_longer_than_the_clients_input_box_is_refused_by_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);

        await chat.PostAsync(player.Id, new string('a', 50), Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => chat.PostAsync(player.Id, new string('a', 51), Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal("ck_chat_message_body", refused.ConstraintName);
    }

    /// <summary>The database's clock, now.</summary>
    private static async Task<DateTimeOffset> NowAsync(TestDatabase db) =>
        new(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), TimeSpan.Zero);

    [Theory]
    [InlineData("UPDATE game.chat_message SET body = 'rewritten'")]
    [InlineData("DELETE FROM game.chat_message")]
    [InlineData("INSERT INTO game.chat_message (id, game_id, player_id, body) OVERRIDING SYSTEM VALUE VALUES (1, 100, 1, 'x')")]
    public async Task The_runtime_role_cannot_rewrite_delete_or_place_a_chat_line(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand(sql);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }
}

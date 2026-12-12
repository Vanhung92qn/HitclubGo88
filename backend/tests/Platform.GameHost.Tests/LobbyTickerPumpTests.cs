using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker pump against real PostgreSQL (News &amp; Mail lane, "Notify"): a host builds the admin's enabled lines at the first
/// tick, DOMAIN.COM put as the site's host; the same set read again pushes nothing; a shorter set — 8 lines down to 2, or none — is
/// pushed as it is (the client wraps its index on the current length: LobbyViewController.ts:1965); a line naming the domain is left
/// out when there is none.
/// </summary>
public sealed class LobbyTickerPumpTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Domain = "VARDER4.ONLINE";

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    [Fact]
    public async Task The_first_tick_pushes_the_enabled_lines_in_order_and_the_same_set_again_pushes_nothing()
    {
        // Dropping the pump's "did it change" comparison turns the second assertion RED: every tick would push to every lobby.
        await using var db = await fixture.CreateDatabaseAsync();
        await LineAsync(db, "Xu ảo, bảo mật tối đa tại DOMAIN.COM", position: 1);
        await LineAsync(db, "Câu đang tắt", position: 2, enabled: false);
        await LineAsync(db, "Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM", position: 3);

        var board = new TickerBoard(SunwinSocketDialect.Instance);
        var pump = Pump(db, board, Domain);

        Assert.Empty(board.Lines);
        Assert.True(await pump.TickAsync(Ct));
        Assert.Equal(
            ["Xu ảo, bảo mật tối đa tại VARDER4.ONLINE", "Trải nghiệm và xem trực tiếp bóng đá tại VARDER4.ONLINE"],
            board.Lines);

        Assert.False(await pump.TickAsync(Ct)); // nothing changed: no cmd 104
    }

    [Fact]
    public async Task Eight_lines_down_to_two_and_then_none_are_pushed_as_they_are()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        for (var i = 1; i <= 8; i++)
        {
            await LineAsync(db, $"Thông báo {i}", position: i);
        }

        var board = new TickerBoard(SunwinSocketDialect.Instance);
        var pump = Pump(db, board, Domain);
        Assert.True(await pump.TickAsync(Ct));
        Assert.Equal(8, board.Lines.Count);

        await ExecuteAsync(db, "UPDATE game.lobby_notify_line SET enabled = false WHERE position > 2");
        Assert.True(await pump.TickAsync(Ct));
        Assert.Equal(["Thông báo 1", "Thông báo 2"], board.Lines);

        await ExecuteAsync(db, "DELETE FROM game.lobby_notify_line");
        Assert.True(await pump.TickAsync(Ct));
        Assert.Empty(board.Lines); // the state the client lived in before Phase 2a
    }

    [Fact]
    public async Task Without_a_domain_a_line_naming_it_is_left_out_and_the_others_stay()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await LineAsync(db, "Chào mừng đến với sảnh!", position: 1);
        await LineAsync(db, "Xu ảo tại DOMAIN.COM", position: 2);

        var board = new TickerBoard(SunwinSocketDialect.Instance);
        Assert.True(await Pump(db, board, domain: null).TickAsync(Ct));
        Assert.Equal(["Chào mừng đến với sảnh!"], board.Lines);
    }

    [Fact]
    public async Task A_maintenance_window_running_or_beginning_within_two_hours_is_told_before_the_admins_lines()
    {
        // B10 (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23). Dropping the maintenance lines from the pump turns the first assertion RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await LineAsync(db, "Chào mừng đến với sảnh!", position: 1);
        await WindowAsync(db, game: 2, "-10 minutes", "50 minutes");          // running
        await WindowAsync(db, game: null, "1 hour", "2 hours");               // the whole site, within the notice
        await WindowAsync(db, game: 4, "3 hours", "4 hours");                 // beyond the notice: not yet
        await WindowAsync(db, game: 5, "30 minutes", "1 hour", cancelled: true);
        await WindowAsync(db, game: 7, "-2 hours", "-1 hour");                // over

        var board = new TickerBoard(SunwinSocketDialect.Instance);
        var pump = Pump(db, board, Domain);
        Assert.True(await pump.TickAsync(Ct));
        Assert.Equal(3, board.Lines.Count);
        Assert.StartsWith("Sâm Lốc đang tạm đóng để bảo trì đến ", board.Lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Hệ thống sẽ bảo trì từ ", board.Lines[1], StringComparison.Ordinal);
        Assert.Equal("Chào mừng đến với sảnh!", board.Lines[2]);

        // Cancelled: its line goes at the next tick.
        await ExecuteAsync(db, "UPDATE game.maintenance_window SET cancelled_at = clock_timestamp(), cancelled_by = 1, cancelled_by_name = 'test' WHERE game_id = 2");
        Assert.True(await pump.TickAsync(Ct));
        Assert.Equal(2, board.Lines.Count);
        Assert.StartsWith("Hệ thống sẽ bảo trì từ ", board.Lines[0], StringComparison.Ordinal);
    }

    private static async Task WindowAsync(TestDatabase db, short? game, string startsIn, string endsIn, bool cancelled = false)
    {
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO game.maintenance_window
                   (request_id, game_id, starts_at, ends_at, created_by, created_by_name, cancelled_at, cancelled_by, cancelled_by_name)
            SELECT gen_random_uuid(), $1, clock_timestamp() + $2::interval, clock_timestamp() + $3::interval, 1, 'test',
                   CASE WHEN $4 THEN clock_timestamp() END, CASE WHEN $4 THEN 1 END, CASE WHEN $4 THEN 'test' END
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game is { } id ? id : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = startsIn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = endsIn });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = cancelled });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static LobbyTickerPump Pump(TestDatabase db, TickerBoard board, string? domain) =>
        new(board, new LobbyDirectory(), new LobbyTickerStore(db.App, Calendar), new LobbyTickerOptions { Domain = domain }, new FakeTimeProvider(),
            NullLogger<LobbyTickerPump>.Instance);

    private static async Task LineAsync(TestDatabase db, string text, int position, bool enabled = true)
    {
        await using var command = db.Admin.CreateCommand(
            "INSERT INTO game.lobby_notify_line (text, enabled, position, created_by) VALUES ($1, $2, $3, 'test')");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = text });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = position });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}

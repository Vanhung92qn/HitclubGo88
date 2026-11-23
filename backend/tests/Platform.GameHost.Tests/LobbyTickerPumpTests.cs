using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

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

    [Fact]
    public async Task The_first_tick_pushes_the_enabled_lines_in_order_and_the_same_set_again_pushes_nothing()
    {
        // Dropping the pump's "did it change" comparison turns the second assertion RED: every tick would push to every lobby.
        await using var db = await fixture.CreateDatabaseAsync();
        await LineAsync(db, "Xu ảo, bảo mật tối đa tại DOMAIN.COM", position: 1);
        await LineAsync(db, "Câu đang tắt", position: 2, enabled: false);
        await LineAsync(db, "Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM", position: 3);

        var board = new TickerBoard();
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

        var board = new TickerBoard();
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

        var board = new TickerBoard();
        Assert.True(await Pump(db, board, domain: null).TickAsync(Ct));
        Assert.Equal(["Chào mừng đến với sảnh!"], board.Lines);
    }

    private static LobbyTickerPump Pump(TestDatabase db, TickerBoard board, string? domain) =>
        new(board, new LobbyDirectory(), new LobbyTickerStore(db.App), new LobbyTickerOptions { Domain = domain }, new FakeTimeProvider(),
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

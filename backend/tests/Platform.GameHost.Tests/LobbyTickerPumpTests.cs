using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker pump against real PostgreSQL (News &amp; Mail lane, Phase 2a): a host builds the lines at the first tick — a lobby
/// logging in right after has them, with no event — folding a recent real jackpot pop ahead of the virtual lines; a minute later the
/// set is different; the same minute twice builds the same set (so no needless push).
/// </summary>
public sealed class LobbyTickerPumpTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    [Fact]
    public async Task The_first_tick_builds_the_lines_with_the_real_pop_ahead_of_the_virtual_ones()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedCrowdNamesAsync(db, 30);
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
        // Code 16 (Bầu Cua) maps to a name and has no pop-shape trigger; decided an hour ago, inside the 24 h window.
        await PopAsync(db, code: 16, amount: 2_000_000_000, decidedAt: now.AddHours(-1));

        var board = new TickerBoard();
        var time = new FakeTimeProvider(now);
        var pump = Pump(db, board, time);

        Assert.Empty(board.Lines);
        await pump.TickAsync(Ct);

        Assert.Equal(new LobbyTickerOptions().MostLines, board.Lines.Count);
        Assert.StartsWith("Hũ Bầu Cua vừa nổ 2 tỷ!", board.Lines[0]); // the real pop leads
        Assert.Contains(board.Lines.Skip(1), line => line.Contains(" vừa ", StringComparison.Ordinal)); // the rest are virtual lines
    }

    [Fact]
    public async Task A_pop_older_than_the_window_is_not_shown_as_just_happened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedCrowdNamesAsync(db, 30);
        var now = new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero);
        await PopAsync(db, code: 16, amount: 2_000_000_000, decidedAt: now.AddDays(-2)); // two days ago — stale

        var board = new TickerBoard();
        var pump = Pump(db, board, new FakeTimeProvider(now));
        await pump.TickAsync(Ct);

        Assert.DoesNotContain(board.Lines, line => line.StartsWith("Hũ ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_minute_later_the_set_is_different_and_the_same_minute_builds_the_same_set()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedCrowdNamesAsync(db, 30);

        var board = new TickerBoard();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 5, 0, 0, TimeSpan.Zero));
        var pump = Pump(db, board, time);

        await pump.TickAsync(Ct);
        var first = board.Lines.ToArray();

        time.Advance(TimeSpan.FromMinutes(1));
        await pump.TickAsync(Ct);
        Assert.False(first.SequenceEqual(board.Lines)); // a new minute, a new set.
        var second = board.Lines.ToArray();

        await pump.TickAsync(Ct); // same minute again.
        Assert.True(second.SequenceEqual(board.Lines));
    }

    private static LobbyTickerPump Pump(TestDatabase db, TickerBoard board, TimeProvider time) =>
        new(board, new LobbyDirectory(), new LobbyTickerStore(db.App), new LobbyTickerOptions(), Calendar, time, NullLogger<LobbyTickerPump>.Instance);

    private static async Task SeedCrowdNamesAsync(TestDatabase db, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var id = 6_000_000_001 + i;
            await using var command = db.Admin.CreateCommand(
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                VALUES ($1, 3, 'crowd' || $1, 'khach' || $1, repeat('h', 20), $2, text2ltree($1::text))
                """);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = Invite(i) });
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    private static async Task PopAsync(TestDatabase db, int code, long amount, DateTimeOffset decidedAt)
    {
        await using (var pool = db.Admin.CreateCommand(
            "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES ($1, $2, 1, 0, now()) ON CONFLICT (game_id) DO NOTHING"))
        {
            pool.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)code });
            pool.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            await pool.ExecuteNonQueryAsync(Ct);
        }

        await using var pop = db.Admin.CreateCommand(
            """
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES ($1, 1, 1, 0, $3, 'test', 2, $3, $2, ARRAY[1,2,3]::smallint[])
            """);
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)code });
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        pop.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = decidedAt });
        await pop.ExecuteNonQueryAsync(Ct);
    }

    private static string Invite(int i) => "cd" + i.ToString("000000", System.Globalization.CultureInfo.InvariantCulture).Replace('0', 'b').Replace('1', 'c');
}

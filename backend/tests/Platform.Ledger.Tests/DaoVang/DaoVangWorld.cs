using Games.DaoVang;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.DaoVang;

/// <summary>
/// A board whose bombs are always the first cells: <see cref="Board.Draw"/> swaps cell <c>taken</c> with cell
/// <c>taken + NextBelow(20 − taken)</c>, so a source that always answers 0 leaves them where they are. With <c>m</c> bombs they
/// are cells 0 … m−1, and every cell from <c>m</c> up is gold.
/// </summary>
internal sealed class FirstCellsAreBombs : IRandomSource
{
    public int NextBelow(int exclusiveMax) => 0;
}

/// <summary>
/// One database with Đào Vàng's store over it, connected as the RUNTIME role like the hosts, its switch (closed by V880) opened.
/// Players are real rows (<see cref="TaiXiuWorld.PlayerAsync"/>) and the board is the one above, so a test names its own bombs.
/// </summary>
internal sealed class DaoVangWorld
{
    private DaoVangWorld(TestDatabase db, DaoVangOptions options)
    {
        Db = db;
        Players = new TaiXiuWorld(db);
        Options = options;
        Store = new DaoVangSessionStore(
            db.App,
            db.Ledger,
            BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
            TimeProvider.System,
            new FirstCellsAreBombs(),
            options,
            NullLogger<DaoVangSessionStore>.Instance);
    }

    public TestDatabase Db { get; }

    public TaiXiuWorld Players { get; }

    public DaoVangOptions Options { get; }

    public DaoVangSessionStore Store { get; }

    public static async Task<DaoVangWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, DaoVangOptions? options = null)
    {
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(DaoVangOptions.GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new DaoVangWorld(db, options ?? new DaoVangOptions());
    }

    /// <summary>Moves a session's deadline a minute into the past: its clock ran out. The guard allows it — only the board is frozen.</summary>
    public async Task MakeDueAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var update = Db.Admin.CreateCommand("UPDATE game.daovang_session SET deadline_at = now() - interval '1 minute' WHERE id = $1");
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
        Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>An admin's order waiting for a player's next session (V882), written as the admin host writes it. Returns its id.</summary>
    public async Task<long> OrderAsync(long playerId, int? mines, long? stake, int? gold, CancellationToken cancellationToken)
    {
        await using var insert = Db.Admin.CreateCommand(
            """
            INSERT INTO game.daovang_force (game_id, player_id, mines, stake, gold, created_by, note)
            VALUES (607, $1, $2, $3, $4, 'admin:tester', NULL)
            RETURNING id
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = mines is { } m ? (short)m : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = stake is { } s ? s : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gold is { } g ? (short)g : DBNull.Value });
        return (long)(await insert.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The shared auto-lose dial for the game (game.result_control, 0–100): what the Auto thua page sets.</summary>
    public async Task AutoLoseAsync(int percent, CancellationToken cancellationToken)
    {
        await using var upsert = Db.Admin.CreateCommand(
            """
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (607, $1, $2, 'admin:tester')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            """);
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = percent > 0 });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)percent });
        Assert.Equal(1, await upsert.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>One column of an order row.</summary>
    public async Task<T> OrderRowAsync<T>(long orderId, string column)
    {
        await using var command = Db.Admin.CreateCommand($"SELECT {column} FROM game.daovang_force WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = orderId });
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public Task<long> MainAsync(TestPlayer player, CancellationToken cancellationToken) => Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    public async Task<long> EscrowAsync(long sessionId, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.DaoVangSessionEscrow, sessionId, cancellationToken) ?? 0;

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.HouseCapital, null, cancellationToken) ?? 0;

    public async Task<T> RowAsync<T>(long sessionId, string column)
    {
        await using var command = Db.Admin.CreateCommand($"SELECT {column} FROM game.daovang_session WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

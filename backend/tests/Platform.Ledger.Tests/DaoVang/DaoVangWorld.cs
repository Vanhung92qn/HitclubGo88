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

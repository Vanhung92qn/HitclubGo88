using Games.TrenDuoi;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.TrenDuoi;

/// <summary>Cards in the order given, then 9♠ for ever; the game's guess always up when it has the choice.</summary>
internal sealed class ScriptedCards : IRandomSource
{
    public const int Nine = 32;

    private readonly Queue<int> _cards = new();

    public void Next(params int[] cards)
    {
        lock (_cards)
        {
            foreach (var card in cards)
            {
                _cards.Enqueue(card);
            }
        }
    }

    public int NextBelow(int exclusiveMax)
    {
        lock (_cards)
        {
            return exclusiveMax == Card.Kinds ? (_cards.TryDequeue(out var card) ? card : Nine) : exclusiveMax - 1;
        }
    }
}

/// <summary>
/// One database with Trên Dưới's store over it, connected as the RUNTIME role like the hosts, its switch (closed by V180)
/// opened. Players are real rows (<see cref="TaiXiuWorld.PlayerAsync"/>).
/// </summary>
internal sealed class TrenDuoiWorld
{
    public static readonly TrenDuoiOptions NoQuiet = new() { Quiet = TimeSpan.Zero };

    private TrenDuoiWorld(TestDatabase db, TrenDuoiOptions options, ITrenDuoiCardLever? lever)
    {
        Db = db;
        Players = new TaiXiuWorld(db);
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        Store = lever is null
            ? new TrenDuoiSessionStore(db.App, db.Ledger, calendar, TimeProvider.System, Cards, options, NullLogger<TrenDuoiSessionStore>.Instance)
            : new TrenDuoiSessionStore(db.App, db.Ledger, calendar, TimeProvider.System, Cards, options, NullLogger<TrenDuoiSessionStore>.Instance, lever);
    }

    public TestDatabase Db { get; }

    public TaiXiuWorld Players { get; }

    public ScriptedCards Cards { get; } = new();

    public TrenDuoiSessionStore Store { get; }

    public static async Task<TrenDuoiWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, TrenDuoiOptions? options = null, ITrenDuoiCardLever? lever = null)
    {
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new TrenDuoiWorld(db, options ?? NoQuiet, lever);
    }

    /// <summary>A session open on <paramref name="first"/>, whose next card is <paramref name="next"/>.</summary>
    public async Task<(TestPlayer Player, Guid Watch, TrenDuoiOpened Session)> OpenAsync(long funds, long stake, int first, int next, CancellationToken cancellationToken)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        var watch = Guid.NewGuid();
        Cards.Next(first, next);
        var open = await Store.OpenAsync(player.Id, player.LoginId, stake, watch, cancellationToken);
        return (player, watch, open.Session ?? throw new InvalidOperationException($"The session did not open: {open.Refusal}."));
    }

    /// <summary>Moves a session's deadline a minute into the past — as the owner, its triggers off: its time ran out.</summary>
    public async Task MakeDueAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand("UPDATE game.trenduoi_session SET deadline_at = now() - interval '1 minute' WHERE id = $1", connection, transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task<long> MainAsync(TestPlayer player, CancellationToken cancellationToken) => Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    public async Task<long> EscrowAsync(long sessionId, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.TrenDuoiSessionEscrow, sessionId, cancellationToken) ?? throw new InvalidOperationException("No escrow.");

    public async Task<long> PoolAsync(long stake, CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.JackpotReal, TrenDuoiOptions.JackpotOwnerBase + stake, cancellationToken) ?? throw new InvalidOperationException("No pool.");

    public async Task<long> HouseAsync(CancellationToken cancellationToken) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.HouseCapital, null, cancellationToken) ?? 0;

    public async Task<T> RowAsync<T>(long sessionId, string column)
    {
        await using var command = Db.Admin.CreateCommand($"SELECT {column} FROM game.trenduoi_session WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public async Task<long> TransactionsAsync(long sessionId)
    {
        await using var command = Db.Admin.CreateCommand($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TrenDuoiSession} AND reference_id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sessionId });
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>A guess from a socket that has seen every step: the store asks what it saw.</summary>
    public async Task<TrenDuoiGuess> GuessAsync(long sessionId, long playerId, Guid watch, Direction direction, CancellationToken cancellationToken) =>
        await Store.GuessAsync(sessionId, playerId, watch, direction, await RowAsync<int>(sessionId, "step"), cancellationToken);

    /// <summary>A stop from a socket that has seen every step.</summary>
    public async Task<TrenDuoiStop> StopAsync(long sessionId, long playerId, Guid watch, CancellationToken cancellationToken) =>
        await Store.StopAsync(sessionId, playerId, watch, await RowAsync<int>(sessionId, "step"), cancellationToken);

    /// <summary>A statement as the RUNTIME role, as a host would send it.</summary>
    public async Task ExecuteAsAppAsync(string sql)
    {
        await using var command = Db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}

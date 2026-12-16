using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// One database with a Bau Cua version's store over it, connected as the RUNTIME role like the hosts. Players are real rows
/// (made the way Tai Xiu's tests make them); the game's switch, closed by its migration, is opened. Round times move as the
/// OWNER with the triggers off (<see cref="ShiftAsync"/>) so a test need not wait for a phase. Two worlds over one database
/// play two versions side by side (2012 and the Bonus version, 3012: BauCuaBonusStoreTests.BonusWorldAsync).
/// </summary>
internal sealed class BauCuaWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>The game whose rounds the tests play: Bầu Cua FourReels, whose every round opens with four cells (V640).</summary>
    public const short GameId = 2012;

    /// <summary>
    /// The four cells a round of a four-reel store opens with when the test names none (<see cref="OpenAsync"/>): no four alike,
    /// so no round of them pops a jackpot.
    /// </summary>
    public static readonly BauCuaReels Cells = new(Animal.Fish, Animal.Gourd, Animal.Crab, Animal.Deer);

    private BauCuaWorld(TestDatabase db, short game, ReelLayout layout, IConfiguration? configuration)
        : this(db, game, new BauCuaRoundStore(db.App, db.Ledger, TimeProvider.System, game, configuration, layout: layout))
    {
    }

    private BauCuaWorld(TestDatabase db, short game, BauCuaRoundStore store)
    {
        Db = db;
        Game = game;
        Store = store;
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    /// <summary>The version this world's store plays: <see cref="GameId"/> unless the test asks for another.</summary>
    public short Game { get; }

    public BauCuaRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>
    /// The world of <paramref name="game"/>, its switch opened; its store opens its rounds with the version's <paramref name="layout"/>
    /// of reels (FourReels, 2012: <see cref="ReelLayout.Four"/>) and reads the admin's levers from <paramref name="configuration"/>.
    /// </summary>
    public static async Task<BauCuaWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, short game = GameId, ReelLayout layout = ReelLayout.Four, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));
        return new BauCuaWorld(db, game, layout, configuration);
    }

    /// <summary>A world over a store the test builds itself — a version with bonus cells, levers, a scripted draw — for <paramref name="game"/>.</summary>
    public static async Task<BauCuaWorld> CreateAsync(TestDatabase db, short game, Func<TestDatabase, BauCuaRoundStore> store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));
        return new BauCuaWorld(db, game, store(db));
    }

    public async Task<BauCuaLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>
    /// The tests' own schedule, not the game's (<see cref="RoundSchedule.Default"/>, tuned against the client): the shifts
    /// the tests make — 2 s into betting, 22 s past the close — are counted on this one.
    /// </summary>
    public static readonly RoundSchedule Schedule = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        reveal: TimeSpan.FromSeconds(8),
        finish: TimeSpan.FromSeconds(2));

    /// <summary>A round of <paramref name="dice"/>; a four-reel store's with the four <see cref="Cells"/>.</summary>
    public async Task<BauCuaRoundRecord> OpenAsync(BauCuaLease lease, Dice dice, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, dice, Store.Layout == ReelLayout.Four ? Cells : null, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started (<see cref="Schedule"/>'s phase 0 is one second).</summary>
    public async Task<BauCuaRoundRecord> BettingAsync(BauCuaLease lease, Dice dice, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, dice, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(2), cancellationToken);
        return round;
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease
    /// was there all along (a lease taken after this call was not, for a close it moved into the past).
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.baucua_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', betting_at = betting_at - $2 * interval '1 millisecond',
                   closes_at = closes_at - $2 * interval '1 millisecond', reveals_at = reveals_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await using (var lease = new NpgsqlCommand(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = Game });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public static BetRequest Request(TestPlayer player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    public static BauCuaBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<BauCuaBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), GateLimits.Default, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.BauCuaRoundEscrow, roundId, cancellationToken);

    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 31");
}

using Games.Sicbo;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// One database with Sicbo's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the
/// way Tài Xỉu's tests make them, <see cref="TaiXiuWorld.PlayerAsync"/>); the game's switch, closed by V014, is opened.
/// Round times move as the OWNER with the triggers off (<see cref="ShiftAsync"/>) — the transition trigger lets nobody
/// else touch a schedule — so a test need not wait for a phase.
/// </summary>
internal sealed class SicboWorld
{
    public const long MinimumStake = 1_000;

    private SicboWorld(TestDatabase db)
    {
        Db = db;
        Store = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public SicboRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<SicboWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SicboRoundStore.GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new SicboWorld(db);
    }

    public static RoundDraw Draw(Dice dice, RoundBonus? bonus = null) => new(dice, bonus, new string('a', Commitment.KeyLength));

    public async Task<SicboLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<SicboRoundRecord> OpenAsync(SicboLease lease, RoundDraw draw, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, RoundSchedule.Measured, MinimumStake, draw, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started.</summary>
    public async Task<SicboRoundRecord> BettingAsync(SicboLease lease, RoundDraw draw, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, draw, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(6), cancellationToken);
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
            UPDATE game.sicbo_round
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
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = 407",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public static BetRequest Request(TestPlayer player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    public static SicboBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<SicboBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), GateLimits.Measured, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.SicboRoundEscrow, roundId, cancellationToken);

    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 31");
}

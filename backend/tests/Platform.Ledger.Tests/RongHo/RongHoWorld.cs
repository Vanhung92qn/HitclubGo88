using Games.RongHo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// One database with Rồng Hổ's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the
/// way Tài Xỉu's tests make them); the game's lease and switch are made as a migration adding the game makes them (V100,
/// V1075), and the switch is opened. Round times move as the OWNER with the triggers off (<see cref="ShiftAsync"/>) so a test
/// need not wait for a phase.
/// <para>
/// A world is of ONE version: the Dual bundle (<see cref="GameId"/> 507, seven gates, five gems, no MD5) by default, or the
/// Ktek bundle (<see cref="KtekGameId"/> 2507, nineteen gates, no gems, an MD5 of its own). Both play on the family's tables;
/// what tells them apart is the <see cref="IRongHoBoard"/> the store was built with.
/// </para>
/// </summary>
internal sealed class RongHoWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>
    /// The gid the family's tables, reconciler and jackpot trigger (V104) know. The line has no game 507 since V734: the family's
    /// store, reconciler and compaction stay for a later version, so <see cref="CreateAsync"/> makes the lease and switch rows a
    /// migration adding the game would.
    /// </summary>
    public const short GameId = 507;

    /// <summary>The Ktek bundle's canonical id (V1075): the family's second house version, on the same tables.</summary>
    public const short KtekGameId = 2_507;

    private RongHoWorld(TestDatabase db, IConfiguration? configuration, short game, IRongHoBoard board)
    {
        Db = db;
        Game = game;
        Board = board;
        Store = new RongHoRoundStore(db.App, db.Ledger, TimeProvider.System, game, board, configuration);
        History = new RongHoHistoryStore(db.App, game, board);
        Players = new TaiXiuWorld(db);
    }

    /// <summary>The version this world plays: 507 or 2507.</summary>
    public short Game { get; }

    /// <summary>Its board — the gates it has and what they pay.</summary>
    public IRongHoBoard Board { get; }

    /// <summary>The version's per-gate ceilings, numbered for ITS gates.</summary>
    public GateLimits Limits => ReferenceEquals(Board, DualBoard.Instance) ? GateLimits.Default : Games.RongHo.Ktek.RongHoKtekVariant.Limits;

    /// <summary>The five gems a round of this version carries: the Dual bundle's, or none.</summary>
    public SlotGems? RoundGems => ReferenceEquals(Board, DualBoard.Instance) ? Gems : null;

    public TestDatabase Db { get; }

    public RongHoRoundStore Store { get; }

    public RongHoHistoryStore History { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close may force a result: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <param name="version">507 (the Dual bundle, the default) or <see cref="KtekGameId"/>.</param>
    public static async Task<RongHoWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null, short version = GameId)
    {
        IRongHoBoard board = version switch
        {
            GameId => DualBoard.Instance,
            KtekGameId => Games.RongHo.Ktek.RongHoKtekBoard.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(version), version, "Rồng Hổ has two house versions: 507 and 2507."),
        };

        // As V100 and V1075 add a game: its lease row, and its switch closed. A second world on the same database finds them made.
        await using (var game = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.lease (game_id) VALUES ({version}) ON CONFLICT (game_id) DO NOTHING;
            INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
            VALUES ({version}, false, now(), 'the tests', 'Rong Ho is brought in closed, as its migration brought it')
            ON CONFLICT (game_id) DO NOTHING;
            """))
        {
            await game.ExecuteNonQueryAsync(cancellationToken);
        }

        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(version, open: true, "the tests", "open for the tests", cancellationToken));
        return new RongHoWorld(db, configuration, version, board);
    }

    public async Task<RongHoLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>
    /// The tests' own schedule, not the game's: the shifts the tests make — 2 s into betting, 32 s past the open — are counted
    /// on this one.
    /// </summary>
    public static readonly RoundSchedule Schedule = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        reveal: TimeSpan.FromSeconds(8),
        finish: TimeSpan.FromSeconds(2));

    public static readonly SlotGems Gems = new(1, 2, 3, 4, 5);

    public static Coup Deal(string dragon, string tiger) => new(Card.FromWire(dragon), Card.FromWire(tiger));

    /// <summary>The key a Ktek round commits with: the tests' own, so the hash is worked out from a known string.</summary>
    public const string Key = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJK";

    /// <summary>The commitment a round of this version publishes: the Ktek bundle's, or none.</summary>
    public RoundCommitment? CommitmentFor(Coup coup) =>
        ReferenceEquals(Board, DualBoard.Instance)
            ? null
            : new RoundCommitment(Key, 5, Games.RongHo.Ktek.RongHoKtekCommitment.Md5Of(coup, Key, 5));

    public async Task<RongHoRoundRecord> OpenAsync(RongHoLease lease, Coup coup, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, coup, RoundGems, CommitmentFor(coup), cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started (<see cref="Schedule"/>'s phase 0 is one second).</summary>
    public async Task<RongHoRoundRecord> BettingAsync(RongHoLease lease, Coup coup, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, coup, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(2), cancellationToken);
        return round;
    }

    /// <summary>Closes a round taking bets and settles it: its whole schedule moved into the past first.</summary>
    public async Task CloseAndSettleAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(32), cancellationToken);
        Assert.True(await Store.CloseAsync(lease, roundId, cancellationToken));
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease
    /// was there all along.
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
            UPDATE game.rongho_round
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

    public static BetRequest Request(TestPlayer player, long index, params (Gate Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. stakes.Select(s => new BetStake((int)s.Gate, s.Amount))]);

    /// <summary>A request on the Ktek bundle's gates.</summary>
    public static BetRequest KtekRequest(TestPlayer player, long index, params (Games.RongHo.Ktek.RongHoKtekGate Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. stakes.Select(s => new BetStake((int)s.Gate, s.Amount))]);

    /// <summary>A request on a gate id as a number — what a client of the other version would send.</summary>
    public static BetRequest RequestOn(TestPlayer player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    public static RongHoBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<RongHoBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), Limits, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.RongHoRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({Game}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now())");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Writes a pending set result as the OWNER for the round taking bets (V104: an override names its round) — a coup kind, or
    /// the two cards — and returns its id.
    /// </summary>
    public Task<long> SetResultAsync(CoupKind? kind, Coup? cards, CancellationToken cancellationToken = default) =>
        SetResultForAsync(null, kind, cards, cancellationToken);

    /// <summary>A pending set result for round <paramref name="roundId"/> — null: the round taking bets — written as the OWNER.</summary>
    public async Task<long> SetResultForAsync(long? roundId, CoupKind? kind, Coup? cards, CancellationToken cancellationToken = default)
    {
        var values = kind is { } k
            ? $"{(short)k}, NULL, NULL"
            : $"NULL, {cards!.Value.DragonCard.Kind}, {cards.Value.TigerCard.Kind}";
        var round = roundId is { } id
            ? $"{id}"
            : $"(SELECT r.id FROM game.rongho_round AS r WHERE r.game_id = {Game} AND r.status = 1 ORDER BY r.gn DESC LIMIT 1)";
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.rongho_result_override (game_id, round_id, coup_kind, dragon_card, tiger_card, created_by) VALUES ({Game}, {round}, {values}, 'admin:tester') RETURNING id");
        return (long)(await insert.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>An override's reason ("" unless cancelled with one).</summary>
    public Task<string> OverrideReasonAsync(long id) => Db.ScalarAsync<string>($"SELECT coalesce(reason, '') FROM game.rongho_result_override WHERE id = {id}");

    /// <summary>An override's status (1 pending, 2 applied, 3 cancelled) and the round it was applied to.</summary>
    public async Task<(short Status, long? AppliedRound)> OverrideAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var read = Db.Admin.CreateCommand($"SELECT status, applied_round_id FROM game.rongho_result_override WHERE id = {id}");
        await using var reader = await read.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt16(0), reader.IsDBNull(1) ? null : reader.GetInt64(1));
    }
}

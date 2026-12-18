using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// One database with a Xóc Đĩa version's stores over it — its rounds' and its chat's — connected as the RUNTIME role like the
/// hosts: SevenGates' (2009), the version these tests play. Players are real rows (made the way Tài Xỉu's tests make them,
/// <see cref="TaiXiuWorld.PlayerAsync"/>); the version's switch, closed by its migration, is opened. Round times move as the
/// OWNER with the triggers off (<see cref="ShiftAsync"/>) so a test need not wait for a phase.
/// </summary>
internal sealed class XocDiaWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>SevenGates' game: gid 2009, ten rooms — six tables (V585), four house rooms (V800).</summary>
    public const short GameId = 2009;

    public const short Rooms = 10;

    // 2009's tables by the index game.xocdia_round.room holds, named by their stake.
    public const short Table100 = 0;
    public const short Table1K = 1;
    public const short Table5K = 2;
    public const short Table10K = 3;

    private XocDiaWorld(TestDatabase db, IConfiguration? configuration, IRandomSource? slotRandom)
    {
        Db = db;
        Store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, Rooms, configuration, slotRandom);
        Chat = new XocDiaChatStore(db.App, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public XocDiaRoundStore Store { get; }

    public XocDiaChatStore Chat { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>
    /// The world over <paramref name="db"/>, its switch opened. <paramref name="configuration"/>: the store's levers (sign-up closed lets a
    /// set-cầu act); <paramref name="slotRandom"/>: where the Phoenix room's slot cells come from, scripted by a test.
    /// </summary>
    public static async Task<XocDiaWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null, IRandomSource? slotRandom = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new XocDiaWorld(db, configuration, slotRandom);
    }

    /// <summary>A round drawn with the given coins and a fixed key.</summary>
    public static RoundDraw Draw(Coins coins) => new(coins, new string('a', Commitment.KeyLength));

    /// <summary>Four coins by white count (rt): rt white then the rest red — any arrangement with that rt wins the same gates.</summary>
    public static Coins CoinsWithWhiteCount(int rt)
    {
        var faces = new CoinFace[4];
        for (var i = 0; i < 4; i++)
        {
            faces[i] = i < rt ? CoinFace.White : CoinFace.Red;
        }

        return new Coins(faces[0], faces[1], faces[2], faces[3]);
    }

    public async Task<XocDiaLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<XocDiaRoundRecord> OpenAsync(XocDiaLease lease, short room, RoundDraw draw, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, room, RoundSchedule.Default, MinimumStake, draw, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round in a room, its betting started (shaking is 3 s; move 6 s on).</summary>
    public async Task<XocDiaRoundRecord> BettingAsync(XocDiaLease lease, short room, RoundDraw draw, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, room, draw, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(6), cancellationToken);
        return round;
    }

    /// <summary>Moves every instant of a round <paramref name="back"/> in time, and the stamp of its version's lease with it.</summary>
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
            UPDATE game.xocdia_round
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
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = Store.GameId });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public static BetRequest Request(TestPlayer player, params (int Gate, long Amount)[] increments) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, [.. increments.Select(i => new BetIncrement(i.Gate, i.Amount))]);

    public static XocDiaBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<XocDiaBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.XocDiaRoundEscrow, roundId, cancellationToken);

    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 31");
}

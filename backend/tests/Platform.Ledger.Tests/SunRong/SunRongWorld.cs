using Games.SunRong;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.SunRong;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// One database with Sun Rồng's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way
/// Tài Xỉu's tests make them); the game's switch, closed by its migration, is opened. Round times move as the OWNER with the
/// triggers off (<see cref="ShiftAsync"/>) so a test need not wait for a phase; everything that decides still reads the
/// database's clock.
/// </summary>
internal sealed class SunRongWorld
{
    /// <summary>Sun Rồng, the game V230 adds (its lease and switch rows).</summary>
    public const short GameId = 501;

    public const long MinimumStake = BetAdmission.LeastStake;

    public const long MaximumStake = BetAdmission.MostStake;

    private SunRongWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new SunRongRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, configuration);
        History = new SunRongHistoryStore(db.App, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public SunRongRoundStore Store { get; }

    public SunRongHistoryStore History { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>The game's own schedule: 25 s of betting, the spin, 7 s of result.</summary>
    public static RoundSchedule Schedule => RoundSchedule.Default;

    /// <summary>A store whose close applies the admin's levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <param name="configuration">The lab gate the store reads (<see cref="SignUpClosed"/>); null: no lever, ever.</param>
    public static async Task<SunRongWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new SunRongWorld(db, configuration);
    }

    /// <summary>
    /// The admin's colour for the round taking bets, through V232's set function — run by the owner, it runs as its own owner,
    /// result_setter —, its answer as JSON: {"id","gn"} or {"refused"}.
    /// </summary>
    public Task<string> SetResultAsync(Gem gem) =>
        Db.ScalarAsync<string>($"SELECT game.admin_set_sunrong_result({GameId}::smallint, {(short)gem}::smallint, 'admin:tester', NULL)::text");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER (the admin page's row).</summary>
    public Task ArmAutoLoseAsync(int percent) => Db.ScalarAsync<int>(
        $"""
        WITH armed AS (
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at)
            VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now())
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            RETURNING 1)
        SELECT count(*)::int FROM armed
        """);

    /// <summary>The game's orders, oldest first: kind, status, colour, the colour the wheel had drawn, why cancelled.</summary>
    public async Task<IReadOnlyList<(short Kind, short Status, short Gem, short? FromGem, string? Reason, long RoundId)>> OrdersAsync()
    {
        var orders = new List<(short, short, short, short?, string?, long)>();
        await using var command = Db.Admin.CreateCommand(
            $"SELECT kind, status, gem, from_gem, reason, round_id FROM game.sunrong_result_override WHERE game_id = {GameId} ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            orders.Add((reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt16(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetInt64(5)));
        }

        return orders;
    }

    public async Task<SunRongLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<SunRongRoundRecord> OpenAsync(SunRongLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, MaximumStake, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>
    /// A turn that stops on <paramref name="gem"/>'s first segment with stop style <paramref name="stopStyle"/>, the slot's gems
    /// never alike: what a test closes a round with.
    /// </summary>
    public static Spin On(Gem gem, int stopStyle = 1) =>
        new(Wheel.SegmentsOf(gem)[0], stopStyle, new JackpotGems(Gem.Yellow, Gem.Pink, Gem.Red));

    /// <summary>A request of <paramref name="player"/> in <paramref name="round"/>, a new request id.</summary>
    public static SunRongBetRequest Bet(TestPlayer player, SunRongRoundRecord round, params (Gem Gem, long Amount)[] stakes) =>
        new(Guid.NewGuid(), round.Id, round.Gn, player.LoginId, player.Id, [.. stakes.Select(s => new BetStake(s.Gem, s.Amount))]);

    /// <summary>What a player holds, colour by colour (by code), in code order: what a test compares.</summary>
    public static (int Gem, long Amount)[] Sorted(IReadOnlyDictionary<int, long> holding) =>
        [.. holding.OrderBy(p => p.Key).Select(p => (p.Key, p.Value))];

    /// <summary>Closes a round taking bets with <paramref name="spin"/>: its betting moved into the past first.</summary>
    public async Task<SunRongTurn> CloseAsync(SunRongLease lease, long roundId, Spin spin, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, Schedule.Betting, cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, spin, Schedule, cancellationToken);
        Assert.True(close.Closed);
        return close.Turn!;
    }

    /// <summary>Closes a round taking bets and settles it: each phase moved into the past first.</summary>
    public async Task CloseAndSettleAsync(SunRongLease lease, long roundId, Spin spin, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, spin, cancellationToken);
        await ShiftAsync(roundId, RoundSchedule.LongestSpin, cancellationToken);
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
            UPDATE game.sunrong_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond', settled_at = settled_at - $2 * interval '1 millisecond',
                   voided_at = voided_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await using (var bets = new NpgsqlCommand(
            "UPDATE game.sunrong_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1",
            connection,
            transaction))
        {
            bets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            bets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await bets.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var lease = new NpgsqlCommand(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.SunRongRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}), 0)");

    /// <summary>The round's ledger transactions, by kind.</summary>
    public Task<long> TransactionsAsync(long roundId, TransactionKind kind) => Db.ScalarAsync<long>(
        $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SunRongRound} AND reference_id = {roundId} AND kind = {(short)kind}");

    /// <summary>Every transaction of the game's rounds sums to zero, entry by entry; returns how many there are.</summary>
    public async Task<long> AssertBooksBalanceAsync()
    {
        var unbalanced = await Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = {LedgerReferenceKind.SunRongRound} GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """);
        Assert.Equal(0, unbalanced);
        return await Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SunRongRound}");
    }
}

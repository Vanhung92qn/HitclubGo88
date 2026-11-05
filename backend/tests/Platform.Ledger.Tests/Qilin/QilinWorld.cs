using Games.Qilin;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Qilin;

/// <summary>
/// One database with Kỳ Lân's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài
/// Xỉu's tests make them); the game's switch, closed by its migration, is opened. Round times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait for a phase; everything that decides still reads the database's clock.
/// </summary>
internal sealed class QilinWorld
{
    /// <summary>Kỳ Lân, the game V290 adds (its lease and switch rows).</summary>
    public const short GameId = 508;

    public const long MinimumStake = BetAdmission.LeastStake;

    public const long MaximumStake = BetAdmission.MostStake;

    /// <summary>The gems a test closes an ordinary round with: never alike.</summary>
    public static readonly SlotGems Gems = new(Gate.Yellow, Gate.Blue, Gate.Red);

    private QilinWorld(TestDatabase db)
    {
        Db = db;
        Store = new QilinRoundStore(db.App, db.Ledger, TimeProvider.System, GameId);
        History = new QilinHistoryStore(db.App, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public QilinRoundStore Store { get; }

    public QilinHistoryStore History { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>The game's own schedule: 28 s of betting, 13.5 s of result, 6 s of rest.</summary>
    public static RoundSchedule Schedule => RoundSchedule.Default;

    public static async Task<QilinWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new QilinWorld(db);
    }

    public async Task<QilinLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<QilinRoundRecord> OpenAsync(QilinLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, MaximumStake, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>The first throw (in <see cref="Dice.All"/>'s order) that walks the qilin from <paramref name="start"/> to <paramref name="tile"/>.</summary>
    public static Dice DiceTo(int start, int tile, bool triple = false) =>
        Dice.All.First(dice => dice.IsTriple == triple && new Walk(start, dice).End == tile);

    /// <summary>The first throw without a triple whose stop from <paramref name="start"/> wins <paramref name="gate"/> and loses <paramref name="not"/>.</summary>
    public static Dice DiceWinning(int start, Gate gate, Gate? not = null) =>
        Dice.All.First(dice => !dice.IsTriple && new Walk(start, dice).Wins(gate) && (not is not { } other || !new Walk(start, dice).Wins(other)));

    /// <summary>A request of <paramref name="player"/> in <paramref name="round"/>, a new request id.</summary>
    public static QilinBetRequest Bet(TestPlayer player, QilinRoundRecord round, params (Gate Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), round.Id, round.Gn, player.LoginId, player.Id, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    /// <summary>What a player holds, gate by gate (by id), in id order: what a test compares.</summary>
    public static (int Gate, long Amount)[] Sorted(IReadOnlyDictionary<int, long> holding) =>
        [.. holding.OrderBy(p => p.Key).Select(p => (p.Key, p.Value))];

    /// <summary>Closes a round taking bets with <paramref name="dice"/>: its betting moved into the past first.</summary>
    public async Task<QilinThrow> CloseAsync(QilinLease lease, long roundId, Dice dice, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, Schedule.Betting, cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, dice, Gems, Schedule, cancellationToken);
        Assert.True(close.Closed);
        return close.Throw!;
    }

    /// <summary>Closes a round taking bets and settles it: each phase moved into the past first.</summary>
    public async Task CloseAndSettleAsync(QilinLease lease, long roundId, Dice dice, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, dice, cancellationToken);
        await ShiftAsync(roundId, Schedule.Reveal, cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease was
    /// there all along.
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
            UPDATE game.qilin_round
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
            "UPDATE game.qilin_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1",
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
        Db.Ledger.FindBalanceAsync(AccountKind.QilinRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}), 0)");

    /// <summary>The round's ledger transactions, by kind.</summary>
    public Task<long> TransactionsAsync(long roundId, TransactionKind kind) => Db.ScalarAsync<long>(
        $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QilinRound} AND reference_id = {roundId} AND kind = {(short)kind}");

    /// <summary>Every transaction of the game's rounds sums to zero, entry by entry; returns how many there are.</summary>
    public async Task<long> AssertBooksBalanceAsync()
    {
        var unbalanced = await Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = {LedgerReferenceKind.QilinRound} GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """);
        Assert.Equal(0, unbalanced);
        return await Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QilinRound}");
    }
}

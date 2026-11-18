using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// One database with the live money store over it, connected as the RUNTIME role like the hosts (docs/THIET-KE-LIVE.md §5). The
/// Dealer's rounds are rows of the mirror written as the feed writes them — opened on the DATABASE's clock, their result through
/// the feed's own store —, players are real rows (as Tài Xỉu's tests make them), the game's switch (closed by V356) is opened.
/// Time moves as the OWNER with the triggers off (<see cref="ShiftAsync"/>), the round and its Dealer round together, so a test
/// need not wait for a close.
/// </summary>
internal sealed class LiveWorld
{
    /// <summary>One of the nine; the rules are the tests' own (<see cref="TestRules"/>).</summary>
    public const short GameId = 321;

    public const short A = 1;
    public const short B = 2;
    public const short Tie = 3;

    /// <summary>The owner's timing: a 3-second margin, 5 seconds at least, 10 minutes to the void.</summary>
    public static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;

    private LiveWorld(TestDatabase db, TestRules rules)
    {
        Db = db;
        Rules = rules;
        Catalog = new TestCatalog(rules);
        Store = new LiveBetStore(db.App, db.Ledger, Catalog, TimeProvider.System);
        Mirror = new LiveRoundStore(db.App);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public TestRules Rules { get; }

    public TestCatalog Catalog { get; }

    public LiveBetStore Store { get; }

    /// <summary>The feed's store of the Dealer's rounds.</summary>
    public LiveRoundStore Mirror { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <param name="game">The live game the world plays: <see cref="GameId"/> unless set (Đợt Live 2's tests play the four new ones).</param>
    /// <param name="lightning">Whether its rules pay by the round's lightning (live-core-11; <see cref="TestRules"/>).</param>
    public static async Task<LiveWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, int rakeBp = 0, short game = GameId, bool lightning = false)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));
        return new LiveWorld(db, new TestRules(rakeBp, game, lightning));
    }

    /// <summary>
    /// The Dealer of a lightning table locks round <paramref name="session"/>, showing <paramref name="lightning"/> (null: none readable yet),
    /// as the C5 feed records a 'locked' frame.
    /// </summary>
    public Task<bool> DealerLocksAsync(long session, string? lightning, CancellationToken cancellationToken = default) =>
        Mirror.RecordLockAsync(Rules.GameId, session, lightning, cancellationToken);

    /// <summary>The Dealer's result of a lightning table's round with the multipliers of the same frame (a 101 'result' frame, a history row).</summary>
    public Task<LiveSettleOutcome> DealerResultWithLightningAsync(long session, string raw, string lightning, CancellationToken cancellationToken = default) =>
        Mirror.SettleWithLightningAsync(Rules.GameId, session, raw, lightning, null, null, false, DateTimeOffset.UtcNow, cancellationToken);

    public async Task<LiveLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(Rules.GameId, host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>The Dealer opens round <paramref name="session"/>: its betting closes <paramref name="window"/> from now, on the database's clock.</summary>
    public async Task DealerOpensAsync(long session, TimeSpan window, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet)
            VALUES ($1, $2, 1, clock_timestamp(), clock_timestamp() + $3 * interval '1 millisecond', $4)
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)Rules.GameId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = session });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)window.TotalMilliseconds });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)Math.Ceiling(window.TotalSeconds) });
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>The Dealer's result of round <paramref name="session"/>, through the feed's store (recorded on the database's clock).</summary>
    public Task<LiveSettleOutcome> DealerResultAsync(long session, string raw, CancellationToken cancellationToken = default) =>
        Mirror.SettleAsync(Rules.GameId, session, raw, null, null, null, false, DateTimeOffset.UtcNow, cancellationToken);

    /// <summary>The Dealer opens round <paramref name="session"/> (a minute to bet) and our round opens on it.</summary>
    public async Task<LiveBetRoundRecord> OpenAsync(LiveLease lease, long session, CancellationToken cancellationToken = default)
    {
        await DealerOpensAsync(session, TimeSpan.FromMinutes(1), cancellationToken);
        return await Store.OpenNextAsync(lease, Timing, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
    }

    /// <summary>Closes an open round: its window moved into the past first.</summary>
    public async Task CloseAsync(LiveLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromMinutes(2), cancellationToken);
        Assert.Equal(1, await Store.CloseDueAsync(lease, cancellationToken));
    }

    /// <summary>Closes a round, has the Dealer give its result, and settles it on that result: what a test of the money needs.</summary>
    public async Task CloseAndSettleOnAsync(LiveLease lease, LiveBetRoundRecord round, string raw, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, round.Id, cancellationToken);
        Assert.Equal(LiveSettleResult.Settled, (await DealerResultAsync(round.SessionId, raw, cancellationToken)).Result);
        Assert.True(await Store.SettleAsync(lease, round.Id, cancellationToken));
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time — ours, its bets' and positions', and its Dealer round's, so
    /// their order stays as it was —, as the OWNER with the triggers off.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var statement in new[]
                 {
                     """
                     UPDATE game.live_bet_round
                        SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                            dealer_closes_at = dealer_closes_at - $2 * interval '1 millisecond', closed_at = closed_at - $2 * interval '1 millisecond'
                      WHERE id = $1
                     """,
                     "UPDATE game.live_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1",
                     "UPDATE game.live_bet_player SET first_bet_at = first_bet_at - $2 * interval '1 millisecond' WHERE round_id = $1",
                     """
                     UPDATE game.live_round AS l
                        SET first_seen_at = l.first_seen_at - $2 * interval '1 millisecond', bet_open_at = l.bet_open_at - $2 * interval '1 millisecond',
                            bet_close_at = l.bet_close_at - $2 * interval '1 millisecond', result_at = l.result_at - $2 * interval '1 millisecond',
                            result_recorded_at = l.result_recorded_at - $2 * interval '1 millisecond'
                       FROM game.live_bet_round AS r
                      WHERE r.id = $1 AND l.game_id = r.game_id AND l.session_id = r.session_id
                     """,
                 })
        {
            await using var update = new NpgsqlCommand(statement, connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public static LiveBetRequest Request(TestPlayer player, params (short Gate, long Amount)[] lines) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, [.. lines.Select(l => new LiveBetLine(l.Gate, l.Amount))]);

    public static LiveBetBatch Batch(long roundId, params LiveBetRequest[] requests) => new(roundId, $"t{Guid.NewGuid():N}", requests);

    public Task<LiveBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params LiveBetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.LiveRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>The house rake: 0 when the account was never opened.</summary>
    public Task<long> HouseRakeAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 30), 0)");

    /// <summary>One column of the round's row, as text.</summary>
    public Task<string> RoundAsync(long roundId, string column) =>
        Db.ScalarAsync<string>($"SELECT coalesce({column}::text, '-') FROM game.live_bet_round WHERE id = {roundId.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>The ledger transactions that reference the round.</summary>
    public Task<long> TransactionsAsync(long roundId) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveRound} AND reference_id = {roundId.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>
    /// The tests' rules: gates A, B and Tie. "A" pays A at 1.95, "B" pays B at 2, "T" pays Tie at 9 and gives A and B back, "AB" pays
    /// A at 1.95 and names no return for Tie; any other string is no result. Least bet and unit 1 000, a gate 1 000 000, a round 1 500 000; A and B exclude each other.
    /// <para>
    /// With <c>lightning</c> (live-core-11) the result is '&lt;one of those&gt;|&lt;lightning&gt;' in its one form, and nothing else is: a
    /// lightning <c>a=N</c> makes a winning A pay N times its stake (Roulette C5's lucky number, in small).
    /// </para>
    /// </summary>
    internal sealed class TestRules(int rakeBp, short gameId = GameId, bool lightning = false) : ILiveRules
    {
        public short GameId => gameId;

        public IReadOnlyList<short> Gates { get; } = [A, B, Tie];

        public LiveStakeLimits Limits { get; } = new(1_000, 1_000, 1_000_000, 1_500_000);

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [[A, B]];

        public int RakeBp => rakeBp;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
        {
            if (!lightning)
            {
                return Plain(resultRaw);
            }

            if (!LiveLightning.TryRead(resultRaw, out var result, out var named) || Plain(result) is not { } plain)
            {
                return null;
            }

            var returns = new Dictionary<short, int>(plain);
            foreach (var (key, times) in named)
            {
                if (key == "a" && returns[A] > 0)
                {
                    returns[A] = times * 10_000;
                }
            }

            return returns;
        }

        private static Dictionary<short, int>? Plain(string resultRaw) => resultRaw switch
        {
            "A" => new Dictionary<short, int> { [A] = 19_500, [B] = 0, [Tie] = 0 },
            "B" => new Dictionary<short, int> { [A] = 0, [B] = 20_000, [Tie] = 0 },
            "T" => new Dictionary<short, int> { [A] = 10_000, [B] = 10_000, [Tie] = 90_000 },
            // A result whose returns leave out Tie: a round that holds a Tie bet cannot be priced on it (review of C2.6).
            "AB" => new Dictionary<short, int> { [A] = 19_500, [B] = 0 },
            _ => null,
        };

        public string GateWords(short gate) => gate.ToString(CultureInfo.InvariantCulture);

        public string ResultWords(string resultRaw) => resultRaw;
    }

    /// <summary>The tests' catalog: their rules for <see cref="GameId"/>, none for any other game.</summary>
    internal sealed class TestCatalog(ILiveRules rules) : ILiveRulesCatalog
    {
        public ILiveRules? RulesOf(short gameId) => gameId == rules.GameId ? rules : null;
    }
}

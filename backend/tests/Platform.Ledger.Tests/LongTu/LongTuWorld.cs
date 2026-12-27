using Games.LongTu;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LongTu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.LongTu;

/// <summary>
/// One database with Long Tu's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài Xỉu's
/// tests make them); the game's switch, closed by V940, is opened. A round's instants move as the OWNER with the triggers off
/// (<see cref="MoveToAsync"/>) so a test need not wait for a turn or a phase: the game's own schedule (three turns of 15 s, 43 s, 45 s,
/// 60 s) is kept whole, and only where the clock stands in it changes.
/// </summary>
internal sealed class LongTuWorld
{
    public const short GameId = LongTuGame.GameId;

    /// <summary>A second into the round: its first turn takes bets.</summary>
    public static readonly TimeSpan FirstTurn = TimeSpan.FromSeconds(1);

    /// <summary>Past the last turn's end, before the settlement: the close is due (43 s).</summary>
    public static readonly TimeSpan PastClose = TimeSpan.FromSeconds(44);

    /// <summary>Past the settlement (45 s).</summary>
    public static readonly TimeSpan PastSettle = TimeSpan.FromSeconds(46);

    /// <summary>Past the end of the round (60 s): the next can open.</summary>
    public static readonly TimeSpan PastEnd = TimeSpan.FromSeconds(61);

    private LongTuWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new LongTuRoundStore(db.App, db.Ledger, TimeProvider.System, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public LongTuRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<LongTuWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new LongTuWorld(db, configuration);
    }

    /// <summary>When the clock stands <paramref name="turn"/> turns into a round: a second in, so a bet never races the turn's end.</summary>
    public static TimeSpan Turn(int turn) => (RoundSchedule.Game.Turn * turn) + FirstTurn;

    public async Task<LongTuLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<LongTuRoundRecord> OpenAsync(LongTuLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>Closes a round taking bets: the clock moved past its close time first.</summary>
    public async Task<LongTuClose> CloseAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await MoveToAsync(roundId, PastClose, cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Settles a closed round: the clock moved past its settlement time first.</summary>
    public async Task SettleAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await MoveToAsync(roundId, PastSettle, cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Closes a round and settles it, whatever its cards gave.</summary>
    public async Task<LongTuClose> CloseAndSettleAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        var close = await CloseAsync(lease, roundId, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
        return close;
    }

    /// <summary>Moves past the end of a settled or refunded round: the next can open.</summary>
    public Task PastEndAsync(long roundId, CancellationToken cancellationToken = default) =>
        MoveToAsync(roundId, PastEnd, cancellationToken);

    /// <summary>
    /// Moves a round whole — its four instants, the time it was frozen at, its bets and positions, and the lease's stamp — so that the
    /// database's clock now stands <paramref name="sinceOpen"/> past its open. The schedule's spans are kept, so the round is the game's
    /// own; whoever holds the lease was there all along.
    /// </summary>
    public async Task MoveToAsync(long roundId, TimeSpan sinceOpen, CancellationToken cancellationToken = default)
    {
        var at = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)sinceOpen.TotalMilliseconds };
        // 🔴 The round moves LAST: every statement works out how far to move from its opens_at, so moving the round first would leave the
        // lease and the bets where they are — and a lease stamped after the round's new close time closes nothing (PresentAtClose).
        await AsOwnerAsync(
            """
            UPDATE game.lease AS l
               SET acquired_at = l.acquired_at + least(moved.by, interval '0')
              FROM (SELECT clock_timestamp() - $2 * interval '1 millisecond' - opens_at AS by
                      FROM game.longtu_round WHERE id = $1) AS moved
             WHERE l.game_id = $3;
            UPDATE game.longtu_bet AS b
               SET placed_at = b.placed_at + moved.by
              FROM (SELECT clock_timestamp() - $2 * interval '1 millisecond' - opens_at AS by
                      FROM game.longtu_round WHERE id = $1) AS moved
             WHERE b.round_id = $1;
            UPDATE game.longtu_round AS r
               SET opens_at = r.opens_at + moved.by, closes_at = r.closes_at + moved.by,
                   settles_at = r.settles_at + moved.by, ends_at = r.ends_at + moved.by,
                   closed_at = r.closed_at + moved.by
              FROM (SELECT clock_timestamp() - $2 * interval '1 millisecond' - opens_at AS by
                      FROM game.longtu_round WHERE id = $1) AS moved
             WHERE r.id = $1;
            """,
            [Bigint(roundId), at, Smallint(GameId)],
            expected: null,
            cancellationToken);
    }

    /// <summary>
    /// Writes a closed round's shown cards and result as the OWNER, the triggers off, marked as the admin's set result: a test that needs
    /// a round to end a certain way says so instead of dealing until it does. V940's CHECKs still hold — the three cards a side the deal
    /// turned over are kept, and the result is the one the cards give.
    /// </summary>
    public async Task LayAsync(long roundId, RoundOutcome result, CancellationToken cancellationToken = default)
    {
        var (blue, red) = await CommitmentAsync(roundId);
        var laid = Lever.LayFor(result, Deal.Of(blue, red), new CryptoRandomSource())
            ?? throw new InvalidOperationException($"Long Tu round {roundId} cannot be made to end in {result}.");
        await AsOwnerAsync(
            $"""
            UPDATE game.longtu_round
               SET shown_blue = $2, shown_red = $3, result = $4, result_source = {(short)ResultSource.AdminSet}
             WHERE id = $1 AND status = 2
            """,
            [Bigint(roundId), Smallints(laid.Blue), Smallints(laid.Red), Smallint((short)result)],
            expected: 1,
            cancellationToken);
    }

    /// <summary>The cards the open dealt, read as the OWNER: what no read of the store hands over before the settlement.</summary>
    public async Task<(int[] Blue, int[] Red)> CommitmentAsync(long roundId)
    {
        var blue = await Db.ScalarAsync<short[]>($"SELECT drawn_blue FROM game.longtu_round WHERE id = {roundId}");
        var red = await Db.ScalarAsync<short[]>($"SELECT drawn_red FROM game.longtu_round WHERE id = {roundId}");
        return ([.. blue.Select(card => (int)card)], [.. red.Select(card => (int)card)]);
    }

    /// <summary>The key the open drew, read as the OWNER.</summary>
    public Task<string> KeyAsync(long roundId) =>
        Db.ScalarAsync<string>($"SELECT result_key FROM game.longtu_round WHERE id = {roundId}");

    /// <summary>Lets the lease run out now, as the OWNER: the next host takes it.</summary>
    public Task ExpireLeaseAsync(CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = $1",
            [Smallint(GameId)],
            expected: 1,
            cancellationToken);

    /// <summary>One request of the player on one cell, under a new request id.</summary>
    public static LongTuBetRequest Request(long roundId, TestPlayer player, int turn, BetSide side, long amount) =>
        new(Guid.NewGuid(), roundId, player.LoginId, player.Id, turn, side, amount);

    /// <summary>
    /// Takes one bet, the clock moved a second into <paramref name="turn"/> first: the turn a request names must be the one the database's
    /// clock is in.
    /// </summary>
    public async Task<LongTuBetOutcome> TakeAsync(
        long roundId, TestPlayer player, int turn, BetSide side, long amount, CancellationToken cancellationToken = default)
    {
        await MoveToAsync(roundId, Turn(turn), cancellationToken);
        var outcome = await Store.PlaceBetAsync(Request(roundId, player, turn, side, amount), cancellationToken);
        // The refusal with the verdict: a bet refused while a test sets its rounds up says why.
        Assert.Equal((LongTuBetVerdict.Taken, (BetRefusal?)null), (outcome.Verdict, outcome.Refusal));
        return outcome;
    }

    /// <summary>What the round quoted the cell at, read from the row the open wrote.</summary>
    public async Task<int> QuoteAsync(long roundId, int turn, BetSide side) =>
        await Db.ScalarAsync<short>(
            $"SELECT {(side == BetSide.Blue ? "odds_blue" : "odds_red")}[{turn + 1}] FROM game.longtu_round WHERE id = {roundId}");

    /// <summary>A cell every side of the round takes a bet on at this turn, with its quote: both when both are open.</summary>
    public async Task<(BetSide Side, int Quote)> OpenCellAsync(long roundId, int turn)
    {
        foreach (var side in new[] { BetSide.Blue, BetSide.Red })
        {
            var quote = await QuoteAsync(roundId, turn, side);
            if (quote > Odds.Closed)
            {
                return (side, quote);
            }
        }

        throw new InvalidOperationException($"Long Tu round {roundId} has no open cell on turn {turn}.");
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.LongTuRoundEscrow, roundId, cancellationToken);

    /// <summary>
    /// What the round's escrow holds, 0 when it was never opened: a request refused under lock leaves the account behind it — it is
    /// opened before the ledger transaction, as Tam Hoa's is — and what matters is that no coin went into it.
    /// </summary>
    public async Task<long> EscrowHoldsAsync(long roundId, CancellationToken cancellationToken = default) =>
        await EscrowAsync(roundId, cancellationToken).ConfigureAwait(false) ?? 0;

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}), 0)");

    /// <summary>What the round's position of the player says they staked.</summary>
    public Task<long> PositionAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>(
            $"SELECT coalesce((SELECT stake FROM game.longtu_round_player WHERE round_id = {roundId} AND player_id = {player.Id}), 0)");

    /// <summary>What the round's position of the player says it returned; −1 before the settlement.</summary>
    public Task<long> ReturnedAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce(returned, -1) FROM game.longtu_round_player WHERE round_id = {roundId} AND player_id = {player.Id}");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending result for the game's next close, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(RoundOutcome result) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.longtu_result_override (game_id, result, created_by) VALUES ({GameId}, {(short)result}, 'admin:tester') RETURNING id");

    /// <summary>How many closes the pending set result has not fitted, and whether it is still pending.</summary>
    public async Task<(int Missed, short Status)> OverrideAsync(long overrideId) =>
        (await Db.ScalarAsync<int>($"SELECT missed FROM game.longtu_result_override WHERE id = {overrideId}"),
         await Db.ScalarAsync<short>($"SELECT status FROM game.longtu_result_override WHERE id = {overrideId}"));

    /// <summary>Runs <paramref name="sql"/> as the OWNER with the triggers off; <paramref name="expected"/>: the rows it must touch.</summary>
    private async Task AsOwnerAsync(string sql, NpgsqlParameter[] parameters, int? expected, CancellationToken cancellationToken)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var statement in sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await using var command = new NpgsqlCommand(statement, connection, transaction);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(parameter.Clone());
            }

            var touched = await command.ExecuteNonQueryAsync(cancellationToken);
            if (expected is { } rows)
            {
                Assert.Equal(rows, touched);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Smallints(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.Select(value => (short)value).ToArray() };
}

using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// One database with Russian Roulette's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài Xỉu's
/// tests make them); the game's switch, closed by V930, is opened. Round times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait for a phase: the game's own schedule is kept (bets close at 17 s, the settlement at
/// 20 s, the show 28 to 48.5 seconds after it — 7 more when the round popped).
/// </summary>
internal sealed class RussianRouletteWorld
{
    public const short GameId = RussianRouletteGame.GameId;

    /// <summary>Past a round's close, from its open (17 s).</summary>
    public static readonly TimeSpan PastClose = TimeSpan.FromSeconds(18);

    /// <summary>From past the close to past the settlement (20 s from the open).</summary>
    public static readonly TimeSpan PastSettle = TimeSpan.FromSeconds(3);

    /// <summary>From past the settlement to past the LONGEST end (55.5 s after it, a popped round on the sixth chamber).</summary>
    public static readonly TimeSpan PastEnd = TimeSpan.FromSeconds(57);

    private RussianRouletteWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new RussianRouletteRoundStore(db.App, db.Ledger, TimeProvider.System, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public RussianRouletteRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production. The jackpot stays off.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <summary>The levers, and the game's jackpot on (docs/THIET-KE-HU.md §11: its key AND sign-up closed).</summary>
    public static IConfiguration JackpotOn { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:RegistrationOpen"] = "false",
            [JackpotSwitch.EnabledKey(GameId)] = "true",
        })
        .Build();

    public static async Task<RussianRouletteWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new RussianRouletteWorld(db, configuration);
    }

    public async Task<RussianRouletteLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<RussianRouletteRoundRecord> OpenAsync(RussianRouletteLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public Task<RussianRouletteClose> CloseAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken = default) =>
        CloseAsync(lease, roundId, JackpotClose.Nothing, cancellationToken);

    /// <summary>As the other, with what the virtual table showed by the close.</summary>
    public async Task<RussianRouletteClose> CloseAsync(
        RussianRouletteLease lease, long roundId, JackpotClose? shown, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, PastClose, cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, shown, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Settles a closed round: its settlement time moved into the past first.</summary>
    public async Task SettleAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, PastSettle, cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Closes a round, lays the outcome as the OWNER (<see cref="LayAsync"/>), and settles it.</summary>
    public async Task CloseAndSettleOnAsync(
        RussianRouletteLease lease, long roundId, int starter, int chamber, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        await LayAsync(roundId, starter, chamber, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>
    /// Writes a closed round's outcome as the OWNER, the triggers off, marked as the admin's set result with reels that do not agree — V930's
    /// CHECKs still hold: the cylinder's invariant, a round of the draw shows its draw, and only a pop's reels agree. The show's end is left
    /// as the close wrote it: no constraint ties it to the chamber, and the world always moves past the longest show.
    /// </summary>
    public Task LayAsync(long roundId, int starter, int chamber, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            $"""
            UPDATE game.russianroulette_round
               SET starter = $2, chamber = $3, winner = game.russianroulette_winner($2, $3),
                   result_source = {(short)ResultSource.AdminSet}, reels = ARRAY[1,2,3]::smallint[]
             WHERE id = $1 AND status = 2
            """,
            [Bigint(roundId), Smallint(starter), Smallint(chamber)],
            expected: 1,
            cancellationToken);

    /// <summary>What the open drew for the round, and its key, read as the OWNER: what no read of the store hands over before the settlement.</summary>
    public async Task<(Outcome Drawn, string Key)> CommitmentAsync(long roundId)
    {
        var starter = await Db.ScalarAsync<short>($"SELECT drawn_starter FROM game.russianroulette_round WHERE id = {roundId}");
        var chamber = await Db.ScalarAsync<short>($"SELECT drawn_chamber FROM game.russianroulette_round WHERE id = {roundId}");
        var key = await Db.ScalarAsync<string>($"SELECT result_key FROM game.russianroulette_round WHERE id = {roundId}");
        return (Outcome.Of(starter, chamber), key);
    }

    /// <summary>Moves past the end of a settled or refunded round: the next can open.</summary>
    public Task PastEndAsync(long roundId, CancellationToken cancellationToken = default) => ShiftAsync(roundId, PastEnd, cancellationToken);

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, its bets and positions with it, and the lease's stamp: whoever holds the
    /// lease was there all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        var by = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds };
        await AsOwnerAsync(
            """
            UPDATE game.russianroulette_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1;
            UPDATE game.russianroulette_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            UPDATE game.russianroulette_round_player SET first_bet_at = first_bet_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            """,
            [Bigint(roundId), by],
            expected: null,
            cancellationToken);
        await AsOwnerAsync(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds }, new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            expected: 1,
            cancellationToken);
    }

    /// <summary>Lets the lease run out now, as the OWNER: the next host takes it.</summary>
    public Task ExpireLeaseAsync(CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = $1",
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            expected: 1,
            cancellationToken);

    /// <summary>One request of the player, under a new request id: (gate, amount) pairs — the gate is the client's eid (10, 11, 1..6).</summary>
    public static RussianRouletteBetRequest Request(long roundId, TestPlayer player, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), roundId, player.LoginId, player.Id, [.. stakes.Select(stake => new BetStake(stake.Gate, stake.Amount))]);

    public async Task<RussianRouletteBetOutcome> TakeAsync(long roundId, TestPlayer player, CancellationToken cancellationToken, params (int Gate, long Amount)[] stakes)
    {
        await KeepTakingAsync(roundId, cancellationToken);
        var outcome = await Store.PlaceBetAsync(Request(roundId, player, stakes), cancellationToken);
        // The refusal with the verdict: a bet refused while a test sets its rounds up says why.
        Assert.Equal((RussianRouletteBetVerdict.Taken, (BetRefusal?)null), (outcome.Verdict, outcome.Refusal));
        return outcome;
    }

    /// <summary>
    /// A round taking bets with less than 5 s of them left on the database's clock moves forward whole — its instants, the schedule's spans
    /// kept — so it opened a second ago: a bet a test needs taken never races the round's 17 s. Under the whole Ledger suite a round once spent
    /// them between its open and its second bet (BettingClosed). The bets already in keep their times: no check reads them against the round's.
    /// </summary>
    private Task KeepTakingAsync(long roundId, CancellationToken cancellationToken) =>
        AsOwnerAsync(
            """
            UPDATE game.russianroulette_round AS r
               SET opens_at = r.opens_at + moved.by, closes_at = r.closes_at + moved.by,
                   settles_at = r.settles_at + moved.by, ends_at = r.ends_at + moved.by
              FROM (SELECT clock_timestamp() - interval '1 second' - opens_at AS by FROM game.russianroulette_round WHERE id = $1) AS moved
             WHERE r.id = $1 AND r.status = 1 AND r.closes_at < clock_timestamp() + interval '5 seconds' AND moved.by > interval '0'
            """,
            [Bigint(roundId)],
            expected: null,
            cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.RussianRouletteRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>What the round's position of the player says they staked.</summary>
    public Task<long> PositionAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT stake FROM game.russianroulette_round_player WHERE round_id = {roundId} AND player_id = {player.Id}), 0)");

    /// <summary>What the round's position of the player says it returned; −1 before the settlement.</summary>
    public Task<long> ReturnedAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce(returned, -1) FROM game.russianroulette_round_player WHERE round_id = {roundId} AND player_id = {player.Id}");

    /// <summary>The game's jackpot pool now.</summary>
    public Task<long> PoolAsync() => Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {GameId}");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Sets the admin's pending outcome for the game's next close — who fires first and which chamber is live —, written as the OWNER; its id.
    /// </summary>
    public Task<long> SetResultAsync(int starter, int chamber) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.russianroulette_result_override (game_id, starter, chamber, created_by) "
            + $"VALUES ({GameId}, {starter}, {chamber}, 'admin:tester') RETURNING id");

    /// <summary>An operator's ask that the round open now pop on chamber <paramref name="chamber"/>, as the worker and the admin page ask.</summary>
    public Task<JackpotAsked> AskAsync(int chamber, CancellationToken cancellationToken = default) =>
        new RussianRouletteJackpotAsker(Db.App).AskAsync(GameId, chamber, "admin:tester", null, cancellationToken);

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

    private static NpgsqlParameter Smallint(int value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)value };
}

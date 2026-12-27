using Games.Sicbo;
using Microsoft.Extensions.Configuration;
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

    private SicboWorld(TestDatabase db, short gameId, IConfiguration? configuration, IRandomSource? richGateDraws)
    {
        Db = db;
        Variant = SicboVariants.Of(gameId);
        Store = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System, gameId, configuration, richGateDraws);
        Players = new TaiXiuWorld(db);
    }

    /// <summary>A store whose close runs the admin's levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public TestDatabase Db { get; }

    /// <summary>The version these rounds are of (<see cref="SicboVariants"/>): whose game id, ceilings and keyR shape.</summary>
    public SicboVariant Variant { get; }

    public SicboRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <param name="gameId">The version whose rounds these are; Tài Phú's when none.</param>
    /// <param name="richGateDraws">A scripted source for Tụ Phú Quý, to settle an exact raised rate; the real one when none.</param>
    public static async Task<SicboWorld> CreateAsync(
        TestDatabase db,
        CancellationToken cancellationToken,
        IConfiguration? configuration = null,
        short gameId = SicboVariants.TaiPhuGameId,
        IRandomSource? richGateDraws = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(gameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new SicboWorld(db, gameId, configuration, richGateDraws);
    }

    public static RoundDraw Draw(Dice dice, RoundBonus? bonus = null) =>
        new(dice, bonus, Commitment.KeyROf(dice), new string('a', Commitment.KeyLength));

    /// <summary>A draw of this version's shape: its keyR as the version writes it (Dragon's in brackets).</summary>
    public RoundDraw DrawOf(Dice dice, RoundBonus? bonus = null) =>
        new(dice, bonus, Commitment.KeyROf(dice, Variant.BracketedKeyR), new string('a', Commitment.KeyLength));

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
            $"UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = {Variant.GameId}",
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
        Store.PostBetBatchAsync(Batch(roundId, requests), Variant.Limits, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one (no batch was taken).</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.SicboRoundEscrow, roundId, cancellationToken);

    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 31");

    /// <summary>The admin's set result for round <paramref name="roundId"/>, written as the OWNER (the set function is the admin host's); its id.</summary>
    public Task<long> SetResultAsync(long roundId, Dice dice, RoundBonus? bonus = null) =>
        Db.ScalarAsync<long>(
            $"""
            INSERT INTO game.sicbo_result_override (game_id, round_id, die1, die2, die3, bonus_gate, bonus_multiplier, created_by)
            VALUES ({Variant.GameId}, {roundId}, {dice.First}, {dice.Second}, {dice.Third},
                    {(bonus is { } gate ? gate.GateId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")},
                    {(bonus is { } multiplier ? multiplier.Multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")},
                    'admin:tester')
            RETURNING id
            """);

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({Variant.GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now())");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// What the row of a round holds of its result, as text: dice, bonus, md5, steered, drawn dice, drawn bonus, and its result
    /// and finish lengths in milliseconds — the columns a close may lay.
    /// </summary>
    public Task<string> ResultRowAsync(long roundId) =>
        Db.ScalarAsync<string>(
            $"""
            SELECT concat_ws('|', die1 || '-' || die2 || '-' || die3, coalesce(bonus_gate || 'x' || bonus_multiplier, '-'), md5, steered::text,
                             coalesce(drawn_die1 || '-' || drawn_die2 || '-' || drawn_die3, '-'),
                             coalesce(drawn_bonus_gate || 'x' || drawn_bonus_multiplier, '-'),
                             (extract(epoch FROM settles_at - reveals_at) * 1000)::bigint,
                             (extract(epoch FROM ends_at - settles_at) * 1000)::bigint)
              FROM game.sicbo_round WHERE id = {roundId}
            """);
}

/// <summary>
/// A source that makes Tụ Phú Quý raise exactly the gates named, each to the step named, and no other gate — so a test
/// can settle an exact rate. <see cref="GateBonusDraw.Draw"/> asks it once per ELIGIBLE gate, ascending, and once more
/// for the step whenever that chance hit; the counter wraps after the last eligible gate, so one instance scripts round
/// after round the same way.
/// </summary>
internal sealed class RaisingGates(params (int Gate, GateBonusBadge Badge)[] wanted) : IRandomSource
{
    private static readonly int[] Eligible =
        [.. Gates.All.Where(gate => GateBonusOdds.Super.ChanceOf(gate.Id) > 0).Select(gate => gate.Id)];

    private int asked;
    private GateBonusBadge step = GateBonusBadge.None;

    public int NextBelow(int exclusiveMax)
    {
        if (exclusiveMax != 10_000)
        {
            // The step, against this version's weights: the first value inside the band of the step this gate was given.
            var weights = GateBonusOdds.Super.Weights;
            var pick = 0;
            for (var i = 0; i < GateBonusSteps.All.Count && GateBonusSteps.All[i] != step; i++)
            {
                pick += weights[i];
            }

            return pick;
        }

        var gate = Eligible[asked];
        asked = (asked + 1) % Eligible.Length;
        foreach (var (wantedGate, badge) in wanted)
        {
            if (wantedGate == gate)
            {
                step = badge;
                return 0;
            }
        }

        return 9_999;
    }
}

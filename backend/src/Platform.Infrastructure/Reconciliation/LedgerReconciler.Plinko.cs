using System.Globalization;
using Games.Plinko;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Plinko;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Plinko 608 (docs/cong/go88/HOP-DONG-PLINKO.md §8; the money path of PlinkoSpinStore): a spin writes its row and its ONE ledger
// transaction together, so each is the other's check. There is no round and no escrow — a spin is settled as it is taken — so the
// set reads the spins, the five jackpots of the bet levels and the "Thử Vận May" rows.
//
// The row keeps only what cannot be worked out again: where each ball fell, which slice the lucky wheel stopped on, and the mini
// game's levels. What they PAY is read from the row and held against the game's own rules here
// (PlinkoSpinWonWhatItsBallsPay) — the one check that says whether the amounts are the balls'.
public sealed class PlinkoReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Plinko";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.PlinkoSpin], [AccountKind.PlinkoJackpot]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.PlinkoSpinMovedWhatItSays, SpinMovedSql),
        new SqlCheck(ReconciliationCheck.PlinkoJackpotHoldsWhatItsSpinsLeft, JackpotExplainedSql),
        new SqlCheck(ReconciliationCheck.PlinkoJackpotMovesOnlyWithASpin, JackpotMovesSql),
        new SqlCheck(ReconciliationCheck.PlinkoJackpotHoldsItsSeed, JackpotSeedSql),
        new SqlCheck(ReconciliationCheck.PlinkoTryOpenedWhatItWon, TryOpenedSql),
        new CollectedCheck(
            ReconciliationCheck.PlinkoSpinWonWhatItsBallsPay,
            (run, cancellationToken) => CollectRepaidAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    private const short GameId = PlinkoGame.GameId;

    /// <summary>
    /// <see cref="ReconciliationCheck.PlinkoSpinWonWhatItsBallsPay"/>: every spin written within the window
    /// (<see cref="HouseFundWindowOpens"/>) is paid AGAIN by the game's own rules from what its row keeps — the bins its balls fell
    /// in, the slice its lucky wheel stopped on and its mini game's levels — and the three amounts it stores are held against that.
    /// The shape is checked with them: a wheel only where the Spin Bonus bar filled, a mini game only behind the BONUS slice, and a
    /// mini game of a won "Thử Vận May" (kind 2) with no bet, no balls and no wheel of its own.
    /// </summary>
    /// <returns>The spins it paid again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectRepaidAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        long broken = 0;
        var listed = 0;
        var read = 0;
        await using var command = new NpgsqlCommand(
            $"""
            SELECT s.id, s.kind, s.stake, s.balls, s.steps, s.wheel_bp, s.mini, s.bins_won, s.wheel_won, s.mini_won, s.outcome_from
              FROM game.plinko_spin AS s
             WHERE s.game_id = {GameId} AND s.created_at >= {HouseFundWindowOpens}
             ORDER BY s.id
            """,
            connection,
            transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            read++;
            var id = reader.GetInt64(0);
            var kind = reader.GetInt16(1);
            var stake = reader.GetInt64(2);
            var balls = reader.GetInt16(3);
            int[] steps = [.. reader.GetFieldValue<short[]>(4).Select(step => (int)step)];
            int? wheelBp = reader.IsDBNull(5) ? null : reader.GetInt32(5);
            var mini = reader.IsDBNull(6) ? null : reader.GetString(6);
            var binsWon = reader.GetInt64(7);
            var wheelWon = reader.GetInt64(8);
            var miniWon = reader.GetInt64(9);
            var source = reader.GetInt16(10);

            var detail = Repaid(kind, stake, balls, steps, wheelBp, mini, binsWon, wheelWon, miniWon, source);
            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.PlinkoSpinWonWhatItsBallsPay, id, $"Plinko spin {id}: {detail}"));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.PlinkoSpinWonWhatItsBallsPay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.PlinkoSpinWonWhatItsBallsPay} are not listed"));
        }

        return read;
    }

    /// <summary>What is wrong with the spin, by the game's rules; null when nothing is.</summary>
    private static string? Repaid(short kind, long stake, int balls, int[] steps, int? wheelBp, string? mini, long binsWon, long wheelWon, long miniWon, short source)
    {
        try
        {
            if (!PlinkoGame.IsBetLevel(stake))
            {
                return string.Create(CultureInfo.InvariantCulture, $"its bet level {stake} is not one the game has");
            }

            if (kind == 2)
            {
                if (balls != 0 || wheelBp is not null || mini is null)
                {
                    return "it is the mini game of a won try and yet bets, drops balls of its own or spins the main wheel";
                }
            }
            else if (!PlinkoGame.IsBallCount(balls))
            {
                return string.Create(CultureInfo.InvariantCulture, $"it drops {balls} balls, which is not a count the game offers");
            }

            var bins = steps.Sum(step => Board.Pay(step, stake));
            if (bins != binsWon)
            {
                return string.Create(CultureInfo.InvariantCulture, $"its bins pay {bins} at a stake of {stake} and it stores {binsWon}");
            }

            var middle = steps.Count(step => step == Board.Middle);
            if (kind == 1)
            {
                // The bar truly counts: a wheel only where the spin's middle-bin balls reached the mark, and an auto-lost spin takes none.
                var earned = middle >= LuckyWheel.BarThreshold(balls) && source != (short)OutcomeSource.AutoLost;
                if (earned != wheelBp.HasValue)
                {
                    return string.Create(
                        CultureInfo.InvariantCulture,
                        $"{middle} of its {balls} balls fell in the middle bin (the bar fills at {LuckyWheel.BarThreshold(balls)}, outcome from {source}) and it {(wheelBp.HasValue ? "spun" : "did not spin")} the lucky wheel");
                }
            }

            var wheel = wheelBp is { } bp ? LuckyWheel.Pay(LuckyWheel.SliceOf(bp, mainGame: true), stake) : 0;
            if (wheel != wheelWon)
            {
                return string.Create(CultureInfo.InvariantCulture, $"its lucky wheel pays {wheel} at a stake of {stake} and it stores {wheelWon}");
            }

            // Only the BONUS slice opens the mini game, and a mini game of a won try opens itself.
            if (kind == 1 && (mini is not null) != (wheelBp == LuckyWheel.BonusBp))
            {
                return $"it {(mini is null ? "opened no" : "opened a")} mini game behind a lucky wheel of {(wheelBp is { } slice ? slice.ToString(CultureInfo.InvariantCulture) : "none")}";
            }

            var paid = mini is null ? 0 : PlinkoMiniJson.Rebuild(PlinkoMiniJson.Read(mini), stake).Paid;
            return paid != miniWon
                ? string.Create(CultureInfo.InvariantCulture, $"its mini game pays {paid} at a stake of {stake} and it stores {miniWon}")
                : null;
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return $"it cannot be paid again from what it stores: {unreadable.Message}";
        }
    }

    // A spin moved exactly what its row says on each of the three accounts: the player's main, the jackpot of its bet level and the
    // house's capital. The ledger nets a transaction per account and drops a net of zero: a missing entry reads as zero. A spin with
    // no transaction at all is one that says it moved money and did not. A mini game of a won try (kind 2) bets nothing and puts
    // nothing in the pool, so its charge and its contribution are zero and the arithmetic is the same.
    private static readonly string SpinMovedSql = $$"""
        SELECT v.id,
               format('Plinko spin %s (game %s, kind %s): its row says player %s, jackpot %s, house %s; its ledger transaction moved player %s, jackpot %s, house %s',
                      v.id, v.game_id, v.kind, v.player_net, v.jackpot_net, v.house_net, v.player_moved, v.jackpot_moved, v.house_moved),
               count(*) OVER ()
          FROM (SELECT s.id, s.game_id, s.kind,
                       s.bins_won + s.wheel_won + s.mini_won + s.jackpot_won - s.total_bet AS player_net,
                       s.contribution + s.top_up - s.jackpot_won AS jackpot_net,
                       s.total_bet - s.contribution - s.bins_won - s.wheel_won - s.mini_won - s.top_up AS house_net,
                       coalesce(m.player, 0) AS player_moved,
                       coalesce(m.jackpot, 0) AS jackpot_moved,
                       coalesce(m.house, 0) AS house_moved,
                       m.other,
                       m.transactions
                  FROM game.plinko_spin AS s
                  LEFT JOIN LATERAL (
                       SELECT sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS player,
                              sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.PlinkoJackpot}} AND a.owner_id = s.pool_id) AS jackpot,
                              sum(e.amount) FILTER (WHERE a.kind = {{(short)AccountKind.HouseCapital}}) AS house,
                              count(*) FILTER (WHERE NOT (
                                   (a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id)
                                OR (a.kind = {{(short)AccountKind.PlinkoJackpot}} AND a.owner_id = s.pool_id)
                                OR a.kind = {{(short)AccountKind.HouseCapital}})) AS other,
                              count(DISTINCT t.id) AS transactions
                         FROM ledger.transaction AS t
                         JOIN ledger.entry AS e ON e.transaction_id = t.id
                         JOIN ledger.account AS a ON a.id = e.account_id
                        WHERE t.reference_kind = {{LedgerReferenceKind.PlinkoSpin}} AND t.reference_id = s.id) AS m ON true) AS v
         WHERE v.player_net <> v.player_moved OR v.jackpot_net <> v.jackpot_moved OR v.house_net <> v.house_moved
            OR v.other <> 0 OR v.transactions <> 1
         ORDER BY v.id
         LIMIT $1
        """;

    // A jackpot holds what its spins left in it, the compacted ones' by what the compactions recorded leaving and reaching it.
    private static readonly string JackpotExplainedSql = $$"""
        SELECT p.id,
               format('Plinko jackpot %s (game %s, stake %s) holds %s; its spins left %s and the compactions recorded %s',
                      p.id, p.game_id, p.stake, a.balance, coalesce(s.net, 0), coalesce(c.net, 0)),
               count(*) OVER ()
          FROM game.plinko_pool AS p
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlinkoJackpot}} AND a.owner_id = p.id
          LEFT JOIN (SELECT x.pool_id, sum(x.contribution + x.top_up - x.jackpot_won) AS net FROM game.plinko_spin AS x GROUP BY x.pool_id) AS s ON s.pool_id = p.id
          LEFT JOIN (SELECT ca.account_id, sum(ca.credited - ca.debited) AS net FROM ledger.compaction_account AS ca GROUP BY ca.account_id) AS c ON c.account_id = a.id
         WHERE a.balance <> coalesce(s.net, 0) + coalesce(c.net, 0)
         ORDER BY p.id
         LIMIT $1
        """;

    // Only a spin moves a jackpot: a transaction of the jackpot's account that names no spin came through some other door.
    private static readonly string JackpotMovesSql = $$"""
        SELECT a.owner_id,
               format('ledger transaction %s moved Plinko jackpot %s by %s and names no spin', t.id, a.owner_id, e.amount),
               count(*) OVER ()
          FROM ledger.account AS a
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE a.kind = {{(short)AccountKind.PlinkoJackpot}} AND t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.PlinkoSpin}}
         ORDER BY t.id
         LIMIT $1
        """;

    // What a player sees is what a pop pays: a jackpot that has had its first spin holds its seed at the least, and a pop left it at
    // exactly its seed. Read from the ledger's own running balance, not the rows: the two can agree and both be short if a pop was
    // reckoned from a balance read outside its lock.
    private static readonly string JackpotSeedSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT p.id AS subject,
                       format('Plinko jackpot %s (game %s, stake %s) holds %s, below its seed %s', p.id, p.game_id, p.stake, a.balance, p.seed) AS detail
                  FROM game.plinko_pool AS p
                  JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlinkoJackpot}} AND a.owner_id = p.id
                 WHERE a.entry_seq > 0 AND a.balance < p.seed
                UNION ALL
                SELECT s.id,
                       format('Plinko spin %s popped jackpot %s and left it at %s, not its seed %s', s.id, p.id, e.balance_after, p.seed)
                  FROM game.plinko_spin AS s
                  JOIN game.plinko_pool AS p ON p.id = s.pool_id
                  JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlinkoJackpot}} AND a.owner_id = p.id
                  JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.PlinkoSpin}} AND t.reference_id = s.id
                  JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
                 WHERE s.jackpot_won > 0 AND e.balance_after <> p.seed) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // A press of "Thử Vận May" won exactly when it opened a mini game, and the mini game it opened is a kind-2 spin of the player and
    // bet level that pressed. The other way too: a kind-2 spin with no press behind it opened itself.
    private static readonly string TryOpenedSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT t.request_id::text AS key, coalesce(t.spin_id, 0) AS subject,
                       format('Plinko try %s (player %s, stake %s, won %s) names spin %s: %s',
                              t.request_id, t.player_id, t.stake, t.won, t.spin_id,
                              CASE WHEN s.id IS NULL THEN 'there is no such spin'
                                   WHEN s.kind <> 2 THEN format('it is a paid spin (kind %s)', s.kind)
                                   WHEN s.player_id <> t.player_id THEN format('it belongs to player %s', s.player_id)
                                   ELSE format('it is at a stake of %s', s.stake) END) AS detail
                  FROM game.plinko_try AS t
                  LEFT JOIN game.plinko_spin AS s ON s.id = t.spin_id
                 WHERE t.won AND (s.id IS NULL OR s.kind <> 2 OR s.player_id <> t.player_id OR s.stake <> t.stake)
                UNION ALL
                SELECT s.id::text, s.id,
                       format('Plinko spin %s is a mini game of a won try (kind 2) and no try names it', s.id)
                  FROM game.plinko_spin AS s
                 WHERE s.kind = 2 AND NOT EXISTS (SELECT 1 FROM game.plinko_try AS t WHERE t.spin_id = s.id AND t.won)) AS v
         ORDER BY v.key
         LIMIT $1
        """;
}

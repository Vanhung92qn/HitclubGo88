using System.Globalization;
using Games.RussianRoulette;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Russian Roulette 611 (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7, §8.2; the money path of RussianRouletteRoundStore), a copy of Tam Hoa's
// set (LedgerReconciler.TamHoa.cs), which is Bát Môn's: its rounds keep their money in their own escrow (russian_roulette_round_escrow,
// owner = round id) and every ledger transaction of a round references it (RussianRouletteRound, round id). A pop's shares are the jackpot's
// own transactions (JackpotPop, from the house), checked by the jackpot's set: a round's return here never holds them; that they went to
// everyone on the popped chamber is checked here (RussianRoulettePopSharedEveryWalletOnItsChamber). As at Tam Hoa, a round of the draw shows
// the result its hash was made of (RussianRouletteRoundOfTheDrawKeepsItsCommitment) — 🔴 a round a lever chose is skipped only by its mark
// (result_source 2, 3, 4), never by the result it shows (the lead, 2026-12-17, question 2).
//
// The round checks read the rounds of RecentRounds alone (the house-banked games' window, LedgerReconciler.Window.cs): what they read of a
// round no longer changes once it has ended. The ended rounds' escrows are read whole: an escrow is an account any transaction could touch,
// whatever its reference, and only the escrow's balance says so.
public sealed class RussianRouletteReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "RussianRoulette";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } =
        new([LedgerReferenceKind.RussianRouletteRound], [AccountKind.RussianRouletteRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.RussianRouletteEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RussianRouletteLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RussianRoulettePositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.RussianRouletteRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.RussianRoulettePopSharedEveryWalletOnItsChamber, PopWalletsSql),
        new SqlCheck(ReconciliationCheck.RussianRouletteRoundOfTheDrawKeepsItsCommitment, CommitmentSql),
        new SqlCheck(ReconciliationCheck.RussianRouletteGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays,
            (run, cancellationToken) => CollectResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    private const short GameId = RussianRouletteGame.GameId;

    // The rounds the round checks read: the game's live round, whenever it opened (uq_russianroulette_round_live); those settled or refunded
    // in the window (ix_russianroulette_round_settled, ix_russianroulette_round_voided); and every round a ledger transaction made in the
    // window names (ix_transaction_created_at) — the money moving again for a round that ended long ago brings it back. The window opens at
    // the last run that completed less its two hours (HouseFundWindowOpens): no round falls between two runs.
    private static readonly string RecentRounds = $$"""
        SELECT r.id
          FROM game.russianroulette_round AS r
         WHERE r.game_id = {{GameId}}
           AND r.status IN ({{(short)RussianRouletteRoundStatus.Open}}, {{(short)RussianRouletteRoundStatus.Closed}}, {{(short)RussianRouletteRoundStatus.Voiding}})
        UNION
        SELECT r.id
          FROM game.russianroulette_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)RussianRouletteRoundStatus.Settled}} AND r.settled_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT r.id
          FROM game.russianroulette_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)RussianRouletteRoundStatus.Voided}} AND r.voided_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT t.reference_id
          FROM ledger.transaction AS t
         WHERE t.reference_kind = {{LedgerReferenceKind.RussianRouletteRound}} AND t.created_at >= {{HouseFundWindowOpens}}
        """;

    /// <summary>
    /// <see cref="ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays"/>: every round settled within the window
    /// (<see cref="HouseFundWindowOpens"/>) is settled AGAIN by the game's rules (<see cref="RoundRules.Settle"/>: a colour returns twice its
    /// stake, a chamber six times) from its stored outcome — the one it SHOWED, whatever chose it — and its bets, and each player's stored
    /// return compared with what the rules give. A round the rules refuse to read — a triple off the cylinder, a bet off its gates — is a
    /// violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (int Starter, int Chamber, Dictionary<long, long> Stored, List<PlacedBet> Bets)>();
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, coalesce(r.starter, 0), coalesce(r.chamber, 0), p.player_id, coalesce(p.returned, -1)
              FROM game.russianroulette_round AS r
              JOIN game.russianroulette_round_player AS p ON p.round_id = r.id
             WHERE r.game_id = {GameId} AND r.status = {(short)RussianRouletteRoundStatus.Settled} AND r.settled_at >= {HouseFundWindowOpens}
             ORDER BY r.id, p.player_id
            """,
            connection,
            transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (!rounds.TryGetValue(id, out var round))
                {
                    rounds[id] = round = (reader.GetInt16(1), reader.GetInt16(2), [], []);
                }

                round.Stored[reader.GetInt64(3)] = reader.GetInt64(4);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.player_id, b.entry, b.amount
              FROM game.russianroulette_bet AS b
             WHERE b.round_id = ANY ($1)
             ORDER BY b.round_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Keys.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new PlacedBet(reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var given = RoundRules.Settle(Outcome.Of(round.Starter, round.Chamber), round.Bets).ReturnedByPlayer;
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Russian Roulette round {id}: {wrong.Count} players store another return than its result gives, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the result");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Russian Roulette round {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.RussianRouletteRoundGotWhatItsResultSays} are not listed"));
        }

        return rounds.Count;
    }

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Russian Roulette round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.russianroulette_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RussianRouletteRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)RussianRouletteRoundStatus.Settled}}, {{(short)RussianRouletteRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Russian Roulette round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.counter, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.russianroulette_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RussianRouletteRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.russianroulette_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.russianroulette_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)RussianRouletteRoundStatus.Open}}, {{(short)RussianRouletteRoundStatus.Closed}}, {{(short)RussianRouletteRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways: the recent rounds' (RecentRounds).
    private static readonly string PositionsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT coalesce(p.round_id, s.round_id),
               format('Russian Roulette round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM (SELECT pos.round_id, pos.player_id, pos.stake
                  FROM recent
                  JOIN game.russianroulette_round_player AS pos ON pos.round_id = recent.id) AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM recent
                       JOIN game.russianroulette_bet AS bet ON bet.round_id = recent.id
                      GROUP BY bet.round_id, bet.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked, and credited what the round
    // stored for them — a settled round its return (every player of it has one), a refunded round the stake, a live round nothing yet. A loser
    // is credited nothing, and has no entry for it. A pop's share is not here: it is the jackpot's transaction, not the round's. The recent
    // rounds' (RecentRounds).
    //
    // And the other way: every entry of a round's transaction made in the window is on the main account of one of its players, on its own
    // escrow or on the house's capital — the only accounts its bets, settlement and refund move (RussianRouletteRoundStore). The first half
    // reads the players' main accounts alone: an entry paying someone with no position in the round, or any other account, or a transaction
    // naming no round, passes it. Listed by the transaction, under its round's reference.
    private static readonly string RoundPaidSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('Russian Roulette round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                              r.id, r.counter, r.status, count(*), min(p.player_id)) AS detail
                  FROM recent
                  JOIN game.russianroulette_round AS r ON r.id = recent.id
                  JOIN game.russianroulette_round_player AS p ON p.round_id = r.id
                  LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                                    sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                                    sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                               FROM recent AS w
                               JOIN ledger.transaction AS t
                                 ON t.reference_kind = {{LedgerReferenceKind.RussianRouletteRound}} AND t.reference_id = w.id
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE a.kind = {{(short)AccountKind.PlayerMain}}
                              GROUP BY t.reference_id, a.owner_id) AS moved
                         ON moved.round_id = r.id AND moved.player_id = p.player_id
                 WHERE coalesce(moved.debited, 0) <> p.stake
                    OR (r.status = {{(short)RussianRouletteRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
                    OR (r.status = {{(short)RussianRouletteRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
                    OR (r.status NOT IN ({{(short)RussianRouletteRoundStatus.Settled}}, {{(short)RussianRouletteRoundStatus.Voided}})
                        AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
                 GROUP BY r.id
                UNION ALL
                SELECT t.reference_id,
                       format('Russian Roulette round %s%s: ledger transaction %s moves %s accounts that are none of its players'' main accounts, its escrow or the house''s capital, the first is account %s (kind %s, owner %s) by %s',
                              t.reference_id, CASE WHEN r.id IS NULL THEN ' (no such round)' ELSE '' END, t.id, count(*),
                              (array_agg(a.id ORDER BY a.id))[1], (array_agg(a.kind ORDER BY a.id))[1],
                              (array_agg(a.owner_id ORDER BY a.id))[1], (array_agg(e.amount ORDER BY a.id))[1])
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.russianroulette_round AS r ON r.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.RussianRouletteRound}} AND t.created_at >= {{HouseFundWindowOpens}}
                   AND (r.id IS NULL
                        OR NOT (a.kind = {{(short)AccountKind.HouseCapital}}
                                OR (a.kind = {{(short)AccountKind.RussianRouletteRoundEscrow}} AND a.owner_id = r.id)
                                OR (a.kind = {{(short)AccountKind.PlayerMain}}
                                    AND EXISTS (SELECT 1
                                                  FROM game.russianroulette_round_player AS p
                                                 WHERE p.round_id = r.id AND p.player_id = a.owner_id))))
                 GROUP BY t.reference_id, r.id, t.id) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // A popped jackpot of a recent round (RecentRounds) shared every player that bet its chamber, each with all it staked there, and no one
    // else (docs/THIET-KE-HU.md §5; as Tam Hoa's). The pop's gate is a chamber of the cylinder, 1..6 (RussianRouletteJackpotAsker), so the
    // bets it reads are those gates'. The shares' transfer is held to the shares (JackpotPopPaidItsRealPlayers) and their sum to the pop's
    // amount (JackpotPopSharedAsItsAmountSays): a player left out, its part given to the others, passes both. The game's guests never bet:
    // every bettor has a wallet. The subject is the pop.
    private static readonly string PopWalletsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT p.id,
               format('Russian Roulette jackpot pop %s (round %s, chamber %s): player %s bet %s on the chamber, its share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM recent
          JOIN game.jackpot_pop AS p
            ON p.game_id = {{GameId}} AND p.round_id = recent.id AND p.status = {{(short)JackpotPopStatus.Popped}}
         CROSS JOIN LATERAL (SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                               FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                                       FROM game.russianroulette_bet AS bet
                                      WHERE bet.round_id = p.round_id AND bet.entry = p.gate
                                      GROUP BY bet.player_id) AS b
                               FULL JOIN (SELECT x.player_id, x.stake
                                            FROM game.jackpot_share AS x
                                           WHERE x.pop_id = p.id AND x.wallet) AS s
                                      ON s.player_id = b.player_id) AS d
         WHERE coalesce(d.staked, 0) <> coalesce(d.stake, 0)
         ORDER BY p.id, d.player_id
         LIMIT $1
        """;

    // 🔴 A settled round of the draw (result_source 1) shows the outcome its hash was made of: the string 8006 tells,
    // '#<counter>:___[RED|GREEN - Viên đạn <chamber>]___[key]', hashes to the md5 published by its 8005 (contract §7). Only a round marked as
    // a lever's (2 the admin's set result, 3 auto-lose, 4 a pop) is skipped — by its mark, never by the outcome it shows: a steered round
    // without its mark is reported. V930's ck_russianroulette_round_drawn_shown holds the same on every write; this holds it on what is there,
    // whatever wrote it. A settled round's key and outcome are public (its 8006 told them); the outcome drawn at its open is not read here.
    // The recent rounds' (RecentRounds).
    private static readonly string CommitmentSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT r.id,
               format('Russian Roulette round %s (#%s) is marked as drawn, but the outcome it shows (starter %s, chamber %s) is not the one its hash %s was made of: a lever chose it unmarked',
                      r.id, r.counter, r.starter, r.chamber, r.md5),
               count(*) OVER ()
          FROM recent
          JOIN game.russianroulette_round AS r ON r.id = recent.id
         WHERE r.status = {{(short)RussianRouletteRoundStatus.Settled}}
           AND r.result_source = {{(short)ResultSource.Drawn}}
           AND r.md5 <> encode(sha256(convert_to(game.russianroulette_result_text(r.counter, r.starter, r.chamber, r.result_key), 'UTF8')), 'hex')
         ORDER BY r.id
         LIMIT $1
        """;

    // No round is still live past its settlement time and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Russian Roulette round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.counter, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.russianroulette_round AS r
         WHERE r.status IN ({{(short)RussianRouletteRoundStatus.Open}}, {{(short)RussianRouletteRoundStatus.Closed}}, {{(short)RussianRouletteRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

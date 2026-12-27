using System.Globalization;
using Games.HacHong;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Hắc Hồng 610 (docs/cong/go88/HOP-DONG-HAC-HONG.md §7, §8.2; the money path of HacHongRoundStore), a copy of Tam Hoa's set
// (LedgerReconciler.TamHoa.cs): its rounds keep their money in their own escrow (hac_hong_round_escrow, owner = round id) and every ledger
// transaction of a round references it (HacHongRound, round id). A pop's shares are the jackpot's own transactions (JackpotPop, from the
// house), checked by the jackpot's set: a round's return here never holds them; that they went to everyone on the popped entry is checked
// here (HacHongPopSharedEveryWalletOnItsEntry). Two checks more than Tam Hoa's: a round of the draw shows the cards its hash was made of
// (HacHongRoundOfTheDrawKeepsItsCommitment) — 🔴 a round a lever chose is skipped only by its mark (result_source 2, 3, 4), never by the
// cards it shows —, and a popped round shows a straight flush of the suit that was popped
// (HacHongPoppedRoundShowsItsSuitsStraightFlush): the pool's gate and the entry the round pays are one.
//
// The round checks read the rounds of RecentRounds alone (the house-banked games' window, LedgerReconciler.Window.cs): what they read of a
// round no longer changes once it has ended. The ended rounds' escrows are read whole: an escrow is an account any transaction could touch,
// whatever its reference, and only the escrow's balance says so.
public sealed class HacHongReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "HacHong";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.HacHongRound], [AccountKind.HacHongRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.HacHongEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.HacHongLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.HacHongPositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.HacHongRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.HacHongPopSharedEveryWalletOnItsEntry, PopWalletsSql),
        new SqlCheck(ReconciliationCheck.HacHongPoppedRoundShowsItsSuitsStraightFlush, PoppedCardsSql),
        new SqlCheck(ReconciliationCheck.HacHongRoundOfTheDrawKeepsItsCommitment, CommitmentSql),
        new SqlCheck(ReconciliationCheck.HacHongGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.HacHongRoundGotWhatItsCardsSay,
            (run, cancellationToken) => CollectResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    private const short GameId = HacHongGame.GameId;

    // The rounds the round checks read: the game's live round, whenever it opened (uq_hachong_round_live); those settled or refunded in the
    // window (ix_hachong_round_settled, ix_hachong_round_voided); and every round a ledger transaction made in the window names
    // (ix_transaction_created_at) — the money moving again for a round that ended long ago brings it back. The window opens at the last run
    // that completed less its two hours (HouseFundWindowOpens): no round falls between two runs.
    private static readonly string RecentRounds = $$"""
        SELECT r.id
          FROM game.hachong_round AS r
         WHERE r.game_id = {{GameId}}
           AND r.status IN ({{(short)HacHongRoundStatus.Open}}, {{(short)HacHongRoundStatus.Closed}}, {{(short)HacHongRoundStatus.Voiding}})
        UNION
        SELECT r.id
          FROM game.hachong_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)HacHongRoundStatus.Settled}} AND r.settled_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT r.id
          FROM game.hachong_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)HacHongRoundStatus.Voided}} AND r.voided_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT t.reference_id
          FROM ledger.transaction AS t
         WHERE t.reference_kind = {{LedgerReferenceKind.HacHongRound}} AND t.created_at >= {{HouseFundWindowOpens}}
        """;

    /// <summary>
    /// <see cref="ReconciliationCheck.HacHongRoundGotWhatItsCardsSay"/>: every round settled within the window
    /// (<see cref="HouseFundWindowOpens"/>) is settled AGAIN by the game's rules (<see cref="RoundRules.Settle"/>: each entry the three
    /// cards make pays its rate) from its stored cards — the ones it SHOWED, whatever chose them — and its bets, and each player's stored
    /// return compared with what the rules give. A round the rules refuse to read — cards that are no hand, a bet off the nine entries — is
    /// a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (short[] Cards, Dictionary<long, long> Stored, List<PlacedBet> Bets)>();
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.result, p.player_id, coalesce(p.returned, -1)
              FROM game.hachong_round AS r
              JOIN game.hachong_round_player AS p ON p.round_id = r.id
             WHERE r.game_id = {GameId} AND r.status = {(short)HacHongRoundStatus.Settled} AND r.settled_at >= {HouseFundWindowOpens}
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
                    rounds[id] = round = (reader.IsDBNull(1) ? [] : reader.GetFieldValue<short[]>(1), [], []);
                }

                round.Stored[reader.GetInt64(2)] = reader.GetInt64(3);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.player_id, b.entry, b.amount
              FROM game.hachong_bet AS b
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
                rounds[reader.GetInt64(0)].Bets.Add(new PlacedBet(reader.GetInt64(1), (BetEntry)reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var shown = Outcome.Of([.. round.Cards.Select(card => (int)card)]);
                var given = RoundRules.Settle(shown, round.Bets).ReturnedByPlayer;
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Hac Hong round {id}: {wrong.Count} players store another return than its cards give, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the cards");
                }
            }
            catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Hac Hong round {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.HacHongRoundGotWhatItsCardsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.HacHongRoundGotWhatItsCardsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.HacHongRoundGotWhatItsCardsSay} are not listed"));
        }

        return rounds.Count;
    }

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Hac Hong round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.hachong_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HacHongRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)HacHongRoundStatus.Settled}}, {{(short)HacHongRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Hac Hong round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.counter, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.hachong_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HacHongRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.hachong_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.hachong_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)HacHongRoundStatus.Open}}, {{(short)HacHongRoundStatus.Closed}}, {{(short)HacHongRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways: the recent rounds' (RecentRounds).
    private static readonly string PositionsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT coalesce(p.round_id, s.round_id),
               format('Hac Hong round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM (SELECT pos.round_id, pos.player_id, pos.stake
                  FROM recent
                  JOIN game.hachong_round_player AS pos ON pos.round_id = recent.id) AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM recent
                       JOIN game.hachong_bet AS bet ON bet.round_id = recent.id
                      GROUP BY bet.round_id, bet.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked, and credited what the round
    // stored for them — a settled round its return (every player of it has one), a refunded round the stake, a live round nothing yet. A
    // loser is credited nothing, and has no entry for it. A pop's share is not here: it is the jackpot's transaction, not the round's. The
    // recent rounds' (RecentRounds).
    //
    // And the other way: every entry of a round's transaction made in the window is on the main account of one of its players, on its own
    // escrow or on the house's capital — the only accounts its bets, settlement and refund move (HacHongRoundStore). The first half reads
    // the players' main accounts alone: an entry paying someone with no position in the round, or any other account, or a transaction
    // naming no round, passes it. Listed by the transaction, under its round's reference.
    private static readonly string RoundPaidSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('Hac Hong round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                              r.id, r.counter, r.status, count(*), min(p.player_id)) AS detail
                  FROM recent
                  JOIN game.hachong_round AS r ON r.id = recent.id
                  JOIN game.hachong_round_player AS p ON p.round_id = r.id
                  LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                                    sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                                    sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                               FROM recent AS w
                               JOIN ledger.transaction AS t
                                 ON t.reference_kind = {{LedgerReferenceKind.HacHongRound}} AND t.reference_id = w.id
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE a.kind = {{(short)AccountKind.PlayerMain}}
                              GROUP BY t.reference_id, a.owner_id) AS moved
                         ON moved.round_id = r.id AND moved.player_id = p.player_id
                 WHERE coalesce(moved.debited, 0) <> p.stake
                    OR (r.status = {{(short)HacHongRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
                    OR (r.status = {{(short)HacHongRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
                    OR (r.status NOT IN ({{(short)HacHongRoundStatus.Settled}}, {{(short)HacHongRoundStatus.Voided}})
                        AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
                 GROUP BY r.id
                UNION ALL
                SELECT t.reference_id,
                       format('Hac Hong round %s%s: ledger transaction %s moves %s accounts that are none of its players'' main accounts, its escrow or the house''s capital, the first is account %s (kind %s, owner %s) by %s',
                              t.reference_id, CASE WHEN r.id IS NULL THEN ' (no such round)' ELSE '' END, t.id, count(*),
                              (array_agg(a.id ORDER BY a.id))[1], (array_agg(a.kind ORDER BY a.id))[1],
                              (array_agg(a.owner_id ORDER BY a.id))[1], (array_agg(e.amount ORDER BY a.id))[1])
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.hachong_round AS r ON r.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.HacHongRound}} AND t.created_at >= {{HouseFundWindowOpens}}
                   AND (r.id IS NULL
                        OR NOT (a.kind = {{(short)AccountKind.HouseCapital}}
                                OR (a.kind = {{(short)AccountKind.HacHongRoundEscrow}} AND a.owner_id = r.id)
                                OR (a.kind = {{(short)AccountKind.PlayerMain}}
                                    AND EXISTS (SELECT 1
                                                  FROM game.hachong_round_player AS p
                                                 WHERE p.round_id = r.id AND p.player_id = a.owner_id))))
                 GROUP BY t.reference_id, r.id, t.id) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // A popped jackpot of a recent round (RecentRounds) shared every player that bet its entry, each with all it staked there, and no one
    // else (docs/THIET-KE-HU.md §5; as Tam Hoa's). The shares' transfer is held to the shares (JackpotPopPaidItsRealPlayers) and their sum
    // to the pop's amount (JackpotPopSharedAsItsAmountSays): a player left out, its part given to the others, passes both. Hắc Hồng has no
    // bots at the felt: every bettor has a wallet. The subject is the pop.
    private static readonly string PopWalletsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT p.id,
               format('Hac Hong jackpot pop %s (round %s, entry %s): player %s bet %s on the entry, its share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM recent
          JOIN game.jackpot_pop AS p
            ON p.game_id = {{GameId}} AND p.round_id = recent.id AND p.status = {{(short)JackpotPopStatus.Popped}}
         CROSS JOIN LATERAL (SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                               FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                                       FROM game.hachong_bet AS bet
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

    // 🔴 A popped round shows a straight flush of the suit that was popped, and is marked as the pop's (result_source 4): the pool's gate
    // and the entry the round pays are one — the entry 5..8 is the suit 0..3. V920's trigger holds the same on every write; this holds it
    // on what is there, whatever wrote it. The recent rounds' (RecentRounds).
    private static readonly string PoppedCardsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT r.id,
               format('Hac Hong round %s (#%s) popped on entry %s but shows %s (source %s): a pop shows a straight flush of its own suit',
                      r.id, r.counter, p.gate, r.result, r.result_source),
               count(*) OVER ()
          FROM recent
          JOIN game.hachong_round AS r ON r.id = recent.id
          JOIN game.jackpot_pop AS p
            ON p.game_id = {{GameId}} AND p.round_id = r.id AND p.status = {{(short)JackpotPopStatus.Popped}}
         WHERE r.status IN ({{(short)HacHongRoundStatus.Closed}}, {{(short)HacHongRoundStatus.Settled}})
           AND (r.result_source IS DISTINCT FROM {{(short)ResultSource.Jackpot}}
                OR NOT game.hachong_is_straight_flush(r.result)
                OR (r.result[1] % 4) IS DISTINCT FROM (p.gate - {{(short)BetEntry.Spade}}))
         ORDER BY r.id
         LIMIT $1
        """;

    // 🔴 A settled round of the draw (result_source 1) shows the cards its hash was made of: the string 5006 tells,
    // '#<counter>{<cards SHOWN>}<key>', hashes to the md5 published by its 5005 (contract §7). Only a round marked as a lever's (2 the
    // admin's set result, 3 auto-lose, 4 a pop) is skipped — by its mark, never by the cards it shows: a steered round without its mark is
    // reported. V920's ck_hachong_round_drawn_shown holds the same on every write; this holds it on what is there, whatever wrote it. A
    // settled round's key and cards are public (its 5006 told them); the cards drawn at its open are not read here. The recent rounds'.
    private static readonly string CommitmentSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT r.id,
               format('Hac Hong round %s (#%s) is marked as drawn, but the cards it shows (%s) are not the ones its hash %s was made of: a lever chose them unmarked',
                      r.id, r.counter, r.result, r.md5),
               count(*) OVER ()
          FROM recent
          JOIN game.hachong_round AS r ON r.id = recent.id
         WHERE r.status = {{(short)HacHongRoundStatus.Settled}}
           AND r.result_source = {{(short)ResultSource.Drawn}}
           AND r.md5 <> encode(sha256(convert_to('#' || r.counter::text || '{' || r.result[1]::text || ',' || r.result[2]::text || ','
                                                 || r.result[3]::text || '}' || r.result_key, 'UTF8')), 'hex')
         ORDER BY r.id
         LIMIT $1
        """;

    // No round is still live past its settlement time and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Hac Hong round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.counter, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.hachong_round AS r
         WHERE r.status IN ({{(short)HacHongRoundStatus.Open}}, {{(short)HacHongRoundStatus.Closed}}, {{(short)HacHongRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

using System.Globalization;
using Games.XiDach;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Xì Dách (docs/THIET-KE-XI-HOANG-GIA.md §9), every version of the family: its rounds keep every stake in their own escrow (xi_dach_round_escrow,
// owner = round id) until ONE settlement transaction, and every ledger transaction of a round references it (XiDachRound, round id). A player's
// main account is debited its bets; at the settlement it takes returned − extra_paid, a debit when a double loss asked more than came back.
public sealed class XiDachReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "XiDach";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.XiDachRound], [AccountKind.XiDachRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.XiDachEndedRoundEscrowIsEmpty, XiDachEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XiDachLiveRoundEscrowHoldsItsStakes, XiDachLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XiDachPositionsEqualTheirBets, XiDachPositionsSql),
        new SqlCheck(ReconciliationCheck.XiDachRoundPaidEachPlayerItsNet, XiDachRoundPaidSql),
        new SqlCheck(ReconciliationCheck.XiDachGameKeepsItsSchedule, XiDachScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.XiDachRoundGotWhatItsCardsSay,
            (run, cancellationToken) => CollectXiDachResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
        new SqlCheck(ReconciliationCheck.XiDachShortDoubleLossLeftTheWalletEmpty, XiDachShortfallSql),
        new SqlCheck(ReconciliationCheck.XiDachGuestsStakeNothing, XiDachGuestsSql),
    ];

    /// <summary>How far back rounds are settled again: what this one run reads stays small.</summary>
    private static readonly TimeSpan XiDachResettleWindow = TimeSpan.FromDays(2);

    // A round settled, ended with no main stake, or refunded has emptied its escrow.
    private static readonly string XiDachEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xi Dach round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.xidach_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XiDachRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)XiDachRoundStatus.Settled}}, {{(short)XiDachRoundStatus.Empty}}, {{(short)XiDachRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too.
    private static readonly string XiDachLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xi Dach round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.xidach_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XiDachRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.xidach_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.xidach_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)XiDachRoundStatus.Betting}}, {{(short)XiDachRoundStatus.Drawing}}, {{(short)XiDachRoundStatus.Dealer}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways.
    private const string XiDachPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Xi Dach round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.xidach_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.xidach_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its row: debited its stake — and, settled, what a double loss asked
    // beyond what came back — credited what came back beyond that; refunded, credited its stake; live, nothing yet. Both ways: a main account
    // the round's transactions moved without a position in it is told too.
    private static readonly string XiDachRoundPaidSql = $$"""
        SELECT r.id,
               format('Xi Dach round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(coalesce(p.player_id, moved.player_id))),
               count(*) OVER ()
          FROM (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                       sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                       sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.XiDachRound}}
                   AND a.kind = {{(short)AccountKind.PlayerMain}}
                 GROUP BY t.reference_id, a.owner_id) AS moved
          FULL JOIN game.xidach_round_player AS p ON p.round_id = moved.round_id AND p.player_id = moved.player_id
          JOIN game.xidach_round AS r ON r.id = coalesce(p.round_id, moved.round_id)
         WHERE p.player_id IS NULL
            OR (r.status = {{(short)XiDachRoundStatus.Settled}}
                AND (p.returned IS NULL
                     OR coalesce(moved.debited, 0) <> p.stake + greatest(p.extra_paid - p.returned, 0)
                     OR coalesce(moved.credited, 0) <> greatest(p.returned - p.extra_paid, 0)))
            OR (r.status = {{(short)XiDachRoundStatus.Voided}} AND (coalesce(moved.debited, 0) <> p.stake OR coalesce(moved.credited, 0) <> p.stake))
            OR (r.status NOT IN ({{(short)XiDachRoundStatus.Settled}}, {{(short)XiDachRoundStatus.Voided}})
                AND (coalesce(moved.debited, 0) <> p.stake OR p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A double loss asks the stake once more, and takes what the wallet holds when it cannot pay it all: a position whose extra came in short
    // (extra_paid < extra_due) left its wallet at 0 — the settlement's leg on its main account ends at balance 0 (review 2026-11-06, L1). A leg
    // of 0 has no entry to look at: nothing came back and nothing could be taken, the wallet was empty already.
    private static readonly string XiDachShortfallSql = $$"""
        SELECT r.id,
               format('Xi Dach round %s (#%s): player %s paid %s of the %s its double loss asked, and its wallet was left at %s',
                      r.id, r.gn, p.player_id, p.extra_paid, p.extra_due, e.balance_after),
               count(*) OVER ()
          FROM game.xidach_round_player AS p
          JOIN game.xidach_round AS r ON r.id = p.round_id
          JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.XiDachRound}} AND t.reference_id = r.id AND t.kind = {{(short)TransactionKind.Settle}}
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = p.player_id
          JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
         WHERE r.status = {{(short)XiDachRoundStatus.Settled}} AND p.extra_paid < p.extra_due AND e.balance_after <> 0
         ORDER BY r.id, p.player_id
         LIMIT $1
        """;

    // A Xì Dách round still live past what it waits for — the deal, the plan, the settlement — and the grace: its stakes sit in its escrow and
    // its table stands still. now(): the snapshot's own time.
    private static readonly string XiDachScheduleSql = $$"""
        SELECT r.id,
               format('Xi Dach round %s (#%s) is still live (status %s) %s after its next step was due: its table stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - coalesce(r.finish_at, r.host_at, r.closes_at))),
               count(*) OVER ()
          FROM game.xidach_round AS r
         WHERE r.status IN ({{(short)XiDachRoundStatus.Betting}}, {{(short)XiDachRoundStatus.Drawing}}, {{(short)XiDachRoundStatus.Dealer}})
           AND now() > coalesce(r.finish_at, r.host_at, r.closes_at) + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    // A guest stakes nothing (docs/THIET-KE-XI-HOANG-GIA.md §19, V264): no crowd name (kind 3) holds a position or a bet of a Xi Dach round, and no
    // guest of a round - a shown bet in it - holds a position or places a bet in that round; every hand dealt is a position's or a guest's (hand 0).
    private const string XiDachGuestsSql = """
        SELECT x.round_id,
               format('Xi Dach round %s: %s', x.round_id, x.detail),
               count(*) OVER ()
          FROM (SELECT p.round_id, format('crowd name %s holds a position of %s', p.player_id, p.stake) AS detail
                  FROM game.xidach_round_player AS p
                  JOIN identity.player AS i ON i.id = p.player_id
                 WHERE i.kind = 3
                UNION ALL
                SELECT b.round_id, format('crowd name %s placed bet %s', b.player_id, b.id)
                  FROM game.xidach_bet AS b
                  JOIN identity.player AS i ON i.id = b.player_id
                 WHERE i.kind = 3
                UNION ALL
                SELECT g.round_id, format('guest %s holds a position or places a bet', g.player_id)
                  FROM game.xidach_guest_bet AS g
                 WHERE EXISTS (SELECT 1 FROM game.xidach_round_player AS p WHERE p.round_id = g.round_id AND p.player_id = g.player_id)
                    OR EXISTS (SELECT 1 FROM game.xidach_bet AS b WHERE b.round_id = g.round_id AND b.player_id = g.player_id)
                UNION ALL
                SELECT h.round_id, format('hand %s of player %s is neither a position''s nor a guest''s', h.hand_no, h.player_id)
                  FROM game.xidach_hand AS h
                 WHERE NOT EXISTS (SELECT 1 FROM game.xidach_round_player AS p WHERE p.round_id = h.round_id AND p.player_id = h.player_id)
                   AND NOT (h.hand_no = 0 AND EXISTS (SELECT 1 FROM game.xidach_guest_bet AS g WHERE g.round_id = h.round_id AND g.player_id = h.player_id))) AS x
         ORDER BY x.round_id
         LIMIT $1
        """;

    /// <summary>
    /// <see cref="ReconciliationCheck.XiDachRoundGotWhatItsCardsSay"/>: every round settled within the window is settled AGAIN by the family's rules
    /// (<see cref="XiDachRoundStore.SettlementOf"/>) from its stored cards, the dealer's counts at each check and its bets — its dealer's turn played
    /// again too (<see cref="XiDachRoundRow.Plan"/>) — and each player's stored return and double-loss due compared with what the rules give. A
    /// round the rules refuse to read is a violation too.
    /// </summary>
    /// <returns>The rounds it played again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectXiDachResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (long Gn, bool Solo, IReadOnlyList<Card> Dealer, List<XiDachHandRow> Hands, List<XiDachBetTotal> Bets, List<XiDachPosition> Positions, List<XiDachGuestBet> GuestBets)>();
        await using (var command = new NpgsqlCommand(
            $$"""
            SELECT r.id, r.gn, r.solo, r.dealer_cards FROM game.xidach_round AS r
             WHERE r.status = {{(short)XiDachRoundStatus.Settled}} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)XiDachResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)] = (reader.GetInt64(1), reader.GetBoolean(2), [.. reader.GetFieldValue<short[]>(3).Select(index => new Card(index))], [], [], [], []);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        var ids = rounds.Keys.ToArray();
        await ReadEachAsync(
            "SELECT round_id, player_id, hand_no, cards, stood, auto_drawn, dealer_count FROM game.xidach_hand WHERE round_id = ANY ($1) ORDER BY round_id, player_id, hand_no",
            reader => rounds[reader.GetInt64(0)].Hands.Add(new XiDachHandRow(
                new HandKey(reader.GetInt64(1), reader.GetInt16(2)),
                [.. reader.GetFieldValue<short[]>(3).Select(index => new Card(index))],
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.IsDBNull(6) ? null : reader.GetInt16(6))));
        await ReadEachAsync(
            "SELECT round_id, player_id, hand_no, gate, target_id, max(total) FROM game.xidach_bet WHERE round_id = ANY ($1) GROUP BY round_id, player_id, hand_no, gate, target_id ORDER BY 1, 2, 3, 4",
            reader => rounds[reader.GetInt64(0)].Bets.Add(new XiDachBetTotal(
                reader.GetInt64(1), reader.GetInt16(2), (BetGate)reader.GetInt16(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.GetInt64(5))));
        await ReadEachAsync(
            "SELECT round_id, player_id, stake, returned, extra_due, extra_paid FROM game.xidach_round_player WHERE round_id = ANY ($1) ORDER BY round_id, player_id",
            reader => rounds[reader.GetInt64(0)].Positions.Add(new XiDachPosition(
                reader.GetInt64(1), reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetInt64(5))));

        // The guests' shown bets: a guest's hand is a hand without money (docs/THIET-KE-XI-HOANG-GIA.md §19), settled again as such.
        await ReadEachAsync(
            "SELECT round_id, player_id, amount, shown_at FROM game.xidach_guest_bet WHERE round_id = ANY ($1) ORDER BY round_id, player_id",
            reader => rounds[reader.GetInt64(0)].GuestBets.Add(new XiDachGuestBet(reader.GetInt64(1), reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3))));

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds)
        {
            string? detail = null;
            try
            {
                var row = new XiDachRoundRow(
                    id, 0, round.Gn, XiDachRoundStatus.Settled, round.Solo, 1, 1, 1, 1,
                    default, default, default, null, null, null, null, null, null, null, null, null, null,
                    round.Dealer, false, round.Hands, round.Bets, round.Positions) { GuestBets = round.GuestBets };
                _ = row.Plan();
                var given = XiDachRoundStore.SettlementOf(row).Players.ToDictionary(player => player.PlayerId);
                var wrong = round.Positions
                    .Where(position => !given.TryGetValue(position.PlayerId, out var owed) || owed.Returned != position.Returned || owed.ExtraDue != position.ExtraDue)
                    .ToList();
                if (wrong.Count > 0)
                {
                    var first = wrong[0];
                    var owed = given.GetValueOrDefault(first.PlayerId);
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Xi Dach round {id} (#{round.Gn}): {wrong.Count} players store another return than its cards give, the first is player {first.PlayerId} — "
                        + $"{first.Returned} back and {first.ExtraDue} due stored, {owed?.Returned} and {owed?.ExtraDue} by the cards");
                }
            }
            catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Xi Dach round {id} (#{round.Gn}) cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.XiDachRoundGotWhatItsCardsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.XiDachRoundGotWhatItsCardsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.XiDachRoundGotWhatItsCardsSay} are not listed"));
        }

        return rounds.Count;

        async Task ReadEachAsync(string text, Action<NpgsqlDataReader> row)
        {
            await using var command = new NpgsqlCommand(text, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ids });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                row(reader);
            }
        }
    }
}

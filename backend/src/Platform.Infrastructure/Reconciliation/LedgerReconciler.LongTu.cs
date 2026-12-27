using System.Globalization;
using Games.LongTu;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LongTu;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Long Tu 612 (docs/cong/go88/HOP-DONG-LONG-TU.md §7, §8.2; the money path of LongTuRoundStore), Tam Hoa's set without the jackpot
// (LedgerReconciler.TamHoa.cs): its rounds keep their money in their own escrow (long_tu_round_escrow, owner = round id) and every ledger
// transaction of a round references it (LongTuRound, round id). Long Tu has no jackpot of any kind (contract §1), so no pop check.
//
// Two checks the gate games have no need of, because Long Tu PRICES EACH CELL OFF THE BOARD IN FRONT OF IT rather than paying a fixed
// table (contract §2):
//   * LongTuCellsArePricedOffTheirBoard counts the six quotes again, from the cards the round shows, and compares them with the ones it
//     published at its open — and every bet's own quote with its cell's. The price a bet was taken at is in its row (the lead,
//     2026-12-27) and the settlement pays from there: this is what holds that row to the board.
//   * LongTuRoundGotWhatItsResultSays settles each round again from its bets, their own quotes and the result it shows.
// A lever may swap only the FOURTH card of a side, which no turn is priced off, so the quotes are checked on EVERY settled round — a
// steered one included; only the commitment is skipped by the lever's mark.
//
// The round checks read the rounds of RecentRounds alone (the house-banked games' window, LedgerReconciler.Window.cs): what they read of a
// round no longer changes once it has ended. The ended rounds' escrows are read whole: an escrow is an account any transaction could touch,
// whatever its reference, and only the escrow's balance says so.
public sealed class LongTuReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "LongTu";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.LongTuRound], [AccountKind.LongTuRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.LongTuEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.LongTuLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.LongTuPositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.LongTuRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.LongTuRoundOfTheDrawKeepsItsCommitment, CommitmentSql),
        new SqlCheck(ReconciliationCheck.LongTuRoundShowsTheCardsItWasDealt, ShownCardsSql),
        new SqlCheck(ReconciliationCheck.LongTuGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.LongTuRoundGotWhatItsResultSays,
            (run, cancellationToken) => CollectAsync(run, ReconciliationCheck.LongTuRoundGotWhatItsResultSays, SettledWrong, cancellationToken)),
        new CollectedCheck(
            ReconciliationCheck.LongTuCellsArePricedOffTheirBoard,
            (run, cancellationToken) => CollectAsync(run, ReconciliationCheck.LongTuCellsArePricedOffTheirBoard, PricedWrong, cancellationToken)),
    ];

    private const short GameId = LongTuGame.GameId;

    // The rounds the round checks read: the game's live round, whenever it opened (uq_longtu_round_live); those settled or refunded in the
    // window (ix_longtu_round_settled, ix_longtu_round_voided); and every round a ledger transaction made in the window names
    // (ix_transaction_created_at) — the money moving again for a round that ended long ago brings it back. The window opens at the last run
    // that completed less its two hours (HouseFundWindowOpens): no round falls between two runs.
    private static readonly string RecentRounds = $$"""
        SELECT r.id
          FROM game.longtu_round AS r
         WHERE r.game_id = {{GameId}}
           AND r.status IN ({{(short)LongTuRoundStatus.Open}}, {{(short)LongTuRoundStatus.Closed}}, {{(short)LongTuRoundStatus.Voiding}})
        UNION
        SELECT r.id
          FROM game.longtu_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)LongTuRoundStatus.Settled}} AND r.settled_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT r.id
          FROM game.longtu_round AS r
         WHERE r.game_id = {{GameId}} AND r.status = {{(short)LongTuRoundStatus.Voided}} AND r.voided_at >= {{HouseFundWindowOpens}}
        UNION
        SELECT t.reference_id
          FROM ledger.transaction AS t
         WHERE t.reference_kind = {{LedgerReferenceKind.LongTuRound}} AND t.created_at >= {{HouseFundWindowOpens}}
        """;

    /// <summary>
    /// One check over the rounds settled within the window (<see cref="HouseFundWindowOpens"/>), read with their positions and their bets:
    /// <paramref name="wrong"/> says what each round gets wrong, or null when it is sound. Each check reads them again — they are a
    /// window's worth of rounds, and both reads are in the run's own transaction.
    /// </summary>
    /// <returns>The rounds it read: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectAsync(
        ReconciliationRun run,
        ReconciliationCheck check,
        Func<long, SettledRound, string?> wrong,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(wrong);
        var rounds = await ReadSettledAsync(run.Connection, run.Transaction, cancellationToken).ConfigureAwait(false);
        var reported = new Reported(check, run.Violations);
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            reported.Add(id, wrong(id, round));
        }

        reported.Close();
        return rounds.Count;
    }

    /// <summary>The rounds settled within the window, each with its result, its cards, its quotes, its positions and its bets.</summary>
    private static async Task<Dictionary<long, SettledRound>> ReadSettledAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, SettledRound>();
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.counter, coalesce(r.result, 0), r.shown_blue, r.shown_red, r.odds_blue, r.odds_red
              FROM game.longtu_round AS r
             WHERE r.game_id = {GameId} AND r.status = {(short)LongTuRoundStatus.Settled} AND r.settled_at >= {HouseFundWindowOpens}
             ORDER BY r.id
            """,
            connection,
            transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)] = new SettledRound(
                    reader.GetInt64(1),
                    reader.GetInt16(2),
                    LongTuRoundStore.Cards(reader, 3),
                    LongTuRoundStore.Cards(reader, 4),
                    LongTuRoundStore.ReadQuotes(reader, 5, 6),
                    [],
                    []);
            }
        }

        if (rounds.Count == 0)
        {
            return rounds;
        }

        var ids = rounds.Keys.ToArray();
        await using (var command = new NpgsqlCommand(
            """
            SELECT p.round_id, p.player_id, coalesce(p.returned, -1)
              FROM game.longtu_round_player AS p
             WHERE p.round_id = ANY ($1)
             ORDER BY p.round_id, p.player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(Rounds(ids));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Stored[reader.GetInt64(1)] = reader.GetInt64(2);
            }
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.player_id, b.turn, b.side, b.amount, b.odds
              FROM game.longtu_bet AS b
             WHERE b.round_id = ANY ($1)
             ORDER BY b.round_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(Rounds(ids));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new PlacedBet(
                    reader.GetInt64(1), reader.GetInt16(2), (BetSide)reader.GetInt16(3), reader.GetInt64(4), reader.GetInt16(5)));
            }
        }

        return rounds;
    }

    /// <summary>A settled round as its rows have it.</summary>
    private sealed record SettledRound(
        long Counter,
        short Result,
        int[] Blue,
        int[] Red,
        IReadOnlyList<TurnOdds> Quotes,
        Dictionary<long, long> Stored,
        List<PlacedBet> Bets);

    /// <summary>
    /// <see cref="ReconciliationCheck.LongTuRoundGotWhatItsResultSays"/>: the round is settled AGAIN by the game's rules
    /// (<see cref="RoundRules.Settle"/>) from the result it SHOWED, whatever chose it, its bets and the quote each bet was taken at, and
    /// each player's stored return is compared with what the rules give. A round the rules refuse to read is a violation too.
    /// </summary>
    private static string? SettledWrong(long id, SettledRound round)
    {
        try
        {
            var given = RoundRules.Settle((RoundOutcome)round.Result, round.Bets).ReturnedByPlayer;
            var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
            if (wrong.Count == 0)
            {
                return given.Count == round.Stored.Count
                    ? null
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"Long Tu round {id} (#{round.Counter}): {given.Count} players bet in it and {round.Stored.Count} hold a position");
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"Long Tu round {id} (#{round.Counter}): {wrong.Count} players store another return than its result gives, the first is "
                + $"player {wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the result");
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Long Tu round {id} (#{round.Counter}) cannot be settled again from what it stores: {unreadable.Message}");
        }
    }

    /// <summary>
    /// 🔴 <see cref="ReconciliationCheck.LongTuCellsArePricedOffTheirBoard"/>: the six quotes the round published are counted again from
    /// the cards it shows (<see cref="Odds.ForRound"/>) — the first three of each side are what each turn was priced off, and no lever may
    /// touch them — and every bet's own quote is compared with its cell's. A price nobody can trace back to a board is a price somebody
    /// chose.
    /// </summary>
    private static string? PricedWrong(long id, SettledRound round)
    {
        TurnOdds[] board;
        try
        {
            board = Odds.ForRound(Deal.Of(round.Blue, round.Red));
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or InvalidOperationException)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Long Tu round {id} (#{round.Counter}) shows cards that cannot be priced: {unreadable.Message}");
        }

        for (var turn = 0; turn < board.Length; turn++)
        {
            if (board[turn] != round.Quotes[turn])
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Long Tu round {id} (#{round.Counter}) published {round.Quotes[turn]} on turn {turn}, whose cards are worth "
                    + $"{board[turn]}");
            }
        }

        foreach (var bet in round.Bets)
        {
            if (bet.Turn < 0 || bet.Turn >= board.Length || bet.OddsHundredths != board[bet.Turn].Of(bet.Side))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"Long Tu round {id} (#{round.Counter}): player {bet.PlayerId} was taken at {bet.OddsHundredths} on turn {bet.Turn} "
                    + $"of side {(short)bet.Side}, which the round prices at "
                    + $"{(bet.Turn >= 0 && bet.Turn < board.Length ? board[bet.Turn].Of(bet.Side) : 0)}");
            }
        }

        return null;
    }

    /// <summary>One check's violations while a pass runs: the first <see cref="MaxListedPerCheck"/> by name, the rest by their number.</summary>
    private sealed class Reported(ReconciliationCheck check, ICollection<ReconciliationViolation> violations)
    {
        private long _broken;
        private int _listed;

        public void Add(long subject, string? detail)
        {
            if (detail is null)
            {
                return;
            }

            _broken++;
            if (_listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(check, subject, detail));
                _listed++;
            }
        }

        public void Close()
        {
            if (_broken > _listed)
            {
                violations.Add(new ReconciliationViolation(check, null, $"{_broken - _listed} more violations of {check} are not listed"));
            }
        }
    }

    private static NpgsqlParameter Rounds(long[] ids) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ids };

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Long Tu round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.longtu_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LongTuRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)LongTuRoundStatus.Settled}}, {{(short)LongTuRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Long Tu round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.counter, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.longtu_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LongTuRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.longtu_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.longtu_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)LongTuRoundStatus.Open}}, {{(short)LongTuRoundStatus.Closed}}, {{(short)LongTuRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways: the recent rounds' (RecentRounds).
    private static readonly string PositionsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT coalesce(p.round_id, s.round_id),
               format('Long Tu round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM (SELECT pos.round_id, pos.player_id, pos.stake
                  FROM recent
                  JOIN game.longtu_round_player AS pos ON pos.round_id = recent.id) AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM recent
                       JOIN game.longtu_bet AS bet ON bet.round_id = recent.id
                      GROUP BY bet.round_id, bet.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked, and credited what the round
    // stored for them — a settled round its return (every player of it has one), a refunded round the stake, a live round nothing yet. The
    // recent rounds' (RecentRounds).
    //
    // And the other way: every entry of a round's transaction made in the window is on the main account of one of its players, on its own
    // escrow or on the house's capital — the only accounts its bets, settlement and refund move (LongTuRoundStore). The first half reads the
    // players' main accounts alone: an entry paying someone with no position in the round, or any other account, or a transaction naming no
    // round, passes it. Listed by the transaction, under its round's reference.
    private static readonly string RoundPaidSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('Long Tu round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                              r.id, r.counter, r.status, count(*), min(p.player_id)) AS detail
                  FROM recent
                  JOIN game.longtu_round AS r ON r.id = recent.id
                  JOIN game.longtu_round_player AS p ON p.round_id = r.id
                  LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                                    sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                                    sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                               FROM recent AS w
                               JOIN ledger.transaction AS t
                                 ON t.reference_kind = {{LedgerReferenceKind.LongTuRound}} AND t.reference_id = w.id
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE a.kind = {{(short)AccountKind.PlayerMain}}
                              GROUP BY t.reference_id, a.owner_id) AS moved
                         ON moved.round_id = r.id AND moved.player_id = p.player_id
                 WHERE coalesce(moved.debited, 0) <> p.stake
                    OR (r.status = {{(short)LongTuRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
                    OR (r.status = {{(short)LongTuRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
                    OR (r.status NOT IN ({{(short)LongTuRoundStatus.Settled}}, {{(short)LongTuRoundStatus.Voided}})
                        AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
                 GROUP BY r.id
                UNION ALL
                SELECT t.reference_id,
                       format('Long Tu round %s%s: ledger transaction %s moves %s accounts that are none of its players'' main accounts, its escrow or the house''s capital, the first is account %s (kind %s, owner %s) by %s',
                              t.reference_id, CASE WHEN r.id IS NULL THEN ' (no such round)' ELSE '' END, t.id, count(*),
                              (array_agg(a.id ORDER BY a.id))[1], (array_agg(a.kind ORDER BY a.id))[1],
                              (array_agg(a.owner_id ORDER BY a.id))[1], (array_agg(e.amount ORDER BY a.id))[1])
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.longtu_round AS r ON r.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.LongTuRound}} AND t.created_at >= {{HouseFundWindowOpens}}
                   AND (r.id IS NULL
                        OR NOT (a.kind = {{(short)AccountKind.HouseCapital}}
                                OR (a.kind = {{(short)AccountKind.LongTuRoundEscrow}} AND a.owner_id = r.id)
                                OR (a.kind = {{(short)AccountKind.PlayerMain}}
                                    AND EXISTS (SELECT 1
                                                  FROM game.longtu_round_player AS p
                                                 WHERE p.round_id = r.id AND p.player_id = a.owner_id))))
                 GROUP BY t.reference_id, r.id, t.id) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // 🔴 A settled round of the deal (result_source 1) shows the cards its hash was made of: the string 15006 tells,
    // '#<counter>{<blue codes>|<red codes>}<key>', hashes to the md5 published by its 15005 (contract §7). Only a round marked as a lever's
    // (2 the admin's set result, 3 auto-lose) is skipped — by its mark, never by the cards it shows: a steered round without its mark is
    // reported. V940's ck_longtu_round_commitment holds the same on every write; this holds it on what is there, whatever wrote it. A
    // settled round's key and cards are public (its 15006 told them); the cards dealt at its open are not read here.
    private static readonly string CommitmentSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT r.id,
               format('Long Tu round %s (#%s) is marked as dealt, but the cards it shows ({%s|%s}) are not the ones its hash %s was made of: a lever chose them unmarked',
                      r.id, r.counter, game.longtu_cards_text(r.shown_blue), game.longtu_cards_text(r.shown_red), r.md5),
               count(*) OVER ()
          FROM recent
          JOIN game.longtu_round AS r ON r.id = recent.id
         WHERE r.status = {{(short)LongTuRoundStatus.Settled}}
           AND r.result_source = {{(short)ResultSource.Drawn}}
           AND r.md5 <> encode(sha256(convert_to('#' || r.counter::text || '{' || game.longtu_cards_text(r.shown_blue) || '|'
                                                 || game.longtu_cards_text(r.shown_red) || '}' || r.result_key, 'UTF8')), 'hex')
         ORDER BY r.id
         LIMIT $1
        """;

    // 🔴 Whatever chose a round, it shows eight cards of one deck, it KEEPS THE THREE A SIDE IT DEALT — those were face up on the players'
    // screens and the turns were priced off them, so a lever may swap the fourth alone (contract §8.3) — and the result it shows is the one
    // its cards give. V940's CHECKs hold the same on every write; this holds it on what is there.
    private static readonly string ShownCardsSql = $$"""
        WITH recent AS ({{RecentRounds}})
        SELECT r.id,
               format('Long Tu round %s (#%s, source %s) shows {%s|%s} for a deal of {%s|%s} and calls it %s',
                      r.id, r.counter, r.result_source,
                      game.longtu_cards_text(r.shown_blue), game.longtu_cards_text(r.shown_red),
                      game.longtu_cards_text(r.drawn_blue), game.longtu_cards_text(r.drawn_red), r.result),
               count(*) OVER ()
          FROM recent
          JOIN game.longtu_round AS r ON r.id = recent.id
         WHERE r.status = {{(short)LongTuRoundStatus.Settled}}
           AND (NOT game.longtu_deal_is(r.shown_blue, r.shown_red)
                OR r.shown_blue[1:3] <> r.drawn_blue[1:3]
                OR r.shown_red[1:3] <> r.drawn_red[1:3]
                OR r.result IS DISTINCT FROM game.longtu_outcome(r.shown_blue, r.shown_red))
         ORDER BY r.id
         LIMIT $1
        """;

    // No round is still live past its settlement time and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Long Tu round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.counter, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.longtu_round AS r
         WHERE r.status IN ({{(short)LongTuRoundStatus.Open}}, {{(short)LongTuRoundStatus.Closed}}, {{(short)LongTuRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

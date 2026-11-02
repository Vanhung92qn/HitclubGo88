using Games.Blackjack;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Blackjack;

namespace Platform.Infrastructure.Reconciliation;

// Blackjack (docs/THIET-KE-BLACKJACK.md §8): its rounds keep what stands in them in their own escrow (blackjack_round_escrow, owner = round id) and
// every ledger transaction of a round references it (BlackjackRound, round id) — several of them, money moves through the round. stake and returned on
// a player's row say everything it put in and everything it got back so far, whatever the phase; the hands and the pair bets say why.
public sealed partial class LedgerReconciler
{
    // A round settled or refunded has emptied its escrow.
    private static readonly string BlackjackEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Blackjack round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.blackjack_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BlackjackRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)BlackjackRoundStatus.Settled}}, {{(short)BlackjackRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds what still stands in it: before the deal every bet and pair bet; after it the hands and insurance of whoever is still in.
    private static readonly string BlackjackLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Blackjack round %s (#%s, status %s): its escrow holds %s, its rows say %s stands in it', r.id, r.gn, r.status, coalesce(a.balance, 0), s.total),
               count(*) OVER ()
          FROM game.blackjack_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BlackjackRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (
               SELECT coalesce(sum(
                        CASE WHEN p.exit <> 0 THEN 0
                             WHEN EXISTS (SELECT 1 FROM game.blackjack_hand AS any_hand WHERE any_hand.round_id = r.id)
                                  THEN (SELECT coalesce(sum(h.bet), 0) FROM game.blackjack_hand AS h WHERE h.round_id = r.id AND h.player_id = p.player_id) + p.insurance
                             ELSE p.bet + p.pair_staked END), 0) AS total
                 FROM game.blackjack_round_player AS p WHERE p.round_id = r.id) AS s
         WHERE r.status NOT IN ({{(short)BlackjackRoundStatus.Settled}}, {{(short)BlackjackRoundStatus.Voided}})
           AND coalesce(a.balance, 0) <> s.total
         ORDER BY r.id
         LIMIT $1
        """;

    // What the ledger took from and gave to each player's MAIN account in a round's transactions, against its row, both ways: a row without money, money without a row.
    private static readonly string BlackjackRoundMoneySql = $$"""
        SELECT coalesce(p.round_id, m.round_id),
               format('Blackjack round %s: %s players did not pay in and get back what their rows say, the first is player %s',
                      coalesce(p.round_id, m.round_id), count(*), min(coalesce(p.player_id, m.player_id))),
               count(*) OVER ()
          FROM game.blackjack_round_player AS p
          FULL JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            -sum(e.amount) FILTER (WHERE e.amount < 0) AS paid_in, sum(e.amount) FILTER (WHERE e.amount > 0) AS got_back
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.BlackjackRound}} AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS m
                 ON m.round_id = p.round_id AND m.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(m.paid_in, 0) OR coalesce(p.returned, 0) <> coalesce(m.got_back, 0)
         GROUP BY coalesce(p.round_id, m.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // A settled round's rows add up by the rules image: a hand's result pays its table — lost nothing, pushed the bet, won double, a blackjack 3:2 rounded down — and
    // a player's returned is its hands' and its pair bets', and its insurance's 2:1 under a dealer's blackjack; one that left the round half its bet, or twice it.
    private static readonly string BlackjackRoundPaidSql = $$"""
        SELECT r.id,
               format('Blackjack round %s (#%s): %s players were not paid by the rules, the first is player %s', r.id, r.gn, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.blackjack_round AS r
          JOIN game.blackjack_round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (
               SELECT coalesce(sum(h.returned), 0) AS returned,
                      coalesce(sum(h.bet), 0) AS bet,
                      bool_or(h.result IS NULL OR h.returned <> CASE h.result
                                  WHEN {{(int)HandResult.Lost}} THEN 0
                                  WHEN {{(int)HandResult.Pushed}} THEN h.bet
                                  WHEN {{(int)HandResult.Won}} THEN h.bet * 2
                                  WHEN {{(int)HandResult.Blackjack}} THEN h.bet + h.bet * 3 / 2 END) AS wrong
                 FROM game.blackjack_hand AS h WHERE h.round_id = r.id AND h.player_id = p.player_id) AS hands
         CROSS JOIN LATERAL (SELECT coalesce(sum(b.returned), 0) AS returned FROM game.blackjack_pair_bet AS b WHERE b.round_id = r.id AND b.bettor_id = p.player_id) AS pairs
         CROSS JOIN LATERAL (
               SELECT cardinality(r.dealer_cards) = 2
                      AND ((r.dealer_cards[1] < 4 AND r.dealer_cards[2] >= {{Card.FirstTenValued}}) OR (r.dealer_cards[2] < 4 AND r.dealer_cards[1] >= {{Card.FirstTenValued}})) AS blackjack) AS dealer
         WHERE r.status = {{(short)BlackjackRoundStatus.Settled}} AND cardinality(r.dealer_cards) > 0
           AND CASE p.exit
                    WHEN {{(int)SeatExit.Surrendered}} THEN p.returned <> p.bet / 2 + pairs.returned
                    WHEN {{(int)SeatExit.EvenMoney}} THEN p.returned <> p.bet * 2 + pairs.returned
                    ELSE hands.wrong IS NOT FALSE
                         OR p.returned <> hands.returned + pairs.returned + CASE WHEN dealer.blackjack THEN p.insurance * 3 ELSE 0 END
                         OR p.stake <> hands.bet + p.insurance + p.pair_staked
               END
         GROUP BY r.id, r.gn
         ORDER BY r.id
         LIMIT $1
        """;

    // A round still live past its clock and the grace: nobody drives it (the driver gives one up after ten minutes). now(): the snapshot's own time.
    private static readonly string BlackjackScheduleSql = $$"""
        SELECT r.id,
               format('Blackjack round %s (#%s) is still live (status %s) %s after its phase was due to end: the room stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.phase_ends_at)),
               count(*) OVER ()
          FROM game.blackjack_round AS r
         WHERE r.status NOT IN ({{(short)BlackjackRoundStatus.Settled}}, {{(short)BlackjackRoundStatus.Voided}})
           AND now() > r.phase_ends_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}

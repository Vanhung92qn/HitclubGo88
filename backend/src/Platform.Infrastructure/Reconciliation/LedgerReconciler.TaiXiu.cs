using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Tài Xỉu's rounds, driven by a lease (game.round): their money, their schedule, and their jackpot's shares — three sets, each run
// where its checks ran before they became sets: the house-banked games' set between the first two; the switches', the card tables'
// and five games' between the last two. Gathering them by family is step C's (docs/KE-HOACH-TAI-CAU-TRUC.md).
public sealed class TaiXiuRoundsReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "TaiXiuRounds";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.GameRound], [AccountKind.RoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.EndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.LiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RoundOutcomeReturnsItsStakes, RoundOutcomeSql),
        new SqlCheck(ReconciliationCheck.RoundRakeIsBooked, RoundRakeSql),
        new SqlCheck(ReconciliationCheck.RoundOutcomeFollowsItsDice, RoundDiceSql),
        new SqlCheck(ReconciliationCheck.RoundMatchedIsEachSidesStake, RoundMatchedSql),
        new SqlCheck(ReconciliationCheck.RoundPositionsEqualTheirBets, RoundPositionsSql),
        new SqlCheck(ReconciliationCheck.RoundPaidEachPlayerItsOutcome, RoundPaidSql),
    ];

    // Game rounds (docs/THIET-KE-P5.md §4.13): each round's escrow is the account (round_escrow, owner = round id), and every
    // ledger transaction of a round references it (GameRound, round id). A house-banked game's rounds (V581, Tài Xỉu MD5) are not
    // balanced: the checks of a live escrow, an outcome, its dice and its matched amount pass them by (HouseBanked), and
    // LedgerReconciler.HouseFund.cs holds them to theirs.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s) has ended, but its escrow holds %s', r.id, r.sid, r.status, a.balance),
               count(*) OVER ()
          FROM game.round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN (3, 4) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): its escrow holds %s, its bets sum to %s',
                      r.id, r.sid, r.status, coalesce(a.balance, 0), b.total),
               count(*) OVER ()
          FROM game.round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RoundEscrow}} AND a.owner_id = r.id
          CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.bet AS bet WHERE bet.round_id = r.id) AS b
         WHERE r.status IN (1, 2, 5) AND coalesce(a.balance, 0) <> b.total AND NOT {{HouseBanked}}
         ORDER BY r.id
         LIMIT $1
        """;

    // A position without its outcome is counted on its own: a sum skips NULLs (and is NULL over nothing else, which no
    // comparison finds), and a loser's missing outcome — three zeros — would not change the sum at all.
    private const string RoundOutcomeSql = $$"""
        SELECT p.round_id,
               format('round %s: stakes sum to %s, but refunds + payouts + rake to %s; %s of its %s positions have no outcome',
                      p.round_id, sum(p.stake), coalesce(sum(p.refund + p.payout + p.rake), 0),
                      count(*) FILTER (WHERE p.refund IS NULL), count(*)),
               count(*) OVER ()
          FROM game.round_player AS p
          JOIN game.round AS r ON r.id = p.round_id
         WHERE r.status IN (2, 3) AND NOT {{HouseBanked}}
         GROUP BY p.round_id
        HAVING bool_or(p.refund IS NULL) OR sum(p.stake) <> sum(p.refund + p.payout + p.rake)
         ORDER BY p.round_id
         LIMIT $1
        """;

    private static readonly string RoundRakeSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): its positions stored a rake of %s, the house rake booked for it %s',
                      r.id, r.sid, r.status, coalesce(k.rake, 0), coalesce(x.booked, 0)),
               count(*) OVER ()
          FROM game.round AS r
          LEFT JOIN (SELECT p.round_id, sum(p.rake) AS rake FROM game.round_player AS p GROUP BY p.round_id) AS k
                 ON k.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, sum(e.amount) AS booked
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{(short)LedgerReferenceKind.GameRound}} AND a.kind = {{(short)AccountKind.HouseRake}}
                      GROUP BY t.reference_id) AS x
                 ON x.round_id = r.id
         WHERE coalesce(x.booked, 0) <> CASE WHEN r.status = 3 THEN coalesce(k.rake, 0) ELSE 0 END
         ORDER BY r.id
         LIMIT $1
        """;

    // The checks above compare a round's totals; the four below look at one player or one side (review P5.6 round 1, M-3):
    // the right totals paid to the wrong player, or stored against the dice, must not reconcile clean.
    //
    // Each stored outcome against the rules that produced it, recomputed from the round's own dice and rake — the
    // independent witness of Games.TaiXiu, not a call into it. Tài wins a total above 10, Xỉu the rest (Dice.cs:27). A
    // position on the winning side, with m = stake − refund matched, is charged rake = ⌊m × rake_bp / 10,000⌋ and paid
    // 2m − rake (RoundRules.cs:146-150, 167-168); one on the losing side is paid nothing and charged nothing
    // (RoundRules.cs:144-145). numeric, because m × rake_bp can pass bigint. A position WITHOUT an outcome is not judged
    // here — a comparison with NULL is not true — nor by the next three checks: RoundOutcomeSql reports it.
    private static readonly string RoundDiceSql = $$"""
        SELECT r.id,
               format('round %s (session %s, dice %s-%s-%s, rake %s bp): %s positions do not hold the outcome these dice give, the first is player %s',
                      r.id, r.sid, r.die1, r.die2, r.die3, r.rake_bp, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.round AS r
          JOIN game.round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (SELECT p.side = CASE WHEN r.die1 + r.die2 + r.die3 > 10 THEN {{(byte)Side.Tai}} ELSE {{(byte)Side.Xiu}} END AS won,
                                    div((p.stake - p.refund)::numeric * r.rake_bp, {{BasisPoints.Whole}}) AS rake) AS due
         WHERE r.status IN (2, 3) AND NOT {{HouseBanked}}
           AND (p.rake <> CASE WHEN due.won THEN due.rake ELSE 0 END
                OR p.payout <> CASE WHEN due.won THEN 2 * (p.stake - p.refund) - due.rake ELSE 0 END)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // Balancing leaves both sides the same total, the round's `matched` (RoundRules.cs:116-134): each side's stakes less
    // its refunds. A side nobody bet on holds 0.
    private static readonly string RoundMatchedSql = $$"""
        SELECT r.id,
               format('round %s (session %s): matched is %s, but after balancing Tài holds %s and Xỉu %s',
                      r.id, r.sid, r.matched, s.tai, s.xiu),
               count(*) OVER ()
          FROM game.round AS r
         CROSS JOIN LATERAL (SELECT coalesce(sum(p.stake - p.refund) FILTER (WHERE p.side = {{(byte)Side.Tai}}), 0) AS tai,
                                    coalesce(sum(p.stake - p.refund) FILTER (WHERE p.side = {{(byte)Side.Xiu}}), 0) AS xiu,
                                    coalesce(bool_or(p.refund IS NULL), false) AS unresolved
                               FROM game.round_player AS p
                              WHERE p.round_id = r.id) AS s
         WHERE r.status IN (2, 3) AND NOT s.unresolved AND (s.tai <> r.matched OR s.xiu <> r.matched) AND NOT {{HouseBanked}}
         ORDER BY r.id
         LIMIT $1
        """;

    // A position is the sum of its bets, in every round status: its stake always, its refund once both are stored. And
    // once the round has dice EVERY bet has its refund: one without is counted on its own (review P5.6 round 2, M2-5) — a
    // sum skips NULLs, and is NULL over nothing else, which no comparison finds: neither every refund missing nor one
    // missing beside others that still add up showed in the comparison of the sums.
    private const string RoundPositionsSql = """
        SELECT p.round_id,
               format('round %s: %s positions are not the sum of their bets, the first is player %s; %s of them hold a bet without its refund though the round has dice',
                      p.round_id, count(*), min(p.player_id), count(*) FILTER (WHERE r.status IN (2, 3) AND b.unresolved)),
               count(*) OVER ()
          FROM game.round_player AS p
          JOIN game.round AS r ON r.id = p.round_id
          LEFT JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount, sum(bet.refund) AS refund,
                            bool_or(bet.refund IS NULL) AS unresolved
                       FROM game.bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE p.stake <> coalesce(b.amount, 0) OR p.refund <> b.refund OR (r.status IN (2, 3) AND b.unresolved)
         GROUP BY p.round_id
         ORDER BY p.round_id
         LIMIT $1
        """;

    // What the round's settlement or void credited to each player's MAIN account (an owner id means a player only there:
    // an escrow's owner is a round), against that player's position. Both kinds together: a round has one of them, and
    // one that was paid AND refunded is found by the same comparison. A loser is credited nothing, and has no entry: a
    // zero credit is not posted (PostingRules.Normalize).
    //
    // The paid side starts from the rounds' own settle and void transactions: one pass over ledger.transaction, each one's
    // entries by uq_entry_transaction_account. The "+ 0" in its WHERE is what makes it start there — a fence for the
    // planner (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13.1). Without it the planner misjudged both sides: reference kind 2 also
    // holds every round's bets (~42 a round on production), and multiplying the two filters as if they were unrelated it
    // took the 39,948 settlements for 238,706; it took a player main's entries for some 600, where the crowd's bets alone
    // are thousands. So it started from the 468 player mains — every entry of every game on them, a transaction_pkey probe
    // each: 8.5 s and 13.8 million buffers a run on production (2026-11-26), and growing with every entry on the mains.
    // Given an expression, it has neither ix_transaction_reference (about 1.7 million rows under kind 2, nearly all bets)
    // nor statistics for the settlements: it takes them for few and starts from them — 0.4 s and 275 thousand buffers. It
    // still reads every transaction once: a pass that grows with the ledger, not with the entries on the mains. The rows
    // are the same either way. RoundPaidCheckTests holds the fence: without it, its plan test turns red.
    internal static readonly string RoundPaidSql = $$"""
        SELECT r.id,
               format('round %s (session %s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.sid, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.round AS r
          JOIN game.round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      -- "+ 0" is a fence for the planner, not a slip (the comment above): written "= 2", this check reads
                      -- every entry of every player main again — 8.5 s and 13.8 million buffers a run on production.
                      WHERE t.reference_kind + 0 = {{(short)LedgerReferenceKind.GameRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = 3 AND coalesce(paid.amount, 0) <> p.refund + p.payout)
            OR (r.status = 4 AND coalesce(paid.amount, 0) <> p.stake)
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;
}

/// <summary>Tài Xỉu's schedule: a live round past its paying time, and a game whose host holds the lease but opens no round.</summary>
public sealed class TaiXiuScheduleReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "TaiXiuSchedule";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = ReconciliationClaims.None;

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.GameKeepsItsSchedule, GameScheduleSql),
        new SqlCheck(ReconciliationCheck.GameKeepsItsSchedule, GameIdleSql),
    ];

    // now(): the snapshot's own time — every check of a run sees the database as of one instant.
    private static readonly string GameScheduleSql = $$"""
        SELECT r.id,
               format('round %s (session %s) is still live (status %s) %s after it closed: the game stands still',
                      r.id, r.sid, r.status, date_trunc('second', now() - r.closes_at)),
               count(*) OVER ()
          FROM game.round AS r
         WHERE r.status IN (1, 2, 5) AND now() > r.closes_at + (r.pay_ms + {{ScheduleGraceMilliseconds}}) * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    // The same schedule, between two rounds (review P5.6 round 1, M-6): the game's NEWEST round ended — settled or
    // refunded; a live one has neither stamp, and no comparison with NULL is true — its paying time and the grace have
    // passed, and no round opened, while a host holds the lease (it is renewed every few seconds by a host that drives;
    // a game stopped on purpose lets it lapse, and is not reported) — and has held it for the grace: a host that only
    // just took the lease, after a stop longer than all of the above, has not had its turn to open a round yet (review
    // P5.6 round 2, M2-S3). acquired_at moves only when the lease changes hands or its host restarts. A holder that
    // asks again for a lease the row still gives it keeps the stamp, expired or not (review P5.6 rounds 4 and 5, D4-1
    // and D5-3: an acquisition applied whose answer it never had): the grace then counts from that FIRST acquisition.
    // How long before its driver knew it held the lease is NOT bounded: one unheard ask is a second or two, but a
    // chain of them (each applied, none heard: COMMITs that take longer than the statement's two seconds for a
    // while) or an outage keeps the first stamp for as long as it lasts. What follows is right, not wrong: once the
    // driver has the lease at last and the grace is long spent, a game that stands still IS reported — and, as (b)
    // below, a run that falls in the instant before its first opening reports it once too many.
    // Two things this anchor does not see, both accepted (review P5.6 round 3, D3-5):
    // (a) A host that dies within the grace of every start, before it opens a round, stamps the lease anew each time it
    //     takes its own lease back (the acquisition's same-host arm): never reported here — nor by the check above, no
    //     round being live. What tells of it is outside reconciliation: the container's restart count, and the lease's
    //     epoch climbing by one a start (the driver's "drives the rounds now (lease epoch N)" line).
    // (b) A lease that lapsed and was RENEWED back to life keeps its stamp — a renewal never moves it: after an outage
    //     longer than the paying time and the grace, a run that falls between the first answered renewal and the opening
    //     that follows it (a recheck, a read, an insert: about 0.2 s) reports the game as standing still, once.
    // And only a game whose SWITCH is open, and has been for the grace (docs/THIET-KE-P5.md §4.14): a game an operator
    // closed opens no round, by the database's own rule — that is not a game standing still; opened again, its driver
    // has its round within a second, and is given the grace like a host that just took the lease. A game without a
    // switch row is not reported here either: its driver says so, at Error, every time it starts. The check above
    // needs none of this: a LIVE round is played to its end whatever the switch says.
    private static readonly string GameIdleSql = $$"""
        SELECT r.id,
               format('no round is live: round %s (session %s) ended %s ago and none has opened since, though a host holds the lease: the game stands still',
                      r.id, r.sid, date_trunc('second', now() - r.ended_at)),
               count(*) OVER ()
          FROM game.lease AS l
         CROSS JOIN LATERAL (SELECT n.id, n.sid, n.pay_ms, coalesce(n.settled_at, n.voided_at) AS ended_at
                               FROM game.round AS n
                              WHERE n.game_id = l.game_id
                              ORDER BY n.sid DESC
                              LIMIT 1) AS r
         WHERE l.expires_at > now()
           AND now() > l.acquired_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
           AND now() > r.ended_at + (r.pay_ms + {{ScheduleGraceMilliseconds}}) * interval '1 millisecond'
           AND EXISTS (SELECT 1
                         FROM game.game_switch AS sw
                        WHERE sw.game_id = l.game_id AND sw.open
                          AND now() > sw.changed_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond')
         ORDER BY r.id
         LIMIT $1
        """;
}

/// <summary>
/// Tài Xỉu's jackpot: every real player on the popped side has its share (the pops' money is <see cref="JackpotReconciliation"/>'s), and a
/// pop by the game's rule is what its round's result says — and, a notice, a round whose result the rule pops that has no pop.
/// </summary>
public sealed class TaiXiuJackpotReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <summary>The notice of a settled round the game's rule pops with no pop of it (<see cref="CollectRuleRoundsWithoutPopAsync"/>).</summary>
    public const string RuleRoundWithoutPop = "TaiXiuRuleRoundWithoutPop";

    /// <inheritdoc/>
    public string Name => "TaiXiuJackpot";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = ReconciliationClaims.None;

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.TaiXiuPopSharedEveryRealPlayerOnItsSide, TaiXiuPopWalletsSql),
        new CollectedCheck(
            ReconciliationCheck.TaiXiuRulePopMatchesItsRound,
            (run, cancellationToken) => CollectRulePopsAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new CollectedNotice(
            RuleRoundWithoutPop,
            (run, cancellationToken) => CollectRuleRoundsWithoutPopAsync(run.Connection, run.Transaction, run.Notices, cancellationToken)),
    ];

    private const short GameId = TaiXiuClassicGame.GameId;

    /// <summary>
    /// <see cref="ReconciliationCheck.TaiXiuRulePopMatchesItsRound"/>: every pop by the game's rule (origin 2, V772) decided within the window
    /// (<see cref="HouseFundWindowOpens"/>) — a round's bets and dice do not change once it closed, so one look is enough — is game 100's,
    /// and its round's dice with the bets its session detail lists on each side, counted as the close counts them
    /// (<see cref="CrowdDisplay.RowsOnEachSide"/>), pop its side by <see cref="TaiXiuClassicJackpotRule.GateByRule"/>. A round whose bets
    /// are gone (compacted) is passed by, as the other Tài Xỉu checks pass it by. Xóc Đĩa 2009's pops by its rule (V803, the CHECK V774
    /// widened) are not read here: its own check holds them to their round's cells (<see cref="ReconciliationCheck.XocDiaSlotShowsItsPop"/>).
    /// </summary>
    /// <returns>The pops it read: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectRulePopsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var pops = new List<(long Id, short Game, long RoundId, short Gate, short[]? Dice)>();
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT p.id, p.game_id, p.round_id, p.gate,
                   CASE WHEN r.die1 IS NULL THEN NULL ELSE ARRAY[r.die1, r.die2, r.die3] END
              FROM game.jackpot_pop AS p
              LEFT JOIN game.round AS r ON r.id = p.round_id AND r.game_id = p.game_id
             WHERE p.origin = {(short)JackpotPopOrigin.Rule} AND p.decided_at >= {HouseFundWindowOpens}
               AND p.game_id <> {XocDiaSevenGatesJackpotRoom.GameId}
               AND (p.game_id <> {GameId} OR EXISTS (SELECT 1 FROM game.bet AS kept WHERE kept.round_id = p.round_id))
             ORDER BY p.id
            """,
            connection,
            transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pops.Add((reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetInt16(3), reader.IsDBNull(4) ? null : reader.GetFieldValue<short[]>(4)));
            }
        }

        var (bets, chunks, unread) = await ReadAsShownAsync(
                connection, transaction, [.. pops.Where(pop => pop.Game == GameId).Select(pop => pop.RoundId).Distinct()], cancellationToken)
            .ConfigureAwait(false);

        long broken = 0;
        var listed = 0;
        foreach (var pop in pops)
        {
            var detail = Detail(pop);
            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop.Id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.TaiXiuRulePopMatchesItsRound,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.TaiXiuRulePopMatchesItsRound} are not listed"));
        }

        return pops.Count;

        string? Detail((long Id, short Game, long RoundId, short Gate, short[]? Dice) pop)
        {
            var what = string.Create(CultureInfo.InvariantCulture, $"Jackpot pop {pop.Id} by the game's rule (game {pop.Game}, round {pop.RoundId}, side {pop.Gate})");
            if (pop.Game != GameId)
            {
                return $"{what}: no rule pops this game's jackpot";
            }

            if (pop.Dice is not [var first, var second, var third])
            {
                return $"{what}: its round has no dice";
            }

            if (unread.TryGetValue(pop.RoundId, out var why))
            {
                return $"{what}: its round cannot be counted, {why}";
            }

            int tai;
            int xiu;
            try
            {
                (tai, xiu) = CrowdDisplay.RowsOnEachSide(pop.RoundId, bets[pop.RoundId], chunks[pop.RoundId]);
            }
            catch (Exception unreadable) when (unreadable is CrowdDisplayException or ArgumentException)
            {
                return $"{what}: its round cannot be counted as its session detail shows it: {unreadable.Message}";
            }

            var gate = TaiXiuClassicJackpotRule.GateByRule(new Dice(first, second, third), tai, xiu);
            return gate == pop.Gate
                ? null
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{what}: its round's dice {first}-{second}-{third} with {tai} bet(s) on Tài and {xiu} on Xỉu pop {(gate is { } side ? $"side {side}" : "nothing")}");
        }
    }

    /// <summary>
    /// The bets and crowd chunks of <paramref name="rounds"/> as their session detail reads them (TaiXiuRoundStore.ReadSessionDetailAsync)
    /// — what <see cref="CrowdDisplay.RowsOnEachSide"/> counts —, and why a round cannot be counted: a bet with no refund written.
    /// </summary>
    private static async Task<(Dictionary<long, List<ReadBet>> Bets, Dictionary<long, Dictionary<Guid, StoredChunk>> Chunks, Dictionary<long, string> Unread)> ReadAsShownAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long[] rounds, CancellationToken cancellationToken)
    {
        var bets = rounds.ToDictionary(round => round, _ => new List<ReadBet>());
        var chunks = rounds.ToDictionary(round => round, _ => new Dictionary<Guid, StoredChunk>());
        var unread = new Dictionary<long, string>();
        if (rounds.Length == 0)
        {
            return (bets, chunks, unread);
        }

        // Each bet as the session detail reads it (TaiXiuRoundStore.ReadSessionDetailAsync), and each chunk as it shows it.
        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.id, b.side, p.display_name, b.amount, b.refund, b.placed_at, b.request_id, p.kind = 3
              FROM game.bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = ANY ($1)
             ORDER BY b.round_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var round = reader.GetInt64(0);
                if (reader.IsDBNull(5))
                {
                    unread.TryAdd(round, string.Create(CultureInfo.InvariantCulture, $"its bet {reader.GetInt64(1)} has no refund written"));
                    continue;
                }

                bets[round].Add(new ReadBet(
                    (Side)reader.GetInt16(2),
                    reader.GetString(3),
                    reader.GetInt64(4),
                    reader.GetInt64(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    reader.GetGuid(7),
                    reader.GetBoolean(8)));
            }
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT c.round_id, c.request_id,
                   ARRAY(SELECT p.display_name
                           FROM unnest(c.identity_ids) WITH ORDINALITY AS u (id, n)
                           JOIN identity.player AS p ON p.id = u.id
                          ORDER BY u.n),
                   c.amounts
              FROM game.crowd_chunk AS c
             WHERE c.round_id = ANY ($1)
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                chunks[reader.GetInt64(0)][reader.GetGuid(1)] = new StoredChunk(reader.GetFieldValue<string[]>(2), reader.GetFieldValue<long[]>(3));
            }
        }

        return (bets, chunks, unread);
    }

    /// <summary>
    /// <see cref="RuleRoundWithoutPop"/>, a notice (Phiếu B M3-a): every round of game 100 settled within the window
    /// (<see cref="HouseFundWindowOpens"/>) whose dice, with the bets its session detail lists on each side (<see cref="CrowdDisplay.RowsOnEachSide"/>),
    /// pop a side by <see cref="TaiXiuClassicJackpotRule.GateByRule"/> — the rule pops a triple alone — where something was matched has a
    /// pop: the close pops it so when no ask popped it first (JackpotStore.CloseRoundWithinAsync). None is told: the close's jackpot step
    /// was refused (its savepoint rolled back, the JackpotRefused log line), or the jackpot was off when the round closed — the pool keeps
    /// no round's step but the last one's (game.jackpot_pool.last_round_id), so a round closed while it was off is told too once a later
    /// round ran the step. A notice, never a violation: the round's money is whole either way. Only a round the pool's steps have reached
    /// is read, and while it has its bets. The subject is the round; every detail starts with the label, for a log to be searched by it.
    /// </summary>
    /// <returns>The rounds it read: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectRuleRoundsWithoutPopAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationNotice> notices,
        CancellationToken cancellationToken)
    {
        var rounds = new List<(long Id, long Sid, short[] Faces)>();
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.sid, ARRAY[r.die1, r.die2, r.die3]
              FROM game.round AS r
              JOIN game.jackpot_pool AS j ON j.game_id = r.game_id AND j.last_round_id >= r.id
             WHERE r.game_id = {GameId} AND r.status = 3 AND r.settled_at >= {HouseFundWindowOpens}
               AND r.die1 = r.die2 AND r.die2 = r.die3
               AND NOT EXISTS (SELECT 1 FROM game.jackpot_pop AS p
                                WHERE p.game_id = r.game_id AND p.round_id = r.id AND p.status = {(short)JackpotPopStatus.Popped})
               AND EXISTS (SELECT 1 FROM game.bet AS kept WHERE kept.round_id = r.id)
             ORDER BY r.id
            """,
            connection,
            transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetFieldValue<short[]>(2)));
            }
        }

        var (bets, chunks, unread) = await ReadAsShownAsync(connection, transaction, [.. rounds.Select(round => round.Id)], cancellationToken)
            .ConfigureAwait(false);

        long told = 0;
        var listed = 0;
        foreach (var round in rounds)
        {
            var detail = Detail(round);
            if (detail is null)
            {
                continue;
            }

            told++;
            if (listed < MaxListedPerCheck)
            {
                notices.Add(new ReconciliationNotice(round.Id, $"{RuleRoundWithoutPop}: {detail}"));
                listed++;
            }
        }

        if (told > listed)
        {
            notices.Add(new ReconciliationNotice(null, string.Create(CultureInfo.InvariantCulture, $"{RuleRoundWithoutPop}: {told - listed} more rounds are not listed")));
        }

        return rounds.Count;

        string? Detail((long Id, long Sid, short[] Faces) round)
        {
            var what = string.Create(CultureInfo.InvariantCulture, $"Tài Xỉu round {round.Id} (#{round.Sid}) settled on {string.Join('-', round.Faces)}");
            if (unread.TryGetValue(round.Id, out var why))
            {
                return $"{what} cannot be counted as its session detail shows it, {why}: whether the game's rule pops it is not known, and it has no pop";
            }

            int tai;
            int xiu;
            try
            {
                (tai, xiu) = CrowdDisplay.RowsOnEachSide(round.Id, bets[round.Id], chunks[round.Id]);
            }
            catch (Exception unreadable) when (unreadable is CrowdDisplayException or ArgumentException)
            {
                return $"{what} cannot be counted as its session detail shows it ({unreadable.Message}): whether the game's rule pops it is not known, and it has no pop";
            }

            if (TaiXiuClassicJackpotRule.GateByRule(new Dice(round.Faces[0], round.Faces[1], round.Faces[2]), tai, xiu) is not { } gate)
            {
                return null;
            }

            var matched = bets[round.Id].Where(bet => (int)bet.Side == gate).Sum(bet => bet.Amount - bet.Refund);
            return matched <= 0
                ? null
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{what} with {tai} bet(s) on Tài and {xiu} on Xỉu, {matched} matched on side {gate}: the game's rule pops side {gate}, but the round has no pop — its close's jackpot step was refused (JackpotRefused), or the jackpot was off when it closed");
        }
    }

    // A popped Tài Xỉu jackpot (docs/THIET-KE-HU.md §13.8) against its round's bets on the popped side, player by player, both
    // ways: every real player (identity.player.kind = 1 — the close's own predicate) whose bets there matched something has a real
    // player's share of exactly what they matched; no share marked a wallet is anyone else's (a bot, the crowd, a kind added later:
    // none is ever paid); and no real player is shown as a name, never paid. Read only while the round still has its bets (a
    // compacted round's are gone).
    private const string TaiXiuPopWalletsSql = """
        SELECT p.id,
               format('Tai Xiu jackpot pop %s (round %s, side %s): player %s (kind %s) matched %s on the side, its real player''s share holds a stake of %s%s',
                      p.id, p.round_id, p.gate, d.player_id, k.kind, coalesce(d.matched, 0), coalesce(d.stake, 0),
                      CASE WHEN d.named THEN ', and it is shown as a name that is never paid' ELSE '' END),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.matched, s.stake, coalesce(s.named, false) AS named
                 FROM (SELECT bet.player_id, sum(bet.amount - bet.refund) AS matched
                         FROM game.bet AS bet
                         JOIN identity.player AS real ON real.id = bet.player_id AND real.kind = 1
                        WHERE bet.round_id = p.round_id AND bet.side = p.gate
                        GROUP BY bet.player_id
                       HAVING sum(bet.amount - bet.refund) > 0) AS b
                 FULL JOIN (SELECT x.player_id,
                                   sum(x.stake) FILTER (WHERE x.wallet) AS stake,
                                   bool_or(NOT x.wallet AND who.kind = 1) AS named
                              FROM game.jackpot_share AS x
                              JOIN identity.player AS who ON who.id = x.player_id
                             WHERE x.pop_id = p.id
                             GROUP BY x.player_id) AS s ON s.player_id = b.player_id) AS d
          JOIN identity.player AS k ON k.id = d.player_id
         WHERE p.game_id = 100 AND p.status = 2
           AND (coalesce(d.matched, 0) <> coalesce(d.stake, 0) OR d.named)
           AND EXISTS (SELECT 1 FROM game.bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id, d.player_id
         LIMIT $1
        """;
}

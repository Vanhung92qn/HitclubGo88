using System.Globalization;
using Games.LoDe;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LoDe;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Lô Đề (docs/THIET-KE-LO-DE.md §10): a draw keeps its money in its own escrow (lo_de_draw_escrow, owner = draw id) and
// every ledger transaction of a draw references it (LoDeDraw, draw id) — none of the other games' checks sees them. Each
// check reads game.lode_* against the ledger's own entries in the same snapshot as the others: a sale, a settlement or a void
// commits its rows and its entries together. Each names the draw that breaks it.
public sealed class LoDeReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "LoDe";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.LoDeDraw], [AccountKind.LoDeDrawEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.LoDeEndedDrawEscrowIsEmpty, LoDeEndedDrawEscrowSql),
        new SqlCheck(ReconciliationCheck.LoDeLiveDrawEscrowHoldsItsTickets, LoDeLiveDrawEscrowSql),
        new SqlCheck(ReconciliationCheck.LoDeDrawPaidEachBuyerItsReturn, LoDeDrawPaidSql),
        new SqlCheck(ReconciliationCheck.LoDeGameKeepsItsSchedule, LoDeScheduleSql),
        new SqlCheck(ReconciliationCheck.LoDeHouseTookWhatTheDrawLeft, LoDeHouseSql),
        new CollectedCheck(
            ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays,
            (run, cancellationToken) => CollectLoDeResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    // A draw settled or refunded has emptied its escrow.
    private static readonly string LoDeEndedDrawEscrowSql = $$"""
        SELECT d.id,
               format('Lô Đề draw %s (game %s, %s %s, status %s) has ended, but its escrow holds %s',
                      d.id, d.game_id, d.stream, d.draw_key, d.status, a.balance),
               count(*) OVER ()
          FROM game.lode_draw AS d
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LoDeDrawEscrow}} AND a.owner_id = d.id
         WHERE d.status IN ({{(short)LoDeDrawStatus.Settled}}, {{(short)LoDeDrawStatus.Voided}}) AND a.balance <> 0
         ORDER BY d.id
         LIMIT $1
        """;

    // A live draw's escrow holds exactly what its tickets cost: the two records of its sales. A scheduled draw (Siêu Tốc MD5's, V680)
    // is live: a ticket bought ahead of its opening is in its escrow.
    internal static readonly string LoDeLiveDrawEscrowSql = $$"""
        SELECT d.id,
               format('Lô Đề draw %s (game %s, %s %s, status %s): its escrow holds %s, its tickets cost %s',
                      d.id, d.game_id, d.stream, d.draw_key, d.status, coalesce(a.balance, 0), t.total),
               count(*) OVER ()
          FROM game.lode_draw AS d
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.LoDeDrawEscrow}} AND a.owner_id = d.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(ticket.cost), 0) AS total FROM game.lode_ticket AS ticket WHERE ticket.draw_id = d.id) AS t
         WHERE d.status IN ({{(short)LoDeDrawStatus.Scheduled}}, {{(short)LoDeDrawStatus.Open}}, {{(short)LoDeDrawStatus.Closed}})
           AND coalesce(a.balance, 0) <> t.total
         ORDER BY d.id
         LIMIT $1
        """;

    // What a draw's settlement or void credited to each buyer's MAIN account, against its tickets: a settled draw credits each
    // buyer the returns its tickets store (and every ticket of it has one), a refunded draw each buyer its tickets' cost; a
    // live draw has no result stored and credited nothing. A loser is credited nothing, and has no entry.
    internal static readonly string LoDeDrawPaidSql = $$"""
        SELECT d.id,
               format('Lô Đề draw %s (game %s, %s %s, status %s): %s buyers were not paid what their tickets say, the first is player %s',
                      d.id, d.game_id, d.stream, d.draw_key, d.status, count(*), min(b.player_id)),
               count(*) OVER ()
          FROM game.lode_draw AS d
          JOIN (SELECT ticket.draw_id, ticket.player_id, sum(ticket.cost) AS cost, sum(ticket.returned) AS returned,
                       count(*) FILTER (WHERE ticket.returned IS NULL) AS unsettled, count(*) AS tickets
                  FROM game.lode_ticket AS ticket
                 GROUP BY ticket.draw_id, ticket.player_id) AS b ON b.draw_id = d.id
          LEFT JOIN (SELECT t.reference_id AS draw_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.LoDeDraw}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.draw_id = d.id AND paid.player_id = b.player_id
         WHERE (d.status = {{(short)LoDeDrawStatus.Settled}} AND (b.unsettled > 0 OR coalesce(paid.amount, 0) <> b.returned))
            OR (d.status = {{(short)LoDeDrawStatus.Voided}} AND (b.unsettled <> b.tickets OR coalesce(paid.amount, 0) <> b.cost))
            OR (d.status IN ({{(short)LoDeDrawStatus.Scheduled}}, {{(short)LoDeDrawStatus.Open}}, {{(short)LoDeDrawStatus.Closed}})
                AND (b.unsettled <> b.tickets OR coalesce(paid.amount, 0) <> 0))
         GROUP BY d.id
         ORDER BY d.id
         LIMIT $1
        """;

    // A draw still live past its settlement time and the grace: its tickets' money sits in its escrow. Lô Đề Nhanh's are due at
    // the end of their reveal; Lô Đề's wait for the state's results, and are voided once 24 hours pass without two sources
    // agreeing on them (§5.2) — one still live after that, and the grace, was forgotten. Siêu Tốc MD5's scheduled draw (V680) is live
    // too: it is opened at its open, or voided at its close when it was not (LoDeMd5Driver) — one still scheduled past that, and the
    // grace, was forgotten with its tickets' money. now(): the snapshot's own time.
    internal static readonly string LoDeScheduleSql = $$"""
        SELECT d.id,
               format('Lô Đề draw %s (game %s, %s %s) is still live (status %s) %s after it was due: its tickets'' money sits in its escrow',
                      d.id, d.game_id, d.stream, d.draw_key, d.status, date_trunc('second', now() - d.settles_at)),
               count(*) OVER ()
          FROM game.lode_draw AS d
         WHERE d.status IN ({{(short)LoDeDrawStatus.Scheduled}}, {{(short)LoDeDrawStatus.Open}}, {{(short)LoDeDrawStatus.Closed}})
           AND now() > d.settles_at + CASE WHEN d.game_id = 302 THEN interval '24 hours' ELSE interval '0' END
                                    + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY d.id
         LIMIT $1
        """;

    // What a draw's ledger transactions gave house_capital: a settled draw exactly what its tickets cost less what they got
    // back (negative when it paid out more); any other draw nothing at all.
    private static readonly string LoDeHouseSql = $$"""
        SELECT d.id,
               format('Lô Đề draw %s (game %s, %s %s, status %s): house_capital took %s, its tickets cost %s and got %s back',
                      d.id, d.game_id, d.stream, d.draw_key, d.status, coalesce(h.amount, 0), coalesce(t.cost, 0), coalesce(t.returned, 0)),
               count(*) OVER ()
          FROM game.lode_draw AS d
          LEFT JOIN (SELECT ticket.draw_id, sum(ticket.cost) AS cost, coalesce(sum(ticket.returned), 0) AS returned
                       FROM game.lode_ticket AS ticket
                      GROUP BY ticket.draw_id) AS t ON t.draw_id = d.id
          LEFT JOIN (SELECT tx.reference_id AS draw_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS tx
                       JOIN ledger.entry AS e ON e.transaction_id = tx.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE tx.reference_kind = {{LedgerReferenceKind.LoDeDraw}} AND a.kind = {{(short)AccountKind.HouseCapital}}
                      GROUP BY tx.reference_id) AS h ON h.draw_id = d.id
         WHERE (d.status = {{(short)LoDeDrawStatus.Settled}} AND coalesce(h.amount, 0) <> coalesce(t.cost, 0) - coalesce(t.returned, 0))
            OR (d.status <> {{(short)LoDeDrawStatus.Settled}} AND coalesce(h.amount, 0) <> 0)
         ORDER BY d.id
         LIMIT $1
        """;

    // How long after its settlement a draw is settled again by the rules: the reconciler runs every few minutes, so a draw is
    // re-read many times while its result is fresh, and a run does not grow with the game's whole history.
    private static readonly TimeSpan LoDeResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays"/>: every draw settled within the window is settled
    /// AGAIN by the family's rules (<see cref="Settlement.Settle"/>) from its stored sheet and tickets, and each ticket's
    /// stored matches and return compared with what the rules give. The other checks compare the money with the stored
    /// returns; only this one says whether those returns are the sheet's. A draw whose rows the rules refuse to read — a
    /// corrupt sheet or ticket — is a violation too.
    /// </summary>
    /// <returns>The draws it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectLoDeResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var draws = new List<(long Id, Region Region, string[] Sheet, List<(Ticket Ticket, int Hits, long Returned)> Tickets)>();
        await using (var command = new NpgsqlCommand(
            $$"""
            SELECT d.id, d.region, d.sheet, t.id, t.player_id, t.bet_kind, t.numbers, t.unit_stake, t.pay_count, t.rate_bp, t.cost,
                   coalesce(t.hits, -1), coalesce(t.returned, -1)
              FROM game.lode_draw AS d
              JOIN game.lode_ticket AS t ON t.draw_id = d.id
             WHERE d.status = {{(short)LoDeDrawStatus.Settled}} AND d.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY d.id, t.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)LoDeResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (draws.Count == 0 || draws[^1].Id != id)
                {
                    draws.Add((id, (Region)reader.GetInt16(1), reader.IsDBNull(2) ? [] : reader.GetFieldValue<string[]>(2), []));
                }

                var ticket = new Ticket(
                    reader.GetInt64(3),
                    reader.GetInt64(4),
                    (BetKind)reader.GetInt16(5),
                    reader.GetFieldValue<string[]>(6),
                    reader.GetInt64(7),
                    new Price(reader.GetInt16(8), reader.GetInt64(9)),
                    reader.GetInt64(10));
                draws[^1].Tickets.Add((ticket, reader.GetInt32(11), reader.GetInt64(12)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var draw in draws)
        {
            string? detail = null;
            try
            {
                var outcome = Settlement.Settle(new PrizeSheet(SheetLayout.Of(draw.Region), draw.Sheet), [.. draw.Tickets.Select(t => t.Ticket)]);
                var wrong = outcome.Tickets.Zip(draw.Tickets)
                    .Where(pair => pair.First.Hits != pair.Second.Hits || pair.First.Returned != pair.Second.Returned)
                    .ToList();
                if (wrong.Count > 0)
                {
                    var (given, stored) = wrong[0];
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Lô Đề draw {draw.Id}: {wrong.Count} tickets store another result than its sheet gives, the first is ticket "
                        + $"{given.TicketId} — {stored.Hits} matches and {stored.Returned} back stored, {given.Hits} and {given.Returned} by the sheet");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Lô Đề draw {draw.Id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays, draw.Id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.LoDeTicketsGotWhatTheirSheetSays} are not listed"));
        }

        return draws.Count;
    }
}

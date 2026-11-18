using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>An operator's hand on a live round (docs/THIET-KE-LIVE.md §5.6): the void of a round nothing else will end.</summary>
public sealed partial class LiveBetStore
{
    /// <summary>
    /// An operator's void of a live round nothing else will end (live-void; the owner's approval of 2026-11-12, after chan-void): a round
    /// open, closed or frozen whose settlement or refund fails every time — a winner's main account carried past 2^53 − 1, say. It is
    /// frozen (1|2 → 5, <see cref="LiveVoidReason.Operator"/>; a round frozen already keeps its reason) and refunded (5 → 4) in ONE ledger
    /// transaction keyed <c>live:operator-void:{round}</c>, every stake back from the escrow, behind the escrow brake. No lease: the
    /// status conditions decide between the operator and the driver — whichever moves the round first. True when this call, or an earlier
    /// one under the key, voided it — a resend after a void whose outcome was not known reads true: a voided round whose reason is
    /// <see cref="LiveVoidReason.Operator"/>, or whose refund is the key's transaction (a round the driver froze keeps the driver's reason);
    /// false when it is not in play otherwise (settled, refunded by the driver, unknown) or its players changed while it was read.
    /// </summary>
    /// <param name="by">Who voids it: written in the ledger transaction's intent.</param>
    /// <exception cref="LiveEscrowMismatchException">The escrow does not hold the stakes: nothing moved.</exception>
    public async Task<bool> VoidByOperatorAsync(long roundId, string by, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        var key = $"live:operator-void:{id}";
        var round = await ReadRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (round is { Status: LiveBetRoundStatus.Voided } voided
            && (voided.VoidReason == LiveVoidReason.Operator || await KeyWasPostedAsync(key, cancellationToken).ConfigureAwait(false)))
        {
            // Voided by an operator already — this command earlier, its commit's outcome not known to it: done, nothing twice.
            return true;
        }

        if (round is not { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed or LiveBetRoundStatus.Voiding })
        {
            return false;
        }

        // The freeze waits for a bet batch that holds the round (FOR SHARE) and ends the taking of bets; a round frozen already is left as
        // it is. Then the refund, which must move it.
        var freeze = $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Voiding}, void_reason = {(short)LiveVoidReason.Operator},
                   closed_at = coalesce(r.closed_at, clock_timestamp())
             WHERE r.id = $1 AND r.status IN ({(short)LiveBetRoundStatus.Open}, {(short)LiveBetRoundStatus.Closed})
               -- A round whose players were paid a Sunwin pop on its stakes is not voided: it is settled (review of live-core-4, H1).
               AND NOT r.jackpot_paid
            """;
        var refund = $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Voided}, voided_at = clock_timestamp()
             WHERE r.id = $1 AND r.status = {(short)LiveBetRoundStatus.Voiding}
            """;

        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. Both steps in one transaction; the refund requires no position, so a round with one never
            // ends here.
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var frozen = new Npgsql.NpgsqlCommand(freeze, connection, transaction))
            {
                frozen.Parameters.Add(Bigint(roundId));
                await frozen.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            int refunded;
            await using (var empty = new Npgsql.NpgsqlCommand($"{refund} AND NOT EXISTS (SELECT 1 FROM game.live_bet_player AS p WHERE p.round_id = r.id)", connection, transaction))
            {
                empty.Parameters.Add(Bigint(roundId));
                refunded = await empty.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (refunded != 1)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            await ForgetGuestsAsync(sql => new Npgsql.NpgsqlCommand(sql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        var mains = await MainsOfAsync(roundId, seen, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From(key),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.LiveRound, roundId),
                    $"live round {id} game {round.GameId.ToString(CultureInfo.InvariantCulture)} voided by the operator {by}",
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        await using (var frozen = context.CreateCommand(freeze))
                        {
                            frozen.Parameters.Add(Bigint(roundId));
                            await frozen.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }

                        await using (var command = context.CreateCommand(refund))
                        {
                            command.Parameters.Add(Bigint(roundId));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        // The guests kept at its close (§5.14): a voided round shares no pop (Q-J5), nothing else lets them go.
                        await ForgetGuestsAsync(context.CreateCommand, roundId, ct).ConfigureAwait(false);

                        // The freeze holds the round and no batch can write any more: THIS read is what the round ends with.
                        var positions = await ReadPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        if (positions.Keys.Any(player => !mains.ContainsKey(player)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = positions.Values.Sum();
                        if (balances[escrow] != staked)
                        {
                            throw new LiveEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var postings = positions.Select(p => new Posting(mains[p.Key], p.Value)).ToList();
                        postings.Add(new Posting(escrow, -staked));
                        return (IEnumerable<Posting>)postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    /// <summary>Whether a ledger transaction was committed under <paramref name="key"/>.</summary>
    private async Task<bool> KeyWasPostedAsync(string key, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM ledger.transaction AS t WHERE t.idempotency_key = $1)", QuickStatement);
        command.Parameters.Add(Text(key));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }
}

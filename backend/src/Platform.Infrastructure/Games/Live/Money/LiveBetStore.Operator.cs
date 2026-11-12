using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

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
    /// one under the key, voided it; false when it is not in play (settled, voided, unknown) or its players changed while it was read.
    /// </summary>
    /// <param name="by">Who voids it: written in the ledger transaction's intent.</param>
    /// <exception cref="LiveEscrowMismatchException">The escrow does not hold the stakes: nothing moved.</exception>
    public async Task<bool> VoidByOperatorAsync(long roundId, string by, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        if (await ReadRoundAsync(roundId, cancellationToken).ConfigureAwait(false) is not
            { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed or LiveBetRoundStatus.Voiding } round)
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

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        var mains = await MainsOfAsync(roundId, seen, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"live:operator-void:{id}"),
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
}

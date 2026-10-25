using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Tables;

/// <summary>What a collection of the pending card rake moved: <paramref name="Amount"/> from <paramref name="Accounts"/> pending accounts into house_rake.</summary>
public sealed record CollectedRake(long Amount, int Accounts);

/// <summary>Why a collection of the pending card rake moved nothing.</summary>
public enum RakeCollectionRefusal
{
    /// <summary>Every pending account was empty when the collection locked them: there was nothing to collect.</summary>
    NothingPending = 1,
}

// The collection of the pending card rake into the house's one rake row (measurement M1; V013: house_rake_pending, sixteen
// accounts). Not part of seam 1: the worker's tables-collect-rake calls it.
public sealed partial class CardTableStore
{
    /// <summary>
    /// COLLECTS THE PENDING CARD RAKE: ONE ledger transaction (a transfer, reference <see cref="LedgerReferenceKind.CardRakeCollection"/>)
    /// that locks the sixteen pending accounts and then house_rake — ascending ids, the order every settlement locks its
    /// one pending account in: no cycle — reads their balances UNDER those locks, and moves every coin they hold into
    /// house_rake. Safe while tables settle: a settlement that books on a pending account waits for the collection, or
    /// the collection for it, and what it books is collected now or next time — never twice, never lost, because the amount
    /// is what the lock found, not what was read before it.
    /// </summary>
    /// <remarks>
    /// The key is <c>tx:card-rake-collect:{n}</c>, n the sum of the pending accounts' positions (<c>entry_seq</c>) read just
    /// before: it only grows, so a key is never reused for other money, and the same request sent again after its answer
    /// was lost reads what it applied (<c>Replayed</c>). A fresh request after one that did apply finds the accounts empty —
    /// or collects only what was booked since. <see cref="RakeCollectionRefusal.NothingPending"/> when there is nothing to
    /// move; "unavailable" and "unknown" as every money call of the store.
    /// </remarks>
    public async Task<MoneyOutcome<CollectedRake, RakeCollectionRefusal>> CollectPendingRakeAsync(CancellationToken cancellationToken) =>
        await WithinBudgetAsync<CollectedRake, RakeCollectionRefusal>(CollectWithinAsync, cancellationToken).ConfigureAwait(false);

    private async Task<MoneyOutcome<CollectedRake, RakeCollectionRefusal>> CollectWithinAsync(CancellationToken cancellationToken)
    {
        var pending = new List<AccountId>(RakeShards);
        AccountId? house = null;
        long positions = 0;
        long held = 0;
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT a.id, a.kind, a.balance, a.entry_seq
              FROM ledger.account AS a
             WHERE a.kind = {(short)AccountKind.HouseRakePending}
                OR (a.kind = {(short)AccountKind.HouseRake} AND a.owner_id IS NULL AND a.asset = 1)
            """,
            Read))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetInt16(1) == (short)AccountKind.HouseRake)
                {
                    house = new AccountId(reader.GetInt64(0));
                    continue;
                }

                pending.Add(new AccountId(reader.GetInt64(0)));
                held += reader.GetInt64(2);
                positions += reader.GetInt64(3);
            }
        }

        if (house is not { } houseRake || pending.Count != RakeShards)
        {
            throw new InvalidOperationException($"The ledger has {pending.Count} pending card rake accounts and {(house is null ? "no" : "a")} house_rake: V013 opens {RakeShards} and V002 the one.");
        }

        if (held == 0)
        {
            return new MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Refused(RakeCollectionRefusal.NothingPending);
        }

        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-rake-collect:{positions}"));
        var (posted, outcome) = await PostAsync<CollectedRake, RakeCollectionRefusal>(() => ledger.PostComputedAsync(
                key,
                TransactionKind.Transfer,
                new LedgerReference(LedgerReferenceKind.CardRakeCollection, positions),
                string.Create(CultureInfo.InvariantCulture, $"collect the pending card rake at {positions}"),
                [.. pending, houseRake],
                balances =>
                {
                    // What the locks found — never what was read before them.
                    var moved = pending.Where(account => balances[account] > 0).Select(account => new Posting(account, -balances[account])).ToList();
                    var total = moved.Sum(posting => -posting.Amount);
                    return total > 0
                        ? moved.Append(new Posting(houseRake, total))
                        : throw new RefusedException<RakeCollectionRefusal>(RakeCollectionRefusal.NothingPending);
                },
                cancellationToken))
            .ConfigureAwait(false);
        if (posted is null)
        {
            return outcome!;
        }

        var collected = posted.Entries.Where(entry => entry.Account == houseRake).Sum(entry => entry.Amount);
        return new MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied(
            new CollectedRake(collected, posted.Entries.Count(entry => entry.Account != houseRake)),
            posted.Status == PostingStatus.AlreadyApplied,
            posted.TransactionId);
    }
}

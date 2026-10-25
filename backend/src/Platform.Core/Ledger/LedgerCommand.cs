namespace Platform.Core.Ledger;

/// <summary>
/// A ledger transaction whose postings are known up front (bet, transfer, coin issue...).
/// Construction validates and normalises: postings are netted per account, zero nets are dropped, the
/// result must touch at least two accounts and sum to exactly zero. An invalid command cannot exist.
/// </summary>
public sealed record LedgerCommand
{
    private LedgerCommand(IdempotencyKey key, TransactionKind kind, LedgerReference? reference, IReadOnlyList<Posting> postings)
    {
        Key = key;
        Kind = kind;
        Reference = reference;
        Postings = postings;
    }

    public IdempotencyKey Key { get; }

    public TransactionKind Kind { get; }

    public LedgerReference? Reference { get; }

    /// <summary>Netted postings, sorted by account id (the order rows are locked in).</summary>
    public IReadOnlyList<Posting> Postings { get; }

    public static LedgerCommand Create(
        IdempotencyKey key,
        TransactionKind kind,
        IEnumerable<Posting> postings,
        LedgerReference? reference = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(postings);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown transaction kind.");
        }

        return new LedgerCommand(key, kind, reference, PostingRules.Normalize(postings));
    }
}

/// <summary>Validation shared by fixed and computed postings.</summary>
public static class PostingRules
{
    /// <summary>
    /// Nets postings per account, drops zero nets, sorts by account id, and enforces the double-entry
    /// rules: at least two accounts, every amount within <see cref="MoneyLimits.MaxAbsoluteAmount"/>, sum zero.
    /// </summary>
    public static IReadOnlyList<Posting> Normalize(IEnumerable<Posting> postings)
    {
        ArgumentNullException.ThrowIfNull(postings);

        var netted = new SortedDictionary<long, long>();
        foreach (var posting in postings)
        {
            if (posting.Account.Value <= 0)
            {
                throw new ArgumentException($"Invalid account id {posting.Account}.", nameof(postings));
            }

            CheckAmount(posting.Amount);
            netted[posting.Account.Value] = checked(netted.GetValueOrDefault(posting.Account.Value) + posting.Amount);
        }

        var result = new List<Posting>(netted.Count);
        long sum = 0;
        foreach (var (account, amount) in netted)
        {
            if (amount == 0)
            {
                continue;
            }

            CheckAmount(amount);
            sum = checked(sum + amount);
            result.Add(new Posting(new AccountId(account), amount));
        }

        if (result.Count < 2)
        {
            throw new ArgumentException("A ledger transaction must move money between at least two accounts.", nameof(postings));
        }

        if (sum != 0)
        {
            throw new ArgumentException($"Postings must sum to zero; they sum to {sum}.", nameof(postings));
        }

        // Read-only wrapper: a List behind IReadOnlyList could still be modified through a cast after validation.
        return result.AsReadOnly();
    }

    private static void CheckAmount(long amount)
    {
        if (amount is > MoneyLimits.MaxAbsoluteAmount or < -MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amount exceeds the JavaScript-safe range.");
        }
    }
}

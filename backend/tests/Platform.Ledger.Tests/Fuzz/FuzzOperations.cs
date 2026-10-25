using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>One money movement the fuzz sends — and can send again, with the same key, to replay it.</summary>
internal abstract record FuzzOperation(IdempotencyKey Key, string Shape)
{
    /// <summary>Accounts allowed to appear in an <see cref="InsufficientFundsException"/> for this operation.</summary>
    public abstract IReadOnlySet<AccountId> AccountsThatMayOverdraw { get; }

    public abstract byte[] IntentHash();

    public abstract Task<PostingResult> ExecuteAsync(PostgresLedger ledger, ComputeProbe probe, CancellationToken cancellationToken);
}

/// <summary>Postings fixed by the caller: transfers, split transfers, coin issues.</summary>
internal sealed record FixedOperation(LedgerCommand Command, string Shape) : FuzzOperation(Command.Key, Shape)
{
    public override IReadOnlySet<AccountId> AccountsThatMayOverdraw { get; } =
        Command.Kind == TransactionKind.CoinIssue
            ? new HashSet<AccountId>()
            : Command.Postings.Where(p => p.Amount < 0).Select(p => p.Account).ToHashSet();

    public override byte[] IntentHash() => Platform.Core.Ledger.IntentHash.Of(Command);

    public override Task<PostingResult> ExecuteAsync(PostgresLedger ledger, ComputeProbe probe, CancellationToken cancellationToken) =>
        ledger.PostAsync(Command, cancellationToken);
}

/// <summary>A settlement computed from balances read under lock (<see cref="ILedger.PostComputedAsync"/>).</summary>
/// <param name="AccountsToLock">As the caller passes them: random order, sometimes with a duplicate.</param>
internal sealed record SettlementOperation(
    IdempotencyKey Key,
    LedgerReference Reference,
    string Intent,
    IReadOnlyList<AccountId> AccountsToLock,
    Settlement Plan) : FuzzOperation(Key, "settlement")
{
    public override IReadOnlySet<AccountId> AccountsThatMayOverdraw { get; } =
        Plan.OverdrawFirstPayer ? new HashSet<AccountId> { Plan.Payers[0] } : new HashSet<AccountId>();

    public override byte[] IntentHash() =>
        Platform.Core.Ledger.IntentHash.OfComputed(TransactionKind.Settle, Reference, Intent);

    public override Task<PostingResult> ExecuteAsync(PostgresLedger ledger, ComputeProbe probe, CancellationToken cancellationToken) =>
        ledger.PostComputedAsync(
            Key,
            TransactionKind.Settle,
            Reference,
            Intent,
            AccountsToLock,
            balances => probe.Observe(balances, Plan.Compute(balances)),
            cancellationToken);
}

/// <summary>
/// A round settlement in miniature: each payer pays its stake (or what it has), the house takes rake in basis points,
/// payees share the rest, the indivisible remainder goes to the first payee. Pure and deterministic.
/// </summary>
/// <param name="OverdrawFirstPayer">Debit the first payer one coin more than the balance it was shown under lock.</param>
internal sealed record Settlement(
    IReadOnlyList<AccountId> Payers,
    IReadOnlyList<AccountId> Payees,
    AccountId? Rake,
    int RakeBasisPoints,
    long Stake,
    bool OverdrawFirstPayer)
{
    public IReadOnlyList<Posting> Compute(IReadOnlyDictionary<AccountId, long> balances)
    {
        var postings = new List<Posting>();
        long pot = 0;
        for (var i = 0; i < Payers.Count; i++)
        {
            var balance = balances[Payers[i]];
            var take = OverdrawFirstPayer && i == 0 ? balance + 1 : Math.Min(balance, Stake);
            if (take > 0)
            {
                postings.Add(new Posting(Payers[i], -take));
                pot += take;
            }
        }

        var rake = Rake is null ? 0 : pot * RakeBasisPoints / 10_000;
        if (rake > 0)
        {
            postings.Add(new Posting(Rake!.Value, rake));
        }

        var net = pot - rake;
        var share = net / Payees.Count;
        for (var i = 0; i < Payees.Count; i++)
        {
            var amount = i == 0 ? net - (share * (Payees.Count - 1)) : share;
            if (amount > 0)
            {
                postings.Add(new Posting(Payees[i], amount));
            }
        }

        return postings;
    }

    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"settle|payers={string.Join(',', Payers)}|payees={string.Join(',', Payees)}|rake={Rake}:{RakeBasisPoints}|stake={Stake}|overdraw={OverdrawFirstPayer}");
}

/// <summary>Records what the ledger handed to a compute function, to check what it then wrote.</summary>
internal sealed class ComputeProbe
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>Balances passed to the LAST call: a deadlock retry calls compute again.</summary>
    public IReadOnlyDictionary<AccountId, long>? LastBalances { get; private set; }

    public IReadOnlyList<Posting>? LastPostings { get; private set; }

    public IEnumerable<Posting> Observe(IReadOnlyDictionary<AccountId, long> balances, IReadOnlyList<Posting> postings)
    {
        Interlocked.Increment(ref _calls);
        LastBalances = new Dictionary<AccountId, long>(balances);
        LastPostings = postings;
        return postings;
    }
}

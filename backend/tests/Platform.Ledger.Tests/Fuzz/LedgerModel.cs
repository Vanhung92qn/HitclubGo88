using Platform.Core.Ledger;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>
/// What the ledger SHOULD contain, built ONLY from <see cref="PostingStatus.Applied"/> results: balances are the sum
/// of applied entries, and every applied key is remembered with its result so it can be replayed and compared.
/// </summary>
internal sealed class LedgerModel
{
    private readonly Lock _gate = new();
    private readonly Dictionary<AccountId, long> _balances = [];
    private readonly Dictionary<string, AppliedPosting> _appliedByKey = new(StringComparer.Ordinal);
    private readonly List<AppliedPosting> _applied = [];

    public int AppliedCount
    {
        get
        {
            lock (_gate)
            {
                return _applied.Count;
            }
        }
    }

    /// <summary>
    /// Records an applied posting. Returns false — and changes nothing — when the key was already applied:
    /// two <see cref="PostingStatus.Applied"/> results for one key mean money moved twice.
    /// </summary>
    public bool TryRecordApplied(FuzzOperation operation, PostingResult result)
    {
        lock (_gate)
        {
            if (!_appliedByKey.TryAdd(operation.Key.Value, new AppliedPosting(operation, result)))
            {
                return false;
            }

            _applied.Add(_appliedByKey[operation.Key.Value]);
            foreach (var entry in result.Entries)
            {
                _balances[entry.Account] = checked(_balances.GetValueOrDefault(entry.Account) + entry.Amount);
            }

            return true;
        }
    }

    /// <summary>A random applied posting, or null when none exists yet.</summary>
    public AppliedPosting? PickApplied(Random random)
    {
        lock (_gate)
        {
            return _applied.Count == 0 ? null : _applied[random.Next(_applied.Count)];
        }
    }

    /// <summary>Balance as the model last saw it — concurrent postings may already have changed the real one.</summary>
    public long BalanceOf(AccountId account)
    {
        lock (_gate)
        {
            return _balances.GetValueOrDefault(account);
        }
    }

    public Dictionary<AccountId, long> SnapshotBalances()
    {
        lock (_gate)
        {
            return new Dictionary<AccountId, long>(_balances);
        }
    }

    public Dictionary<string, AppliedPosting> SnapshotApplied()
    {
        lock (_gate)
        {
            return new Dictionary<string, AppliedPosting>(_appliedByKey, StringComparer.Ordinal);
        }
    }
}

internal sealed record AppliedPosting(FuzzOperation Operation, PostingResult Result);

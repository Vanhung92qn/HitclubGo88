using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The checks a block brings to the reconciliation (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3 item 5): the ledger's kinds its money is
/// written under, and its checks, in the order they run. A run runs every set in the order the host registered them, each set's
/// checks in its own order, in the run's one read-only transaction, after the ledger's own checks; then every
/// <see cref="IReconciliationNoticeSet"/>. A host refuses to start with two sets of one name or a check in two sets
/// (<see cref="LedgerReconciler"/>).
/// </summary>
public interface IReconciliationCheckSet
{
    /// <summary>The set's name, unique among the host's sets: ASCII letters and digits.</summary>
    string Name { get; }

    /// <summary>
    /// The reference kinds and account kinds whose money the set's checks read. A kind the ledger holds rows of that no set of the
    /// host claims is money no check of the host reads.
    /// </summary>
    ReconciliationClaims Claims { get; }

    /// <summary>The set's checks, in the order a run runs them. One check may take several steps, one after the other.</summary>
    IReadOnlyList<ReconciliationStep> Checks { get; }
}

/// <summary>
/// What a block says beside the verdict (<see cref="ReconciliationNotice"/>): run after every check set, in the order the host
/// registered them, in the same transaction. A notice never makes a run unclean.
/// </summary>
public interface IReconciliationNoticeSet
{
    /// <summary>The set's name, unique among the host's notice sets: ASCII letters and digits.</summary>
    string Name { get; }

    /// <summary>The set's notices, in the order a run reads them.</summary>
    IReadOnlyList<ReconciliationNoticeStep> Notices { get; }
}

/// <summary>The ledger's kinds a set's checks read the money of.</summary>
/// <param name="ReferenceKinds">Values of <see cref="LedgerReferenceKind"/>: what the set's transactions are about.</param>
/// <param name="AccountKinds">The kinds of the accounts the set's money sits in.</param>
public sealed record ReconciliationClaims(IReadOnlyList<short> ReferenceKinds, IReadOnlyList<AccountKind> AccountKinds)
{
    /// <summary>No kind: a set that reads money others claim, or none.</summary>
    public static ReconciliationClaims None { get; } = new([], []);
}

/// <summary>One step of a check: a statement (<see cref="SqlCheck"/>) or code that collects its violations (<see cref="CollectedCheck"/>).</summary>
public abstract class ReconciliationStep
{
    private protected ReconciliationStep(ReconciliationCheck check) => Check = check;

    /// <summary>The check whose violations the step finds.</summary>
    public ReconciliationCheck Check { get; }
}

/// <summary>
/// A statement that lists a check's violations: rows of (subject bigint or NULL, detail text, the total count bigint), at most $1
/// (<see cref="LedgerReconciler.MaxListedPerCheck"/>) of them; when the total is more, one line more counts the rest.
/// </summary>
public sealed class SqlCheck : ReconciliationStep
{
    /// <param name="check">The check it is a step of.</param>
    /// <param name="sql">The statement, with $1 its one parameter.</param>
    public SqlCheck(ReconciliationCheck check, string sql)
        : base(check)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        Sql = sql;
    }

    /// <summary>The statement.</summary>
    public string Sql { get; }
}

/// <summary>Code that collects a check's violations itself, into <see cref="ReconciliationRun.Violations"/>.</summary>
public sealed class CollectedCheck : ReconciliationStep
{
    /// <param name="check">The check it is a step of.</param>
    /// <param name="collectAsync">Collects the violations; returns what it read again, its rows in the run's timing.</param>
    public CollectedCheck(ReconciliationCheck check, Func<ReconciliationRun, CancellationToken, Task<int>> collectAsync)
        : base(check)
    {
        ArgumentNullException.ThrowIfNull(collectAsync);
        CollectAsync = collectAsync;
    }

    /// <summary>Collects the violations; returns what it read again, its rows in the run's timing.</summary>
    public Func<ReconciliationRun, CancellationToken, Task<int>> CollectAsync { get; }
}

/// <summary>One notice: a statement (<see cref="SqlNotice"/>) or code that collects them (<see cref="CollectedNotice"/>).</summary>
public abstract class ReconciliationNoticeStep
{
    private protected ReconciliationNoticeStep(string label)
    {
        ReconciliationCheck.RequireName(label, "a notice's label");
        Label = label;
    }

    /// <summary>Its line in the run's timing: ASCII letters and digits.</summary>
    public string Label { get; }
}

/// <summary>A statement that lists notices: rows of (subject bigint or NULL, detail text), at most $1 of them.</summary>
public sealed class SqlNotice : ReconciliationNoticeStep
{
    /// <param name="label">Its line in the run's timing.</param>
    /// <param name="sql">The statement, with $1 its one parameter.</param>
    public SqlNotice(string label, string sql)
        : base(label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        Sql = sql;
    }

    /// <summary>The statement.</summary>
    public string Sql { get; }
}

/// <summary>Code that collects notices itself, into <see cref="ReconciliationRun.Notices"/>.</summary>
public sealed class CollectedNotice : ReconciliationNoticeStep
{
    /// <param name="label">Its line in the run's timing.</param>
    /// <param name="collectAsync">Collects the notices; returns its rows in the run's timing.</param>
    public CollectedNotice(string label, Func<ReconciliationRun, CancellationToken, Task<int>> collectAsync)
        : base(label)
    {
        ArgumentNullException.ThrowIfNull(collectAsync);
        CollectAsync = collectAsync;
    }

    /// <summary>Collects the notices; returns its rows in the run's timing.</summary>
    public Func<ReconciliationRun, CancellationToken, Task<int>> CollectAsync { get; }
}

/// <summary>
/// What a step that collects for itself works with: the run's connection and its read-only REPEATABLE READ transaction — every step
/// reads the same snapshot — the live games' rules, and where the run's violations and notices go.
/// </summary>
public sealed class ReconciliationRun
{
    internal ReconciliationRun(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ILiveRulesCatalog liveRules,
        ICollection<ReconciliationViolation> violations,
        ICollection<ReconciliationNotice> notices)
    {
        Connection = connection;
        Transaction = transaction;
        LiveRules = liveRules;
        Violations = violations;
        Notices = notices;
    }

    /// <summary>The run's connection.</summary>
    public NpgsqlConnection Connection { get; }

    /// <summary>The run's transaction: read-only, REPEATABLE READ.</summary>
    public NpgsqlTransaction Transaction { get; }

    /// <summary>The live games' rules the live rounds are settled again by.</summary>
    public ILiveRulesCatalog LiveRules { get; }

    /// <summary>The run's violations so far.</summary>
    public ICollection<ReconciliationViolation> Violations { get; }

    /// <summary>The run's notices so far.</summary>
    public ICollection<ReconciliationNotice> Notices { get; }
}

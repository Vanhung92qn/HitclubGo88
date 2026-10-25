using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger;

namespace Platform.Ledger.Tests.Fuzz;

internal enum CrashMode
{
    /// <summary>The process "dies" in C#: an exception escapes mid-transaction.</summary>
    Throw,

    /// <summary>The database session dies: <c>pg_terminate_backend</c>, waiting until the backend is gone.</summary>
    TerminateSession,
}

/// <summary>One crash planned for one posting attempt; fires at most once.</summary>
internal sealed class CrashPlan(LedgerFaultPoint point, CrashMode mode)
{
    private int _fired;

    public LedgerFaultPoint Point { get; } = point;

    public CrashMode Mode { get; } = mode;

    public bool Fired => Volatile.Read(ref _fired) == 1;

    public bool TryFire() => Interlocked.Exchange(ref _fired, 1) == 0;

    public override string ToString() => $"{Mode}@{Point}";
}

/// <summary>Thrown by the injector in <see cref="CrashMode.Throw"/>; must reach the caller unchanged.</summary>
public sealed class InjectedCrashException : Exception
{
    public InjectedCrashException()
    {
    }

    public InjectedCrashException(string message)
        : base(message)
    {
    }

    public InjectedCrashException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Plugs into <c>PostgresLedger.FaultInjector</c>, which every worker shares. The plan travels with the posting in
/// an <see cref="AsyncLocal{T}"/>, so a crash hits exactly the attempt it was planned for and nothing else.
/// </summary>
internal sealed class CrashInjector(NpgsqlDataSource admin)
{
    private readonly AsyncLocal<CrashPlan?> _plan = new();

    /// <summary>Set before a posting, cleared after it; flows into the ledger call through the async context.</summary>
    public CrashPlan? Plan
    {
        get => _plan.Value;
        set => _plan.Value = value;
    }

    public async Task OnFaultPointAsync(LedgerFaultPoint point, NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (_plan.Value is not { } plan || plan.Point != point || !plan.TryFire())
        {
            return;
        }

        if (plan.Mode == CrashMode.Throw)
        {
            throw new InjectedCrashException($"Injected crash at {point}.");
        }

        // Kill the session from outside, as an operator or an OOM killer would, and wait until the backend is gone:
        // nothing the ledger sends afterwards can reach a live session.
        await using var terminate = admin.CreateCommand("SELECT pg_terminate_backend($1, 5000)");
        terminate.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = connection.ProcessID });
        if (await terminate.ExecuteScalarAsync(cancellationToken) is not true)
        {
            throw new InvalidOperationException($"Backend {connection.ProcessID} did not terminate within 5 s.");
        }
    }
}

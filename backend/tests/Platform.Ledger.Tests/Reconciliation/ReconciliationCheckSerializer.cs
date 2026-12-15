using Platform.Infrastructure.Reconciliation;
using Xunit.Sdk;

[assembly: RegisterXunitSerializer(typeof(Platform.Ledger.Tests.Reconciliation.ReconciliationCheckSerializer), typeof(ReconciliationCheck))]

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// A theory's rows that name a check (TheoryData of <see cref="ReconciliationCheck"/>) stay one test each: xUnit runs a row it can
/// serialize as a test of its own, and lumps rows it cannot into one. An enum it could; a check is its name and its kind.
/// </summary>
public sealed class ReconciliationCheckSerializer : IXunitSerializer
{
    private const string Operational = "operational ";

    /// <inheritdoc/>
    public object Deserialize(Type type, string serializedValue)
    {
        ArgumentNullException.ThrowIfNull(serializedValue);
        return serializedValue.StartsWith(Operational, StringComparison.Ordinal)
            ? new ReconciliationCheck(serializedValue[Operational.Length..], isOperational: true)
            : new ReconciliationCheck(serializedValue);
    }

    /// <inheritdoc/>
    public bool IsSerializable(Type type, object? value, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? failureReason)
    {
        failureReason = value is ReconciliationCheck { Name: not null } or null ? null : "a check without a name";
        return failureReason is null;
    }

    /// <inheritdoc/>
    public string Serialize(object value) =>
        value is ReconciliationCheck check
            ? (check.IsOperational ? Operational : "") + check.Name
            : throw new ArgumentException($"{value} is not a check", nameof(value));
}

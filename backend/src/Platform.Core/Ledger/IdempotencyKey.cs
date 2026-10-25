using System.Text.RegularExpressions;

namespace Platform.Core.Ledger;

/// <summary>
/// Identifies exactly ONE money movement. Two requirements, and breaking either one loses money:
/// it must be STABLE across retries (otherwise a redelivery moves money twice) and UNIQUE per movement
/// (otherwise a second, different movement is swallowed as "already applied").
/// </summary>
/// <remarks>Format rule is mirrored by <c>ck_transaction_key_format</c> in the database.</remarks>
public sealed partial record IdempotencyKey
{
    private IdempotencyKey(string value) => Value = value;

    public string Value { get; }

    public static IdempotencyKey From(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Format().IsMatch(value))
        {
            throw new ArgumentException(
                $"Idempotency key '{value}' must be 8-200 characters of [A-Za-z0-9:_.-].", nameof(value));
        }

        return new IdempotencyKey(value);
    }

    public override string ToString() => Value;

    // \z, not $: in .NET "$" also matches just before a final line feed, which the database CHECK rejects.
    [GeneratedRegex(@"^[A-Za-z0-9:_.-]{8,200}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}

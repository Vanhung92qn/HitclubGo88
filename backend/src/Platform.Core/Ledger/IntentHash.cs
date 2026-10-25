using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Platform.Core.Ledger;

/// <summary>
/// SHA-256 of the canonical description of what a ledger transaction is meant to do.
/// Stored with the transaction: a retry with the same idempotency key must carry the same intent,
/// otherwise two different money movements were given one key and the second would be swallowed.
/// </summary>
/// <remarks>The canonical text is versioned ("v1"); changing it requires a new version tag.</remarks>
public static class IntentHash
{
    // Throws on unpaired surrogates instead of silently replacing them with U+FFFD, which would give two
    // different intents the same hash.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Intent of a command with fixed postings: kind, reference and the netted postings.</summary>
    public static byte[] Of(LedgerCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var text = new StringBuilder("v1|fixed|");
        AppendHeader(text, command.Kind, command.Reference);
        foreach (var posting in command.Postings)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{posting.Account.Value}:{posting.Amount}");
        }

        return SHA256.HashData(StrictUtf8.GetBytes(text.ToString()));
    }

    /// <summary>
    /// Intent of a command whose postings are computed under lock: the amounts depend on balances at the
    /// time of posting, so the caller states the intent itself (for example "round 42 outcome 3-5-6").
    /// </summary>
    public static byte[] OfComputed(TransactionKind kind, LedgerReference? reference, string intent) =>
        OfStated("v1|computed|", kind, reference, intent);

    /// <summary>
    /// Intent of a transaction applied together with the caller's own writes (PostWithinAsync). The caller states what
    /// its work writes — all of it — so that a key reused for other content is a conflict, never "already applied" with
    /// the work skipped. Its own tag: an intent stated for computed postings never matches it.
    /// </summary>
    public static byte[] OfWithin(TransactionKind kind, LedgerReference? reference, string intent) =>
        OfStated("v1|within|", kind, reference, intent);

    /// <summary>
    /// Intent of a transaction applied together with the caller's own writes, decided on balances read under lock
    /// (PostWithinLockedAsync). Its own tag: an intent stated for the other kinds of posting never matches it.
    /// </summary>
    public static byte[] OfWithinLocked(TransactionKind kind, LedgerReference? reference, string intent) =>
        OfStated("v1|within-locked|", kind, reference, intent);

    private static byte[] OfStated(string tag, TransactionKind kind, LedgerReference? reference, string intent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(intent);

        var text = new StringBuilder(tag);
        AppendHeader(text, kind, reference);
        text.Append('|').Append(intent);
        return SHA256.HashData(StrictUtf8.GetBytes(text.ToString()));
    }

    private static void AppendHeader(StringBuilder text, TransactionKind kind, LedgerReference? reference)
    {
        text.Append(CultureInfo.InvariantCulture, $"kind={(short)kind}|ref=");
        if (reference is { } r)
        {
            text.Append(CultureInfo.InvariantCulture, $"{r.Kind}:{r.Id}");
        }
        else
        {
            text.Append("none");
        }
    }
}

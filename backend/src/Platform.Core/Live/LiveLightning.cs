using System.Globalization;
using System.Text;

namespace Platform.Core.Live;

/// <summary>
/// A C5 Dealer round's lightning: the multipliers the Dealer names for the round once its betting is locked (the upstream's
/// <c>multipliers</c>, Roulette C5's lucky numbers — live-core-11, docs/THIET-KE-LIVE.md §4.3). ONE form, kept on the round mirror and
/// carried in the result a lightning table settles on:
/// <list type="bullet">
/// <item>the lightning: <c>key=value,key=value,…</c> — each key verbatim as the upstream names it (<c>straight:5</c>), the entries in the
/// ordinal order of their keys, each value a whole number 1 … <see cref="MostValue"/>; the empty string when the Dealer named none;</item>
/// <item>the result of a lightning table: <c>&lt;result&gt;|&lt;lightning&gt;</c> — <c>19|straight:15=40,straight:5=200</c>, <c>19|</c>. The
/// lightning never holds the separator, so the LAST one splits them: a result that holds it of its own (Baccarat Long Bảo's
/// <c>…|…|banker::1.95</c>) composes and reads back whole.</item>
/// </list>
/// Pure: the feed builds it, the database asserts it (V451), a game's rules read it.
/// </summary>
public static class LiveLightning
{
    /// <summary>Between a lightning table's result and its lightning.</summary>
    public const char Separator = '|';

    /// <summary>
    /// The largest multiplier kept: a return of ten thousand times the stake, the largest a game's rules can name in basis points
    /// (<see cref="LiveSettlement"/>). Roulette C5's lucky numbers reach 1 000.
    /// </summary>
    public const int MostValue = 10_000;

    /// <summary>The longest key kept: <c>straight:36</c> and the like.</summary>
    public const int MostKeyLength = 32;

    /// <summary>The most entries a round's lightning holds.</summary>
    public const int MostEntries = 16;

    /// <summary>
    /// The longest lightning kept (V451 asserts it): its result composed with it stays within what a settled round keeps
    /// (<see cref="LiveSettlement.MostResultLength"/>, V356).
    /// </summary>
    public const int MostLength = 400;

    /// <summary>
    /// The one form of <paramref name="entries"/> (keys verbatim, ordered ordinally, joined), or null when any of them cannot be kept —
    /// a key outside <c>[a-z0-9_:]</c> or too long, a value outside 1 … <see cref="MostValue"/>, a key twice, too many, too long: a
    /// lightning that is not read is never guessed at.
    /// </summary>
    public static string? Canonical(IEnumerable<KeyValuePair<string, long>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var kept = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var (key, value) in entries)
        {
            if (!IsKey(key) || value is < 1 or > MostValue || !kept.TryAdd(key, value) || kept.Count > MostEntries)
            {
                return null;
            }
        }

        var text = new StringBuilder();
        foreach (var (key, value) in kept)
        {
            text.Append(text.Length == 0 ? "" : ",").Append(key).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));
        }

        return text.Length <= MostLength ? text.ToString() : null;
    }

    /// <summary>A lightning table's result: <paramref name="result"/>, the separator, <paramref name="lightning"/> (in its one form).</summary>
    public static string Compose(string result, string lightning)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        ArgumentNullException.ThrowIfNull(lightning);
        if (!TryReadLightning(lightning, out _))
        {
            throw new ArgumentException($"'{lightning}' is not a lightning in its one form.", nameof(lightning));
        }

        return result + Separator + lightning;
    }

    /// <summary>
    /// Splits a lightning table's result at its LAST separator into the Dealer's result and its lightning entries, in order. False — and
    /// nothing out — when there is no separator, nothing before it, or what follows it is not a lightning exactly in its one form. A
    /// game's rules that pay by the lightning read the result through this, and pay nothing on a false.
    /// </summary>
    public static bool TryRead(string? resultRaw, out string result, out IReadOnlyList<KeyValuePair<string, int>> lightning)
    {
        result = "";
        lightning = [];
        if (resultRaw is null)
        {
            return false;
        }

        var at = resultRaw.LastIndexOf(Separator);
        if (at <= 0 || string.IsNullOrWhiteSpace(resultRaw[..at]) || !TryReadLightning(resultRaw[(at + 1)..], out var entries))
        {
            return false;
        }

        result = resultRaw[..at];
        lightning = entries;
        return true;
    }

    /// <summary>Whether <paramref name="lightning"/> is a lightning in its one form; its entries when it is.</summary>
    public static bool TryReadLightning(string? lightning, out IReadOnlyList<KeyValuePair<string, int>> entries)
    {
        entries = [];
        if (lightning is null)
        {
            return false;
        }

        if (lightning.Length == 0)
        {
            return true;
        }

        var read = new List<KeyValuePair<string, long>>();
        foreach (var entry in lightning.Split(','))
        {
            var equals = entry.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0
                || !long.TryParse(entry.AsSpan(equals + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                || entry[(equals + 1)..] != value.ToString(CultureInfo.InvariantCulture))
            {
                return false;
            }

            read.Add(new KeyValuePair<string, long>(entry[..equals], value));
        }

        // The one form only: what Canonical writes of these entries, character for character (order, no leading zero, no duplicate).
        if (!string.Equals(Canonical(read), lightning, StringComparison.Ordinal))
        {
            return false;
        }

        entries = [.. read.Select(pair => new KeyValuePair<string, int>(pair.Key, (int)pair.Value))];
        return true;
    }

    private static bool IsKey(string? key) =>
        key is { Length: > 0 and <= MostKeyLength } && key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or ':');
}

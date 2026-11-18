using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Games.Roulette.Live;

/// <summary>
/// A Dealer round of Roulette C5 as <c>game.live_round.result_raw</c> keeps it for 435 (docs/THIET-KE-ROULETTE-C5.md §3.3, the Live core's
/// contract of live-core-11): the number the ball fell on, then <c>|</c>, then the round's lucky numbers — the Lightning the page draws
/// ("X200" on a number) and its guide prints as "Cược đơn 1:30 – 1000" — as the core keeps the upstream's <c>multipliers</c>: each
/// <c>key=value</c> with the key verbatim (<c>straight:5</c>), the keys in ordinal order (so <c>straight:15</c> comes before <c>straight:5</c>),
/// comma-joined: <c>"2|straight:15=40,straight:26=50,straight:36=50,straight:5=200"</c>, and <c>"19|"</c> for a round with none. A bare
/// number is NOT a result of this version: without the lucky numbers a straight bet cannot be priced, so the round is refunded rather than
/// paid on a guess (the core writes no result before it knows them). Pure.
/// </summary>
public sealed class RouletteLiveResult
{
    /// <summary>Between the number and the lucky numbers.</summary>
    public const char Separator = '|';

    /// <summary>The only key a lucky number comes under: the straight bet on it.</summary>
    public const string KeyPrefix = "straight:";

    /// <summary>The least multiplier a lucky number may carry: a plain straight bet's own 30.</summary>
    public const int LeastMultiplier = RouletteLivePaytable.StraightMultiple;

    /// <summary>The most a lucky number may carry: the top of the guide's "1:30 – 1000".</summary>
    public const int MostMultiplier = 1000;

    private RouletteLiveResult(int number, FrozenDictionary<int, int> lucky)
    {
        Number = number;
        Lucky = lucky;
    }

    /// <summary>The number the ball fell on, 0 to 36.</summary>
    public int Number { get; }

    /// <summary>The round's lucky numbers and their multipliers (the whole return of a straight bet on one, the stake included).</summary>
    public IReadOnlyDictionary<int, int> Lucky { get; }

    /// <summary>The multiplier of the number the ball fell on when it is a lucky one; null otherwise.</summary>
    public int? HitMultiplier => Lucky.TryGetValue(Number, out var multiplier) ? multiplier : null;

    /// <summary>A result from its parts; throws on a number or a multiplier this version cannot have.</summary>
    public static RouletteLiveResult Of(int number, IReadOnlyDictionary<int, int> lucky)
    {
        ArgumentNullException.ThrowIfNull(lucky);
        if (!Wheel.IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
        }

        foreach (var (luckyNumber, multiplier) in lucky)
        {
            if (!Wheel.IsNumber(luckyNumber) || multiplier is < LeastMultiplier or > MostMultiplier)
            {
                throw new ArgumentOutOfRangeException(nameof(lucky), $"{luckyNumber}:{multiplier} is not a lucky number of Roulette C5.");
            }
        }

        return new RouletteLiveResult(number, lucky.ToFrozenDictionary());
    }

    /// <summary>
    /// The result <paramref name="raw"/> holds, or null when it is not one of this version's: anything but the one form above — a bare
    /// number, a number over 36 or with a leading zero, a key that is not <c>straight:N</c>, a lucky number repeated or keys out of ordinal
    /// order, a multiplier out of 30..1000, a space, a sign, a non-ASCII digit, a stray comma.
    /// </summary>
    public static RouletteLiveResult? TryRead(string? raw)
    {
        if (raw is null)
        {
            return null;
        }

        var bar = raw.IndexOf(Separator, StringComparison.Ordinal);
        if (bar < 0 || ReadNumber(raw.AsSpan(0, bar)) is not { } number || ReadLightning(raw.AsSpan(bar + 1)) is not { } lucky)
        {
            return null;
        }

        return new RouletteLiveResult(number, lucky);
    }

    /// <summary>
    /// The lucky numbers of a round as the core keeps them before the result (<c>LiveDealerRound.Lightning</c>, the part after <c>|</c>):
    /// number ⇒ multiplier, or null when <paramref name="lightning"/> is not in the one form. Empty for a round with none.
    /// </summary>
    public static IReadOnlyDictionary<int, int>? TryReadLightning(string? lightning) =>
        lightning is null ? null : ReadLightning(lightning.AsSpan());

    /// <summary>The one form of this result (what <see cref="TryRead"/> reads back).</summary>
    public string Write() => Number.ToString(CultureInfo.InvariantCulture) + Separator + WriteLightning(Lucky);

    /// <summary>Lucky numbers in the core's one form: <c>straight:N=M</c>, the keys in ordinal order, comma-joined; "" for none.</summary>
    public static string WriteLightning(IReadOnlyDictionary<int, int> lucky)
    {
        ArgumentNullException.ThrowIfNull(lucky);
        var text = new StringBuilder();
        foreach (var (key, multiplier) in lucky.Select(pair => (Key: KeyOf(pair.Key), pair.Value)).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (text.Length > 0)
            {
                text.Append(',');
            }

            text.Append(key).Append('=').Append(multiplier.ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>The key the upstream and the core give a lucky number: <c>straight:N</c>.</summary>
    public static string KeyOf(int number) => KeyPrefix + number.ToString(CultureInfo.InvariantCulture);

    private static FrozenDictionary<int, int>? ReadLightning(ReadOnlySpan<char> text)
    {
        var lucky = new Dictionary<int, int>();
        var previous = ReadOnlySpan<char>.Empty;
        while (!text.IsEmpty)
        {
            var comma = text.IndexOf(',');
            var pair = comma < 0 ? text : text[..comma];
            var equals = pair.IndexOf('=');
            if (equals < 0)
            {
                return null;
            }

            var key = pair[..equals];
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal)
                || ReadNumber(key[KeyPrefix.Length..]) is not { } luckyNumber
                || ReadWhole(pair[(equals + 1)..]) is not { } multiplier
                || multiplier is < LeastMultiplier or > MostMultiplier
                || (!previous.IsEmpty && previous.SequenceCompareTo(key) >= 0))
            {
                return null; // also a repeated key: not strictly after the one before
            }

            lucky[luckyNumber] = multiplier;
            previous = key;
            if (comma < 0)
            {
                break;
            }

            text = text[(comma + 1)..];
            if (text.IsEmpty)
            {
                return null; // a trailing comma
            }
        }

        return lucky.ToFrozenDictionary();
    }

    /// <summary>A pocket number: "0", or 1 to 36 with no leading zero.</summary>
    private static int? ReadNumber(ReadOnlySpan<char> text) =>
        ReadWhole(text) is { } value && Wheel.IsNumber(value) ? value : null;

    /// <summary>A whole number of one to four ASCII digits with no leading zero (bar "0" itself).</summary>
    private static int? ReadWhole(ReadOnlySpan<char> text)
    {
        if (text.Length is < 1 or > 4 || (text.Length > 1 && text[0] == '0'))
        {
            return null;
        }

        var value = 0;
        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                return null;
            }

            value = (value * 10) + (c - '0');
        }

        return value;
    }
}

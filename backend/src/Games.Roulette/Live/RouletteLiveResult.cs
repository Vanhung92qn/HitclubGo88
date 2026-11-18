using System.Collections.Frozen;
using System.Globalization;
using Platform.Core.Live;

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
    public const char Separator = LiveLightning.Separator;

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
    /// The result <paramref name="raw"/> holds, or null when it is not one of this version's. The core's one reader splits it and checks
    /// its form (<see cref="LiveLightning.TryRead"/>: the LAST <c>|</c>, the keys in ordinal order, no key twice, whole values, no space or
    /// stray comma); this version's rules then take only a number 0..36 with no leading zero, keys <c>straight:N</c> on such a number, and
    /// multipliers 30..1000 — anything else (a bare number, a number over 36, another key, a multiplier the guide does not print) is null.
    /// </summary>
    public static RouletteLiveResult? TryRead(string? raw) =>
        LiveLightning.TryRead(raw, out var result, out var entries) && ReadNumber(result.AsSpan()) is { } number && LuckyOf(entries) is { } lucky
            ? new RouletteLiveResult(number, lucky)
            : null;

    /// <summary>
    /// The lucky numbers of a round as the core keeps them before the result (<c>LiveDealerRound.Lightning</c>, the part after <c>|</c>):
    /// number ⇒ multiplier, or null when <paramref name="lightning"/> is not in the core's one form or names what this version cannot have.
    /// Empty for a round with none.
    /// </summary>
    public static IReadOnlyDictionary<int, int>? TryReadLightning(string? lightning) =>
        LiveLightning.TryReadLightning(lightning, out var entries) ? LuckyOf(entries) : null;

    /// <summary>The one form of this result (what <see cref="TryRead"/> reads back): the core's own composition.</summary>
    public string Write() => LiveLightning.Compose(Number.ToString(CultureInfo.InvariantCulture), WriteLightning(Lucky));

    /// <summary>Lucky numbers in the core's one form (<see cref="LiveLightning.Canonical"/>): <c>straight:N=M</c>, ordinal order; "" for none.</summary>
    public static string WriteLightning(IReadOnlyDictionary<int, int> lucky)
    {
        ArgumentNullException.ThrowIfNull(lucky);
        return LiveLightning.Canonical(lucky.Select(pair => new KeyValuePair<string, long>(KeyOf(pair.Key), pair.Value)))
            ?? throw new ArgumentOutOfRangeException(nameof(lucky), "These lucky numbers have no one form.");
    }

    /// <summary>The key the upstream and the core give a lucky number: <c>straight:N</c>.</summary>
    public static string KeyOf(int number) => KeyPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>This version's reading of a lightning the core has read: every key a <c>straight:N</c>, every multiplier 30..1000.</summary>
    private static FrozenDictionary<int, int>? LuckyOf(IReadOnlyList<KeyValuePair<string, int>> entries)
    {
        var lucky = new Dictionary<int, int>();
        foreach (var (key, multiplier) in entries)
        {
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal)
                || ReadNumber(key.AsSpan(KeyPrefix.Length)) is not { } luckyNumber
                || multiplier is < LeastMultiplier or > MostMultiplier
                || !lucky.TryAdd(luckyNumber, multiplier))
            {
                return null;
            }
        }

        return lucky.ToFrozenDictionary();
    }

    /// <summary>The problem codes of <see cref="Diagnose"/>: stable and ASCII (an admin page groups by them).</summary>
    public static class Problems
    {
        /// <summary>Nothing at all.</summary>
        public const string Empty = "empty";

        /// <summary>No <c>|</c>: a bare result, its lucky numbers unknown (a straight bet cannot be priced).</summary>
        public const string LightningMissing = "lightning-missing";

        /// <summary>What is before the last <c>|</c> is not a number written as the Dealer writes one (a sign, a space, a letter, a leading zero).</summary>
        public const string NotANumber = "not-a-number";

        /// <summary>A whole number, but not a pocket of the wheel (over 36).</summary>
        public const string NumberOutOfRange = "number-out-of-range";

        /// <summary>What follows the last <c>|</c> is not the core's one form of a lightning (order, a key twice, a value, a stray comma).</summary>
        public const string LightningUnreadable = "lightning-unreadable";

        /// <summary>A lucky entry whose key is not <c>straight:N</c> on a pocket of the wheel.</summary>
        public const string KeyNotStraight = "key-not-straight";

        /// <summary>A lucky multiplier the core keeps (1..10 000) but the page's guide does not print (30..1000).</summary>
        public const string MultiplierOutOfRange = "multiplier-out-of-range";
    }

    /// <summary>The longest detail a problem carries: a log line and an admin page, not the whole string.</summary>
    public const int MostDetailLength = 100;

    /// <summary>
    /// Why <paramref name="raw"/> is not a result of this version (live-core-12's <see cref="ILiveResultDiagnosis"/>): the first problem met,
    /// its code, words for the admin page and the part that did not read; null exactly when <see cref="TryRead"/> reads it. Pure, never
    /// throws.
    /// </summary>
    public static LiveResultProblem? Diagnose(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return Problem(Problems.Empty, "Kết quả rỗng", "");
        }

        var at = raw.LastIndexOf(Separator);
        if (at < 0)
        {
            return Problem(Problems.LightningMissing, "Kết quả không kèm hệ số số may mắn (thiếu dấu |): không định giá được cửa số đơn", raw);
        }

        var head = raw[..at];
        if (ReadNumber(head.AsSpan()) is null)
        {
            return ReadWhole(head.AsSpan()) is not null
                ? Problem(Problems.NumberOutOfRange, "Số bi ngoài 0–36", head)
                : Problem(Problems.NotANumber, "Số bi không phải số 0–36 viết chuẩn", head);
        }

        var tail = raw[(at + 1)..];
        if (!LiveLightning.TryReadLightning(tail, out var entries))
        {
            return Problem(Problems.LightningUnreadable, "Phần hệ số không đúng dạng của lõi (thứ tự khoá, khoá lặp, giá trị, dấu phẩy)", tail);
        }

        foreach (var (key, multiplier) in entries)
        {
            var entry = key + "=" + multiplier.ToString(CultureInfo.InvariantCulture);
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal) || ReadNumber(key.AsSpan(KeyPrefix.Length)) is null)
            {
                return Problem(Problems.KeyNotStraight, "Hệ số không thuộc cửa số đơn (straight:N, N 0–36)", entry);
            }

            if (multiplier is < LeastMultiplier or > MostMultiplier)
            {
                return Problem(Problems.MultiplierOutOfRange, "Hệ số ngoài 30–1000 mà trang in: ván hoàn, không trả theo đoán", entry);
            }
        }

        return null;
    }

    private static LiveResultProblem Problem(string code, string words, string detail) =>
        new(code, words, detail.Length <= MostDetailLength ? detail : detail[..MostDetailLength] + "…");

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

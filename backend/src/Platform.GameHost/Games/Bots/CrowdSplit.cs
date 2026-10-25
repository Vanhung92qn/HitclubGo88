using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// Who a round's crowd is, and the shares a pool chunk is shown as (P7c §6.1). It runs only where a chunk is WRITTEN: what it
/// decides is stored with the chunk (game.crowd_chunk) and never decided again — whatever this code becomes, a round already
/// played shows what was stored.
/// <list type="bullet">
/// <item>An identity is in the room for a shift (<see cref="ShiftMinutes"/>, staggered per identity, as a bot's session in
///   <see cref="BotPresence"/>) or out of it: the same names come back round after round, then the room changes.</item>
/// <item>An identity takes ONE side a round (a player's rule: OtherSide), drawn from the identity and the round.</item>
/// <item>A share keeps as many significant digits as a person's stake does (<see cref="DigitsPerMille"/>): round ones like
///   500K, typed ones like 121K, and — nearly half — down to the last coin, as an all-in of a balance is.</item>
/// </list>
/// </summary>
internal static class CrowdSplit
{
    /// <summary>How long an identity stays in, or out of, the room.</summary>
    public const int ShiftMinutes = BotPresence.SessionMinutes;

    /// <summary>
    /// The big names, per mille of the crowd's names (P7d; owner, 2026-10-16: the virtual big players race the real ones on
    /// the day's top): a fixed set, so it never shifts under a day's top nor under the other games' use of names.
    /// </summary>
    public const int BigNamesPerMille = 10;

    private const ulong BigSalt = 0x4249475F4E414D45UL;

    /// <summary>
    /// Whether <paramref name="identity"/> is one of the big names: a pure function of the id. A big name only ever shows
    /// in Tài Xỉu's big entries — never in a crowd chunk's shares, never at another game — so its session detail rows are
    /// exactly what the day's top adds up.
    /// </summary>
    public static bool IsBigName(long identity) => BotPresence.Mix((ulong)identity ^ BigSalt) % 1_000 < BigNamesPerMille;

    /// <summary>
    /// How many significant digits a person's stake keeps, per mille — measured on the old system's real Tài Xỉu MD5 players
    /// (27,861 bets of 423 accounts, 2026-09/10; aggregates only, no player copied): one, as 500K or 2M, 301; two, as 150K,
    /// 150; three, as 121K, 74; four 36; and five or more — down to the last coin, mostly an all-in of the balance — 439.
    /// </summary>
    public static readonly IReadOnlyList<(int Digits, int PerMille)> DigitsPerMille = [(1, 301), (2, 150), (3, 74), (4, 36), (int.MaxValue, 439)];

    /// <summary>How many repeat bets a chunk carries per newcomer, on average: a person bets a round more than once at times.</summary>
    public const double RepeatsPerNewcomer = 0.2;

    /// <summary>The spread of one share around a chunk's mean (a log-normal's sigma): most bets small, a few large.</summary>
    private const double Sigma = 1.0;

    /// <summary>The side <paramref name="identity"/> takes in <paramref name="roundId"/>: one side a round.</summary>
    public static Side SideOf(long identity, long roundId) =>
        (BotPresence.Mix(((ulong)identity * 0x9E3779B97F4A7C15UL) ^ ((ulong)roundId * 0xC2B2AE3D27D4EB4FUL)) & 1) == 0 ? Side.Tai : Side.Xiu;

    /// <summary>Whether <paramref name="identity"/> is in the room at <paramref name="at"/>, for a room as full as <paramref name="presence"/> (0 to 1).</summary>
    public static bool Present(long identity, DateTimeOffset at, double presence)
    {
        var shiftSeconds = ShiftMinutes * 60L;
        var offset = (long)(BotPresence.Mix((ulong)identity ^ 0x5DEECE66DUL) % (ulong)shiftSeconds);
        var shift = (at.ToUnixTimeSeconds() + offset) / shiftSeconds;
        var draw = BotPresence.Mix(((ulong)identity * 0xD6E8FEB86659FD93UL) ^ ((ulong)shift * 0x9E3779B97F4A7C15UL));
        return draw < presence * ulong.MaxValue;
    }

    /// <summary>
    /// The names <paramref name="side"/> of <paramref name="roundId"/> may show: the identities made before the round opened,
    /// in the room at its opening, that take that side — in the round's own order. Never a big name, whatever the list: a big
    /// name shows in its big entries only (<see cref="BigNames"/>).
    /// </summary>
    public static List<long> Names(IReadOnlyList<CrowdIdentity> identities, long roundId, Side side, DateTimeOffset opensAt, double presence) =>
        Cast(identities, roundId, side, opensAt, presence, big: false);

    /// <summary>
    /// The big names that may enter <paramref name="side"/> of <paramref name="roundId"/> (P7d): as <see cref="Names"/> — made
    /// before the round opened, in the room at its opening, on that side, in the round's own order — the big names only.
    /// </summary>
    public static List<long> BigNames(IReadOnlyList<CrowdIdentity> identities, long roundId, Side side, DateTimeOffset opensAt, double presence) =>
        Cast(identities, roundId, side, opensAt, presence, big: true);

    // The names of a side of the round, the big ones or the others.
    private static List<long> Cast(IReadOnlyList<CrowdIdentity> identities, long roundId, Side side, DateTimeOffset opensAt, double presence, bool big)
    {
        ArgumentNullException.ThrowIfNull(identities);
        var names = new List<(ulong Order, long Id)>();
        foreach (var identity in identities)
        {
            if (IsBigName(identity.Id) == big && identity.CreatedAt < opensAt && Present(identity.Id, opensAt, presence)
                && SideOf(identity.Id, roundId) == side)
            {
                names.Add((BotPresence.Mix(((ulong)identity.Id * 0xC2B2AE3D27D4EB4FUL) ^ (ulong)roundId), identity.Id));
            }
        }

        names.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Id.CompareTo(b.Id));
        return names.ConvertAll(name => name.Id);
    }

    /// <summary>
    /// One share around <paramref name="mean"/>: drawn log-normal (most bets small, a few large), then kept to as many
    /// significant digits as a person's stake would be (<see cref="DigitsPerMille"/>) — never under <paramref name="minimum"/>
    /// nor over <paramref name="shareMax"/>, and not piled up at the largest share either: a draw past it is drawn again below.
    /// </summary>
    public static long ShareAmount(double mean, long minimum, long shareMax, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var digits = Digits(random);
        var amount = 0L;
        // Drawn again while it shows other digits than chosen (104K kept to two is 100K, which shows one; 12,340 kept whole shows
        // four): the measure counts the digits a stake SHOWS. A few tries at most; what the last gives is kept.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var x = mean / Math.Exp(Sigma * Sigma / 2) * Math.Exp(Sigma * Gaussian(random));
            if (x >= shareMax)
            {
                x = shareMax * (0.6 + (0.4 * random.NextDouble()));
            }

            amount = Math.Max(Significant((long)Math.Round(x), digits, shareMax), minimum);
            if (digits == int.MaxValue ? Shown(amount) >= 5 : Shown(amount) == digits)
            {
                break;
            }
        }

        return amount;
    }

    /// <summary>How many significant digits <paramref name="amount"/> shows: 521,000 three, 1,234,567 seven.</summary>
    internal static int Shown(long amount)
    {
        var digits = 0;
        var trailing = true;
        for (var value = amount; value > 0; value /= 10)
        {
            trailing &= value % 10 == 0;
            if (!trailing)
            {
                digits++;
            }
        }

        return digits;
    }

    /// <summary>
    /// <paramref name="value"/> kept to <paramref name="digits"/> significant digits — rounded, or rounded down where rounding
    /// would pass <paramref name="limit"/>.
    /// </summary>
    internal static long Significant(long value, int digits, long limit)
    {
        var length = value <= 0 ? 1 : (int)Math.Floor(Math.Log10(value)) + 1;
        if (digits >= length)
        {
            return Math.Min(value, limit);
        }

        var unit = (long)Math.Pow(10, length - digits);
        var rounded = (value + (unit / 2)) / unit * unit;
        return rounded <= limit ? rounded : value / unit * unit;
    }

    private static int Digits(Random random)
    {
        var roll = random.Next(1_000);
        foreach (var (digits, perMille) in DigitsPerMille)
        {
            if (roll < perMille)
            {
                return digits;
            }

            roll -= perMille;
        }

        return int.MaxValue;
    }

    private static double Gaussian(Random random)
    {
        // Box–Muller: two uniforms in (0, 1] to one standard normal.
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}

/// <summary>
/// One side of a round as the crowd shows it, chunk after chunk: the names not shown yet, in the round's order, and those
/// shown — who a repeat bet comes from. A chunk is drawn first (<see cref="Draw"/>, nothing changed) and kept only once it
/// is written (<see cref="Keep"/>).
/// </summary>
internal sealed class CrowdCast(IReadOnlyList<long> fresh, IEnumerable<long> shown)
{
    private readonly List<long> _shown = [.. shown];
    private readonly HashSet<long> _shownSet = [.. shown];
    private int _next;

    /// <summary>The names this side has shown so far this round.</summary>
    public int ShownCount => _shown.Count;

    /// <summary>
    /// The shares of a chunk: <paramref name="newcomers"/> names shown for the first time and about a fifth as many repeat
    /// bets around <paramref name="baseAmount"/>; then, for <paramref name="counter"/>, more names — new ones first — betting
    /// larger stacks; shuffled, and kept only as far as <paramref name="headroom"/> allows. Null when nothing is left to show.
    /// Changes nothing (<see cref="Keep"/> does).
    /// </summary>
    public CrowdDraw? Draw(long baseAmount, int newcomers, long counter, long headroom, long shareMax, long minimum, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var next = _next;
        var ids = new List<long>();
        var amounts = new List<long>();

        var repeats = _shown.Count == 0 ? 0 : (int)Math.Round(newcomers * CrowdSplit.RepeatsPerNewcomer * (0.5 + random.NextDouble()));
        var baseNames = Take(newcomers, ref next, ids);
        baseNames += Repeat(repeats, random, ids);
        if (baseNames > 0 && baseAmount > 0)
        {
            var mean = (double)baseAmount / baseNames;
            for (var i = 0; i < baseNames; i++)
            {
                amounts.Add(CrowdSplit.ShareAmount(mean, minimum, shareMax, random));
            }
        }
        else
        {
            ids.Clear();
        }

        if (counter > 0)
        {
            // Bigger stacks than the base: the people who come in to take the lighter side.
            var mean = Math.Min(Math.Max(counter / 60.0, 3.0 * baseAmount / Math.Max(1, baseNames)), 0.7 * shareMax);
            var room = TaiXiuCrowdStore.MaxShares - ids.Count;
            var wanted = (int)Math.Min(room, Math.Max(1, Math.Round(counter / Math.Max(mean, 1))));
            var counterIds = new List<long>();
            var taken = Take(wanted, ref next, counterIds);
            taken += Repeat(wanted - taken, random, counterIds);
            foreach (var id in counterIds)
            {
                ids.Add(id);
                amounts.Add(CrowdSplit.ShareAmount(mean, minimum, shareMax, random));
            }
        }

        // Shuffled together (a chunk is a batch of people), then kept while the loss ceiling allows.
        for (var i = ids.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (ids[i], ids[j]) = (ids[j], ids[i]);
            (amounts[i], amounts[j]) = (amounts[j], amounts[i]);
        }

        var keptIds = new List<long>(ids.Count);
        var keptAmounts = new List<long>(ids.Count);
        var sum = 0L;
        for (var i = 0; i < ids.Count && keptIds.Count < TaiXiuCrowdStore.MaxShares; i++)
        {
            if (sum + amounts[i] <= headroom)
            {
                sum += amounts[i];
                keptIds.Add(ids[i]);
                keptAmounts.Add(amounts[i]);
            }
        }

        return keptIds.Count == 0 ? null : new CrowdDraw(new CrowdShares(keptIds, keptAmounts), next);
    }

    /// <summary>A drawn chunk was written: its names are shown, and the names it passed over are not drawn again this round.</summary>
    public void Keep(CrowdDraw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        _next = Math.Max(_next, draw.NextFresh);
        foreach (var id in draw.Shares.IdentityIds)
        {
            if (_shownSet.Add(id))
            {
                _shown.Add(id);
            }
        }
    }

    // New names from the front of the round's order, skipping any already shown (a round taken over mid-way).
    private int Take(int count, ref int next, List<long> into)
    {
        var taken = 0;
        while (taken < count && next < fresh.Count)
        {
            var id = fresh[next++];
            if (!_shownSet.Contains(id))
            {
                into.Add(id);
                taken++;
            }
        }

        return taken;
    }

    // Repeat bets by names shown before (none before the first).
    private int Repeat(int count, Random random, List<long> into)
    {
        if (_shown.Count == 0)
        {
            return 0;
        }

        for (var i = 0; i < count; i++)
        {
            into.Add(_shown[random.Next(_shown.Count)]);
        }

        return Math.Max(count, 0);
    }
}

/// <summary>A chunk drawn: its shares, and where the side's new names go on from once it is kept.</summary>
internal sealed record CrowdDraw(CrowdShares Shares, int NextFresh);

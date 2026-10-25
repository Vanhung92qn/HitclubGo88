using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>A big entry a round is planned to take: its side, when (from the opening), and its amount.</summary>
internal readonly record struct CrowdBigEntry(Side Side, TimeSpan At, long Amount);

/// <summary>
/// The big entries of a round (P7d; docs/THIET-KE-BOT-CHUNG.md §3.2): a few pool chunks a round, each ONE share of tens to
/// hundreds of millions under ONE big name (<see cref="CrowdSplit.IsBigName"/>) — a pool's real bet, its name and amount
/// written before it and before the dice as every chunk's, and counted in the pools' lean, so the round's loss ceiling bounds
/// the entries as it bounds the rest. PURE: the randomness is handed in; it never sees the dice nor anyone's bet.
/// <list type="bullet">
/// <item>How many: Poisson around <c>big_entries_peak</c> times the hour's share, both sides together, each entry on either
///   side alike; <c>big_entries_peak</c> 0 — the shipped default — none at all.</item>
/// <item>When: from <see cref="Margin"/> after the opening to <see cref="Margin"/> before the last <c>counter_quiet_ms</c> of
///   betting — never in the quiet window, so the other pool can still lean against an entry.</item>
/// <item>How much: <see cref="StakeFloor"/> and a person's stake on top of it, averaging about <c>big_stake_mean</c> and never
///   over <c>big_stake_max</c> (<see cref="Amount"/>).</item>
/// </list>
/// </summary>
internal static class CrowdBigPlan
{
    /// <summary>The least a big entry stakes: 50 million, the bound V026 holds <c>big_stake_mean</c> to from below.</summary>
    public const long StakeFloor = 50_000_000;

    /// <summary>
    /// The least mean of an entry's part above <see cref="StakeFloor"/>: a <c>big_stake_mean</c> at the floor (V026 allows it)
    /// still puts a person's digits on top of it — about a million — never the floor itself every time.
    /// </summary>
    public const long LeastAboveFloor = 1_000_000;

    /// <summary>No entry comes earlier than this after the opening, nor later than this before the quiet window.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(3);

    /// <summary>A round's big entries at local <paramref name="hour"/>, in time order: none when the entries are off.</summary>
    public static IReadOnlyList<CrowdBigEntry> ForRound(CrowdSettings settings, int hour, TimeSpan betting, Random random)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);

        var mean = settings.BigEntriesPeak * (settings.HourlyPercent[hour] / 100.0);
        var latest = betting - TimeSpan.FromMilliseconds(settings.CounterQuietMs) - Margin;
        if (mean <= 0 || latest < Margin)
        {
            return [];
        }

        var entries = new List<CrowdBigEntry>();
        for (var count = Poisson(mean, random); count > 0; count--)
        {
            var side = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
            var at = Margin + ((latest - Margin) * random.NextDouble());
            entries.Add(new CrowdBigEntry(side, at, Amount(settings, random)));
        }

        entries.Sort((a, b) => a.At.CompareTo(b.At));
        return entries;
    }

    /// <summary>
    /// An entry's amount: <see cref="StakeFloor"/> and, on top of that round 50 million, a part drawn as a person's stake
    /// (<see cref="CrowdSplit.ShareAmount"/>, its digits the person's) around <c>big_stake_mean</c> − the floor and at most
    /// <c>big_stake_max</c> − the floor — so the amounts average about <c>big_stake_mean</c>, none sits on the floor and none
    /// passes the most. The average holds while the part's mean is a third of its room or less; nearer the most it falls
    /// short, as draws past the most are drawn again below it. A <c>big_stake_mean</c> within <see cref="LeastAboveFloor"/> of
    /// the floor draws the part around that much; a <c>big_stake_max</c> at the floor leaves the floor, the one amount there is.
    /// </summary>
    public static long Amount(CrowdSettings settings, Random random)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);

        var room = settings.BigStakeMax - StakeFloor;
        if (room <= 0)
        {
            return StakeFloor;
        }

        return StakeFloor + CrowdSplit.ShareAmount(Math.Max(settings.BigStakeMean - StakeFloor, LeastAboveFloor), 1, room, random);
    }

    /// <summary>
    /// The one share <paramref name="entry"/> is written as, under <paramref name="name"/> — or null when it does not fit in
    /// what the loss ceiling leaves the pools as the round stands (<see cref="CrowdStanding.Headroom"/>): an entry past it is
    /// skipped, never made smaller.
    /// </summary>
    public static CrowdShares? Shares(CrowdBigEntry entry, long name, CrowdStanding standing, long counterCap)
    {
        ArgumentNullException.ThrowIfNull(standing);
        return entry.Amount <= standing.Headroom(entry.Side, counterCap) ? new CrowdShares([name], [entry.Amount]) { Big = true } : null;
    }

    // Knuth's draw, a uniform a step: a round's mean is 20 at the most (V026's bound on big_entries_peak).
    private static int Poisson(double mean, Random random)
    {
        var limit = Math.Exp(-mean);
        var count = 0;
        for (var product = random.NextDouble(); product > limit; product *= random.NextDouble())
        {
            count++;
        }

        return count;
    }
}

/// <summary>
/// The big names a round's entries are written under: each side's, in the round's own order (<see cref="CrowdSplit.BigNames"/>),
/// and those that have entered — a big name enters a round once at the most, a round taken over mid-way included.
/// </summary>
internal sealed class CrowdBigCast(IReadOnlyList<long> tai, IReadOnlyList<long> xiu, IEnumerable<long> entered)
{
    private readonly HashSet<long> _entered = [.. entered];

    /// <summary>The next big name of <paramref name="side"/> that has not entered the round; null when none is left.</summary>
    public long? Next(Side side)
    {
        foreach (var name in side == Side.Tai ? tai : xiu)
        {
            if (!_entered.Contains(name))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>An entry was written under <paramref name="name"/>: it has entered the round.</summary>
    public void Enter(long name) => _entered.Add(name);
}

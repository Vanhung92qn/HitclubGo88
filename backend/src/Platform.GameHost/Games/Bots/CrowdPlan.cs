using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>One chunk a side of a round is planned to bet: when (from the opening), its base amount, and how many names it shows for the first time.</summary>
internal readonly record struct CrowdSlot(Side Side, TimeSpan At, long BaseAmount, int Newcomers);

/// <summary>A round's crowd: how many names each side shows, and the chunks that carry them, in time order.</summary>
internal sealed record CrowdRoundPlan(int TaiBettors, int XiuBettors, IReadOnlyList<CrowdSlot> Slots);

/// <summary>
/// The crowd's plan of a round and its leaning against the room (P7c §5, §5.1), from the game's settings (game.crowd_settings,
/// read at every round). PURE: the randomness is handed in. It never sees the dice nor anyone's bet — only the hour, the
/// settings, and, for the leaning, the two sides' totals every player sees.
/// </summary>
internal static class CrowdPlan
{
    /// <summary>The last chunk of each side lands between these two times before betting closes (§5: 1–2 s).</summary>
    public static readonly TimeSpan LastChunkEarliest = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan LastChunkLatest = TimeSpan.FromSeconds(1);

    /// <summary>The noise on a chunk's leaning (§5.1): it closes a share of the room's lean, never the same share twice.</summary>
    public const double CounterNoiseLow = 0.7;

    public const double CounterNoiseHigh = 1.3;

    /// <summary>
    /// The face bots' part of the room's names, per cent: one <c>peak_bettors</c> is the whole room's (owner, 2026-10-13: one
    /// set of knobs for every bot of the game), the face bots — who chat, rank and take seats — a few of it, the crowd the rest.
    /// With the face bots off (<c>TaiXiu:Bots:Enabled</c>), the crowd takes every name (docs/THIET-KE-BOT-CHUNG.md §3.2).
    /// </summary>
    public const int FaceSharePercent = 5;

    /// <summary>The share of all bettors on Tài: drawn per round between these, so a round's two sides are rarely even.</summary>
    private const double TaiShareLow = 0.42;

    private const double TaiShareHigh = 0.58;

    /// <summary>
    /// A round's plan at local <paramref name="hour"/>: the names of both sides (the peak's share of that hour, ± the jitter;
    /// all of them, or all but the face bots' part when <paramref name="faceBots"/> run), each side's base stake likewise,
    /// spread over chunks one every <c>chunk_ms</c> ± 20 % — money and names coming in more and more towards the close — the
    /// last of each side 1–2 s before betting closes.
    /// </summary>
    public static CrowdRoundPlan ForRound(CrowdSettings settings, int hour, TimeSpan betting, bool faceBots, Random random)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);

        var share = settings.HourlyPercent[hour] / 100.0;
        var crowdPercent = faceBots ? 100 - FaceSharePercent : 100;
        var bettors = (int)Math.Round(RoomNames(settings, hour, random) * crowdPercent / 100.0);
        var taiBettors = (int)Math.Round(bettors * (TaiShareLow + (random.NextDouble() * (TaiShareHigh - TaiShareLow))));
        var xiuBettors = bettors - taiBettors;

        var slots = new List<CrowdSlot>();
        foreach (var side in (Side[])[Side.Tai, Side.Xiu])
        {
            var stake = (long)Math.Round(settings.PeakStake * share * Jitter(settings.JitterPercent, random));
            slots.AddRange(SideSlots(side, stake, side == Side.Tai ? taiBettors : xiuBettors, settings.ChunkMs, betting, random));
        }

        slots.Sort((a, b) => a.At.CompareTo(b.At));
        return new CrowdRoundPlan(taiBettors, xiuBettors, slots);
    }

    /// <summary>How many face bots a round of the room wants at <paramref name="hour"/>: their part of its names, ± the jitter.</summary>
    public static int FaceBettors(CrowdSettings settings, int hour, Random random)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return (int)Math.Round(RoomNames(settings, hour, random) * FaceSharePercent / 100.0);
    }

    /// <summary>
    /// What a crowd name stakes in a round on average — a side's base over its shares, its names and their repeat bets; the
    /// hour cancels out — and what a regular face bot stakes (BotPersonas.HumanStake): the room's money is one knob.
    /// </summary>
    public static long MeanShare(CrowdSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.PeakBettors <= 0 ? 0 : (long)(2.0 * settings.PeakStake / (settings.PeakBettors * (1 + CrowdSplit.RepeatsPerNewcomer)));
    }

    /// <summary>
    /// What a chunk of <paramref name="side"/> adds to lean against the room (§5.1, the owner's "bơm từ từ"): only on the
    /// lighter side, never in the last <c>counter_quiet_ms</c> of betting, <c>counter_percent</c>% of the room's lean times
    /// <paramref name="noise"/> — never more than the lean itself — and at most <c>counter_step_max</c>. The loss ceiling is
    /// not applied here: the chunk's writer clamps everything to it (<see cref="CrowdStanding.Headroom"/>).
    /// </summary>
    public static long Counter(long taiStake, long xiuStake, Side side, TimeSpan untilClose, CrowdSettings settings, double noise)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var lean = taiStake - xiuStake;
        var lighter = lean > 0 ? Side.Xiu : Side.Tai;
        if (lean == 0 || side != lighter || untilClose <= TimeSpan.FromMilliseconds(settings.CounterQuietMs))
        {
            return 0;
        }

        var gap = Math.Abs(lean);
        var wanted = (long)Math.Min(gap, gap * (settings.CounterPercent / 100.0) * noise);
        return Math.Min(wanted, settings.CounterStepMax);
    }

    /// <summary>
    /// <paramref name="total"/> spread over <paramref name="weights"/> in whole units, the remainders handed out largest first:
    /// the parts add up to <paramref name="total"/> exactly.
    /// </summary>
    internal static long[] Spread(long total, IReadOnlyList<double> weights)
    {
        var parts = new long[weights.Count];
        var sum = weights.Sum();
        if (total <= 0 || sum <= 0)
        {
            return parts;
        }

        var remainders = new (double Remainder, int Index)[weights.Count];
        var given = 0L;
        for (var i = 0; i < parts.Length; i++)
        {
            var exact = total * (weights[i] / sum);
            parts[i] = (long)Math.Floor(exact);
            given += parts[i];
            remainders[i] = (exact - parts[i], i);
        }

        foreach (var (_, index) in remainders.OrderByDescending(r => r.Remainder).ThenBy(r => r.Index).Take((int)(total - given)))
        {
            parts[index]++;
        }

        return parts;
    }

    private static IEnumerable<CrowdSlot> SideSlots(Side side, long stake, int bettors, int chunkMs, TimeSpan betting, Random random)
    {
        var period = TimeSpan.FromMilliseconds(chunkMs);
        var last = betting - LastChunkLatest - TimeSpan.FromMilliseconds(random.Next((int)(LastChunkEarliest - LastChunkLatest).TotalMilliseconds + 1));

        // The first chunk a moment after the opening — Xỉu's half a period after Tài's, so the two sides do not land together —
        // then one every period ± 20 %, and the last at its own time.
        var times = new List<TimeSpan>();
        var at = TimeSpan.FromMilliseconds(500 + random.Next(2_000)) + (side == Side.Xiu ? period / 2 : TimeSpan.Zero);
        while (at < last - TimeSpan.FromMilliseconds(500))
        {
            times.Add(at);
            at += period * (0.8 + (random.NextDouble() * 0.4));
        }

        times.Add(last);

        // Money and names come in more and more towards the close, as in a real room: a weight rising from 0.6 to 1.4, with noise.
        var weights = new double[times.Count];
        for (var k = 0; k < weights.Length; k++)
        {
            var ramp = weights.Length == 1 ? 1.0 : 0.6 + (0.8 * k / (weights.Length - 1));
            weights[k] = ramp * (0.75 + (random.NextDouble() * 0.5));
        }

        var amounts = Spread(stake, weights);
        var newcomers = Spread(bettors, weights);
        for (var k = 0; k < times.Count; k++)
        {
            yield return new CrowdSlot(side, times[k], amounts[k], (int)newcomers[k]);
        }
    }

    // The room's names at the hour, ± the jitter: face bots and crowd together.
    private static double RoomNames(CrowdSettings settings, int hour, Random random) =>
        settings.PeakBettors * (settings.HourlyPercent[hour] / 100.0) * Jitter(settings.JitterPercent, random);

    private static double Jitter(short percent, Random random) => 1 + (((random.NextDouble() * 2) - 1) * percent / 100.0);
}

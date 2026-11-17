using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>One chip a guest is shown putting down: a gate, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct RongHoLiveGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record RongHoLiveVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<RongHoLiveGuestBet> Bets)
{
    /// <summary>The guests' money on each gate and how many have put any down, <paramref name="elapsed"/> into the betting.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(TimeSpan elapsed)
    {
        var totals = new Dictionary<short, long>();
        var players = new HashSet<long>();
        foreach (var bet in Bets)
        {
            if (bet.At <= elapsed)
            {
                totals[bet.Gate] = totals.GetValueOrDefault(bet.Gate) + bet.Amount;
                players.Add(bet.PlayerId);
            }
        }

        return (totals, players.Count);
    }
}

/// <summary>
/// Draws a round of Rồng Hổ Live's virtual table (docs/THIET-KE-RONG-HO-LIVE.md §4.5; the owner's R6, 2026-11-17: our players and the lane's
/// virtual bots, never the upstream's numbers). Pure: the same Dealer round and guests give the same round on every host — its draws are seeded
/// by the round's number (<see cref="Random"/>: no money depends on them). How often a guest bets is this version's (<see cref="BetChance"/>);
/// how many entries and along which ramp of the betting time are the family's measured table (<see cref="RongHoLiveShape"/>); the gates are this version's four (<see cref="GateWeights"/>,
/// the owner's R6: Rồng and Hổ ~45 % each, Hoà ~8 %, Hoà đồng hoa ~2 %), the amounts the live page's chips (<see cref="Chips"/>, as Bầu Cua
/// Live's — a proposal). Every chip is down by <see cref="LastShare"/> of the betting time: none is ever shown after our close.
/// </summary>
internal static class RongHoLiveVirtualPlan
{
    /// <summary>The page's chips a guest puts down and how often (r002/C5_RHLDefine.ts:62-73): a proposal, Bầu Cua Live's.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(10_000, 600), (50_000, 220), (100_000, 120), (500_000, 40), (1_000_000, 15), (5_000_000, 5)];

    /// <summary>The gate of one entry, per thousand, by gate − 1: Rồng, Hổ, Hoà, Hoà đồng hoa (the owner's R6).</summary>
    public static readonly IReadOnlyList<int> GateWeights = [450, 450, 80, 20];

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    /// <summary>How often a guest at the table bets a round: 9 in 10, as the other live pages' (the owner's 7th note of 2026-11-17, every C5
    /// game: the page's count is of those who put chips down). Not <see cref="RongHoLiveShape.BetChance"/>: that is Rồng Hổ 507's measured
    /// table, which stays as it is.</summary>
    public const double BetChance = 0.9;

    private const ulong BetSalt = 0x20C0_0A00_0000_0320UL;

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static RongHoLiveVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<RongHoBot> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<RongHoLiveGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new RongHoLiveVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            var entries = Pick(RongHoLiveShape.EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * RongHoLiveShape.TimeOf(random.NextDouble())));
                var gate = (short)(PickIndex(GateWeights, random) + 1);
                bets.Add(new RongHoLiveGuestBet(guest.PlayerId, gate, Pick(Chips, random), at));
            }
        }

        return new RongHoLiveVirtualRound(sessionId, window, bets);
    }

    private static int Seed(long sessionId, long playerId)
    {
        var x = unchecked((ulong)sessionId * 0x9E37_79B9_7F4A_7C15UL ^ (ulong)playerId * 0xC2B2_AE3D_27D4_EB4FUL ^ BetSalt);
        x ^= x >> 33;
        x = unchecked(x * 0xFF51_AFD7_ED55_8CCDUL);
        x ^= x >> 33;
        return unchecked((int)x);
    }

    private static T Pick<T>(IReadOnlyList<(T Value, int Weight)> weighted, Random random)
    {
        var roll = random.Next(weighted.Sum(entry => entry.Weight));
        foreach (var (value, weight) in weighted)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        return weighted[^1].Value;
    }

    private static int PickIndex(IReadOnlyList<int> weights, Random random)
    {
        var roll = random.Next(weights.Sum());
        for (var i = 0; i < weights.Count; i++)
        {
            if (roll < weights[i])
            {
                return i;
            }

            roll -= weights[i];
        }

        return weights.Count - 1;
    }
}

/// <summary>Rồng Hổ Live's virtual table on this host: the plan of our newest round, drawn once and shared by every page (§4.5). Off ⇒ nothing.</summary>
internal sealed class RongHoLiveVirtualTable(RongHoLiveCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private long _roundId = -1;
    private RongHoLiveVirtualRound? _round;

    /// <summary>The guests' money on each gate of <paramref name="round"/> and their number as shown at <paramref name="now"/>; none while off.</summary>
    public (IReadOnlyDictionary<short, long> Totals, int Players) ShownAt(LiveBetRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (PlanOf(round) is not { } plan)
        {
            return (new Dictionary<short, long>(), 0);
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>The plan of <paramref name="round"/>, the one every page is shown and the guests' chat speaks of; none while off.</summary>
    public RongHoLiveVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots; its guests bet as often as they say when the round is drawn
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        var settings = knobs?.Now(global::Games.RongHo.Live.RongHoLiveRules.Id);
        if (!crowd.Enabled || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (_roundId != round.Id || _round is null)
            {
                _round = RongHoLiveVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(round.OpensAt),
                    LiveBotKnobs.BetChance(settings, RongHoLiveVirtualPlan.BetChance));
                _roundId = round.Id;
            }

            return _round;
        }
    }
}

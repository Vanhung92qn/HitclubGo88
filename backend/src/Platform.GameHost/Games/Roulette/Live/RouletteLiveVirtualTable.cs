using Games.Roulette;
using Games.Roulette.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>One chip a guest is shown putting down: a gate, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct RouletteLiveGuestBet(long PlayerId, short Gate, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record RouletteLiveVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<RouletteLiveGuestBet> Bets)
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
/// Draws a round of Roulette C5's virtual table (docs/THIET-KE-ROULETTE-C5.md §7; the owner: our players and the lane's virtual guests, never
/// the upstream's numbers). Pure: the same Dealer round and guests give the same round on every host — its draws are seeded by the round's
/// number (<see cref="Random"/>: no money depends on them). A guest bets 9 rounds in 10 (<see cref="BetChance"/>, the C5 pages'), one to four
/// chips a round, spread as people spread them on a roulette table (<see cref="FamilyWeights"/>, a proposal: no live table was measured):
/// mostly the even-money gates, then the dozens and columns, a few single numbers and a few other inside bets — and never both sides of an
/// even-money pair in one round. The amounts are the page's chips (<see cref="Chips"/>). Every chip is down by <see cref="LastShare"/> of the
/// betting time: none is ever shown after our close.
/// </summary>
internal static class RouletteLiveVirtualPlan
{
    /// <summary>The page's chips a guest puts down and how often (r000/C5RoulletDataManager.ts:158, the chips in the scene): a proposal.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> Chips =
        [(10_000, 560), (20_000, 120), (50_000, 160), (100_000, 90), (500_000, 50), (1_000_000, 15), (5_000_000, 5)];

    /// <summary>Which kind of gate a chip goes on, by weight: even money 45, dozens and columns 25, single numbers 18, other inside 12.</summary>
    public static readonly IReadOnlyList<(RouletteGateFamily Family, int Weight)> FamilyWeights =
        [(RouletteGateFamily.EvenMoney, 45), (RouletteGateFamily.TwoToOne, 25), (RouletteGateFamily.Straight, 18), (RouletteGateFamily.Inside, 12)];

    /// <summary>How many chips a betting guest puts down a round.</summary>
    public static readonly IReadOnlyList<(int Chips, int Weight)> ChipsARound = [(1, 35), (2, 35), (3, 20), (4, 10)];

    /// <summary>How often a guest at the table bets a round: 9 in 10, as every C5 page's (the owner's 7th note of 2026-11-17).</summary>
    public const double BetChance = 0.9;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x0435_BE7C_0000_0435UL;
    private const ulong SideSalt = 0x0435_51DE_0000_0435UL;

    /// <summary>The three even-money pairs, each [the first side, the other].</summary>
    private static readonly short[][] EvenPairs = [[Named("red"), Named("black")], [Named("odd"), Named("even")], [Named("low"), Named("high")]];

    private static readonly short[] TwoToOne = [.. GatesOf(GateGroup.Dozen, GateGroup.Column)];

    private static readonly short[] Inside = [.. GatesOf(GateGroup.Split, GateGroup.Street, GateGroup.Corner, GateGroup.Line)];

    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static RouletteLiveVirtualRound ForRound(long sessionId, TimeSpan window, IReadOnlyList<RouletteLiveGuest> guests, double betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<RouletteLiveGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new RouletteLiveVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(sessionId, guest.PlayerId, BetSalt));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            // The guest's side of each even-money pair this round: one, never both.
            var sides = new Random(Seed(sessionId, guest.PlayerId, SideSalt));
            var side = new[] { sides.Next(2), sides.Next(2), sides.Next(2) };
            var chips = Pick(ChipsARound, random);
            for (var i = 0; i < chips; i++)
            {
                var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.6)));
                bets.Add(new RouletteLiveGuestBet(guest.PlayerId, GateOf(Pick(FamilyWeights, random), side, random), Pick(Chips, random), at));
            }
        }

        return new RouletteLiveVirtualRound(sessionId, window, bets);
    }

    /// <summary>A gate of <paramref name="family"/>: an even-money one on the guest's side of a pair this round, the rest at random.</summary>
    private static short GateOf(RouletteGateFamily family, int[] side, Random random)
    {
        switch (family)
        {
            case RouletteGateFamily.EvenMoney:
                var pair = random.Next(EvenPairs.Length);
                return EvenPairs[pair][side[pair]];

            case RouletteGateFamily.TwoToOne:
                return TwoToOne[random.Next(TwoToOne.Length)];

            case RouletteGateFamily.Straight:
                return RouletteLiveGates.StraightOf(random.Next(Wheel.Pockets));

            default:
                return Inside[random.Next(Inside.Length)];
        }
    }

    private static short Named(string name) =>
        RouletteLiveGates.TryGateOf(name, out var gate) ? gate : throw new InvalidOperationException($"No gate {name}.");

    private static IEnumerable<short> GatesOf(params GateGroup[] groups) =>
        RouletteLiveGates.All.Where(gate => groups.Contains(RouletteLiveGates.InfoOf(gate).Group));

    private static int Seed(long sessionId, long playerId, ulong salt)
    {
        var x = unchecked((ulong)sessionId * 0x9E37_79B9_7F4A_7C15UL ^ (ulong)playerId * 0xC2B2_AE3D_27D4_EB4FUL ^ salt);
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
}

/// <summary>
/// Roulette C5's virtual table on this host: the plan of our newest round, drawn once and shared by every page. Off ⇒ nothing; nothing either
/// while the bot settings hide the game's bots, and its guests bet as often as they say when the round is drawn (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
/// </summary>
internal sealed class RouletteLiveVirtualTable(RouletteLiveCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private long _roundId = -1;
    private RouletteLiveVirtualRound? _round;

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
    public RouletteLiveVirtualRound? PlanOf(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var settings = knobs?.Now(RouletteLiveRules.Id);
        if (!crowd.Enabled || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (_roundId != round.Id || _round is null)
            {
                _round = RouletteLiveVirtualPlan.ForRound(
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(round.OpensAt),
                    LiveBotKnobs.BetChance(settings, RouletteLiveVirtualPlan.BetChance));
                _roundId = round.Id;
            }

            return _round;
        }
    }
}

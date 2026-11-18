using Games.Roulette;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Roulette;

namespace Platform.GameHost.Games.Roulette;

/// <summary>What the virtual table shows bet in one frame of a round's betting time — what one <c>tbr</c> tells of it.</summary>
/// <param name="Crowd">The crowd's new money by gate, whole coins: one flight from the crowd each.</param>
/// <param name="Guests">The guests' new bets, under their ids: each flies from its seat, or from the crowd when it has none.</param>
internal sealed record RouletteVirtualFrame(IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedBet> Guests);

/// <summary>
/// A round of the virtual table (<see cref="RouletteVirtualPlan.ForRound"/>): who is at the table, in the order they sit, and
/// what is shown bet in each <paramref name="Frame"/> of the betting time — frame k is what was bet in [k, k + 1) frames
/// after betting opened, told once it is over. The guests' bets are numbered in the order they are told.
/// </summary>
/// <param name="Guests">The crowd's names at the table, in seating order: the richest first.</param>
internal sealed record RouletteVirtualRound(long RoundId, TimeSpan Frame, IReadOnlyList<RouletteCrowdName> Guests, IReadOnlyList<RouletteVirtualFrame> Frames);

/// <summary>
/// Draws a round of Roulette 3D's virtual table (docs/THIET-KE-ROULETTE.md §4.14) — Baccarat's plan on 157 gates. Pure: the same round, guests, fullness, seats, hot numbers and guests' money give the same
/// round, on every host; no clock, no database, no ledger. Its draws come from seeds derived from the round's id (<see cref="Random"/>: no money depends on them). The shape is
/// <see cref="RouletteVirtualShape"/>'s:
/// <list type="bullet">
/// <item><b>Guests:</b> as Baccarat's: they sit the richest first, so nobody left standing in the players list holds more than a seat.</item>
/// <item><b>Seated guests:</b> bet most rounds, a few entries a round, outside bets more than inside — never both sides of an even-money pair —; never past their money down to the richest left standing, nor to
///   the least a guest holds, nor past a gate's limit. A guest never cancels: the table's money never goes back.</item>
/// <item><b>The crowd</b> ("a"): every even-money and 2:1 gate each round, and a few numbers (leaning to the hot ones) and inside bets, its money around the family's median times the fullness, in flights spread
///   over the betting time, the money ramping up to the close, each flight a sum of chips.</item>
/// </list>
/// </summary>
internal static class RouletteVirtualPlan
{
    /// <summary>The share of the live rate of crowd flights the virtual table flies: Sicbo's two thirds (owner, 2026-10-13: "hạ nhẹ số lượng hiệu ứng chip bay vào").</summary>
    public const double FlightShare = 2.0 / 3;

    /// <summary>The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: Sicbo's live flights' 1.2.</summary>
    public const double FlightSpread = 1.2;

    private const ulong SeatSalt = 0x3959_5EA7_0000_0002UL;
    private const ulong JackpotSalt = 0x3959_50B0_0000_0004UL;

    /// <summary>The most names that share a pop on a number no seated guest is on.</summary>
    private const int MostSharing = 4;

    private const ulong CrowdSalt = 0x3959_C20D_0000_0003UL;

    /// <summary>
    /// The round <paramref name="roundId"/> as the virtual table shows it: <paramref name="guests"/> at the table, its frames
    /// over a betting time of <paramref name="window"/>. <paramref name="fullness"/> is how full the table is, 1 at the evening
    /// peak (the audience's share of its peak): it scales the crowd's money and its flights. <paramref name="seats"/> are the
    /// seats the guests take beside the players at the table (RouletteRoom.SeatsFor), <paramref name="standingPlayersMoney"/>
    /// the most a player left standing holds, <paramref name="limits"/> each gate's limit, <paramref name="hot"/> the table's hot numbers. <paramref name="moneyOf"/> is a
    /// guest's money now: the guests sit by it, the richest first (ties: the lower id).
    /// </summary>
    public static RouletteVirtualRound ForRound(
        long roundId,
        TimeSpan window,
        TimeSpan frame,
        IReadOnlyList<RouletteCrowdName> guests,
        double fullness,
        int seats,
        long standingPlayersMoney,
        GateLimits limits,
        IReadOnlyList<int> hot,
        Func<long, long> moneyOf,
        int betPercent = RouletteVirtualShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(hot);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(moneyOf);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seats, RouletteRoom.SeatCount);
        if (!(fullness > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(fullness), fullness, "A table is fuller than empty.");
        }

        var frames = FramesOf(window, frame);
        List<RouletteCrowdName> richestFirst = [.. guests.OrderByDescending(guest => moneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId)];
        var crowd = new Dictionary<int, long>[frames];
        var seated = new List<PlacedBet>[frames];
        for (var k = 0; k < frames; k++)
        {
            crowd[k] = [];
            seated[k] = [];
        }

        PlanSeats(roundId, richestFirst, Math.Min(seats, richestFirst.Count), standingPlayersMoney, frames, limits, moneyOf, seated, betPercent);
        PlanCrowd(roundId, window, frames, fullness, hot, crowd);

        // The guests' bets numbered in the order they are told: frame by frame, the guests' in seating order.
        long betId = 0;
        var told = new RouletteVirtualFrame[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = new RouletteVirtualFrame(crowd[k], [.. seated[k].Select(bet => bet with { BetId = ++betId })]);
        }

        return new RouletteVirtualRound(roundId, frame, richestFirst, told);
    }

    /// <summary>
    /// What a round shows staked by its close (every frame: it all adds to the pool, as the players' stakes do), and who shares a pop on each number's straight gate: the seated guests the round shows on it; on a number none of
    /// them is on, a few of the round's guests chosen from its id, as the crowd's chips on that number or a chip of the table's, since the names of "a" are nobody's. The players see the share only in the jackpot's history.
    /// </summary>
    public static JackpotClose ShownToTheClose(RouletteVirtualRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var crowd = new Dictionary<int, long>();
        var seated = new Dictionary<int, Dictionary<long, long>>();
        long staked = 0;
        foreach (var frame in round.Frames)
        {
            foreach (var (gate, amount) in frame.Crowd)
            {
                crowd[gate] = crowd.GetValueOrDefault(gate) + amount;
                staked += amount;
            }

            foreach (var bet in frame.Guests)
            {
                staked += bet.Amount;
                if (!seated.TryGetValue(bet.GateId, out var names))
                {
                    seated[bet.GateId] = names = [];
                }

                names[bet.PlayerId] = names.GetValueOrDefault(bet.PlayerId) + bet.Amount;
            }
        }

        var displayNames = round.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        var byGate = new Dictionary<int, IReadOnlyList<JackpotStake>>();
        if (round.Guests.Count > 0)
        {
            for (var number = 0; number < Wheel.Pockets; number++)
            {
                var gate = Gates.StraightOf(number);
                if (seated.TryGetValue(gate, out var on))
                {
                    byGate[gate] = [.. on.OrderBy(guest => guest.Key).Select(guest => new JackpotStake(guest.Key, displayNames[guest.Key], guest.Value))];
                    continue;
                }

                var random = new Random(Seed(round.RoundId, JackpotSalt, gate));
                var count = Math.Min(round.Guests.Count, 1 + random.Next(MostSharing));
                var amount = Math.Max(RoundChip, crowd.GetValueOrDefault(gate) / count / RouletteChips.Smallest * RouletteChips.Smallest);
                var drawn = new HashSet<long>();
                while (drawn.Count < count)
                {
                    drawn.Add(round.Guests[random.Next(round.Guests.Count)].PlayerId);
                }

                byGate[gate] = [.. drawn.Order().Select(guest => new JackpotStake(guest, displayNames[guest], amount))];
            }
        }

        return new JackpotClose(staked, byGate);
    }

    /// <summary>
    /// The frames of a betting time: as many as fit, less the last — told at the close it would never fly (the narrator's
    /// last <c>tbr</c> comes a frame before it).
    /// </summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => Math.Max(1, (int)(window / frame) - 1);

    // The guests who sit — the richest, `sitting` of them — bet as a seat does, each from its own seed, never below the money
    // of the richest left standing — a guest, who bets nothing, or a player (`standingPlayersMoney`) — nor below the least a
    // guest holds: nobody in the players list is shown richer than a seated guest, through the betting and after it.
    private static void PlanSeats(
        long roundId,
        List<RouletteCrowdName> guests,
        int sitting,
        long standingPlayersMoney,
        int frames,
        GateLimits limits,
        Func<long, long> moneyOf,
        List<PlacedBet>[] seated,
        int betPercent)
    {
        var floor = Math.Max(
            Math.Max(RouletteVirtualTable.LeastMoney, standingPlayersMoney), sitting < guests.Count ? moneyOf(guests[sitting].PlayerId) : 0);
        foreach (var guest in guests.Take(sitting))
        {
            var random = new Random(Seed(roundId, SeatSalt, guest.PlayerId));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var entries = (int)Math.Round(RouletteVirtualShape.SeatEntriesMedian * Math.Exp(RouletteVirtualShape.SeatEntriesSpread * Normal(random)));
            var available = moneyOf(guest.PlayerId) - floor;
            var held = new Dictionary<int, long>();
            foreach (var frame in DistinctFrames(Math.Clamp(entries, 1, Math.Min(RouletteVirtualShape.SeatEntriesMost, frames)), frames, random))
            {
                var entry = new List<int>();
                var gates = 1 + Pick(RouletteVirtualShape.SeatGatesAnEntry, random);
                for (var i = 0; i < gates; i++)
                {
                    var gate = SeatGate(held, entry, random);
                    var amount = RouletteChips.Shape(
                        (long)Math.Min(RouletteVirtualShape.SeatAmountMost, RouletteVirtualShape.SeatMedian(RouletteVirtualShape.FamilyOf(gate)) * Math.Exp(RouletteVirtualShape.SeatAmountSpread * Normal(random))),
                        1 + Pick(RouletteVirtualShape.SeatChips, random),
                        RoundChip);
                    if (random.Next(100) < RouletteVirtualShape.SeatSmallChipShare)
                    {
                        amount = RouletteChips.WithSmallChip(amount, SmallChip(random));
                    }

                    var stake = held.GetValueOrDefault(gate) + amount;
                    if (entry.Contains(gate) || amount > available || stake > limits.Of(gate))
                    {
                        continue;
                    }

                    available -= amount;
                    held[gate] = stake;
                    entry.Add(gate);
                    seated[frame].Add(new PlacedBet(0, guest.PlayerId, gate, amount));
                }
            }
        }
    }

    // A seat's gate: one it holds, often, or a new one by the seats' shares — the other side of an even-money pair it holds is that side: a seat follows a side, it does not back both.
    private static int SeatGate(Dictionary<int, long> held, List<int> entry, Random random)
    {
        var again = held.Keys.Where(gate => !entry.Contains(gate)).Order().ToList();
        if (again.Count > 0 && random.Next(100) < RouletteVirtualShape.SeatAddsToHeld)
        {
            return again[random.Next(again.Count)];
        }

        var family = OfFamily[(RouletteGateFamily)Pick(RouletteVirtualShape.SeatFamilyShares, random)];
        var gate = family[random.Next(family.Count)];
        var other = OtherSide(gate);
        return other != 0 && held.ContainsKey(other) ? other : gate;
    }

    // The other side of an even-money gate; 0 for any other.
    private static int OtherSide(int gate) => gate switch
    {
        155 => 156,
        156 => 155,
        157 => 158,
        158 => 157,
        159 => 160,
        160 => 159,
        _ => 0,
    };

    private static readonly Dictionary<RouletteGateFamily, IReadOnlyList<int>> OfFamily = Enum.GetValues<RouletteGateFamily>().ToDictionary(
        family => family,
        family => (IReadOnlyList<int>)[.. Gates.All.Select(gate => gate.Id).Where(gate => RouletteVirtualShape.FamilyOf(gate) == family).Order()]);

    // Every gate the crowd is on: its money around its median times the fullness, spread between rounds, told in flights at FlightShare of the family's rate on the ramp, each flight a sum of chips —
    // what is cut off by its chips is carried to the gate's next flights. A thin room is on fewer numbers and inside bets, with less on each.
    private static void PlanCrowd(long roundId, TimeSpan window, int frames, double fullness, IReadOnlyList<int> hot, Dictionary<int, long>[] crowd)
    {
        var random = new Random(Seed(roundId, CrowdSalt, 0));
        var weights = new double[frames];
        for (var k = 0; k < frames; k++)
        {
            weights[k] = RouletteVirtualShape.Ramp((k + 1.0) / frames) - RouletteVirtualShape.Ramp((double)k / frames);
        }

        foreach (var gate in OfFamily[RouletteGateFamily.EvenMoney])
        {
            PlanGate(gate, RouletteVirtualShape.EvenMoneyMedian, RouletteGateFamily.EvenMoney, window, frames, fullness, weights, crowd, random);
        }

        foreach (var gate in OfFamily[RouletteGateFamily.TwoToOne])
        {
            PlanGate(gate, RouletteVirtualShape.TwoToOneMedian, RouletteGateFamily.TwoToOne, window, frames, fullness, weights, crowd, random);
        }

        var numbers = Few(RouletteVirtualShape.FewestStraights, RouletteVirtualShape.MostStraights, fullness, random);
        var straights = new HashSet<int>();
        while (straights.Count < numbers)
        {
            straights.Add(hot.Count > 0 && random.Next(100) < RouletteVirtualShape.HotChance
                ? Gates.StraightOf(hot[random.Next(hot.Count)])
                : OfFamily[RouletteGateFamily.Straight][random.Next(OfFamily[RouletteGateFamily.Straight].Count)]);
        }

        foreach (var gate in straights.Order())
        {
            PlanGate(gate, RouletteVirtualShape.StraightsMedian / (double)numbers, RouletteGateFamily.Straight, window, frames, fullness, weights, crowd, random);
        }

        var insideBets = Few(RouletteVirtualShape.FewestInside, RouletteVirtualShape.MostInside, fullness, random);
        var inside = new HashSet<int>();
        while (inside.Count < insideBets)
        {
            inside.Add(OfFamily[RouletteGateFamily.Inside][random.Next(OfFamily[RouletteGateFamily.Inside].Count)]);
        }

        foreach (var gate in inside.Order())
        {
            PlanGate(gate, RouletteVirtualShape.InsideMedian / (double)insideBets, RouletteGateFamily.Inside, window, frames, fullness, weights, crowd, random);
        }
    }

    // How many of a family the crowd is on: between its fewest and its most at the peak, its fewest down with the fullness, one at least.
    private static int Few(int fewest, int most, double fullness, Random random) =>
        Math.Max(1, (int)Math.Round((fewest + random.Next(most - fewest + 1)) * Math.Min(1, fullness)));

    private static void PlanGate(int gate, double median, RouletteGateFamily family, TimeSpan window, int frames, double fullness, double[] weights, Dictionary<int, long>[] crowd, Random random)
    {
        var left = median * fullness * Math.Exp(RouletteVirtualShape.TotalSpread(family) * Normal(random));
        var chance = Math.Min(1, FlightsASecond(family) * window.TotalSeconds * fullness / frames);
        var flights = new List<int>();
        for (var k = 0; k < frames; k++)
        {
            if (random.NextDouble() < chance)
            {
                flights.Add(k);
            }
        }

        if (flights.Count == 0)
        {
            // A gate the crowd is on gets money each round.
            flights.Add(random.Next(frames));
        }

        var weightLeft = flights.Sum(k => weights[k]);
        var kept = KeptShare[family];
        foreach (var k in flights)
        {
            var share = left > 0 && weightLeft > 0 ? left * weights[k] / weightLeft : 0;
            weightLeft -= weights[k];
            var amount = Flight(share / kept * Math.Exp((FlightSpread * Normal(random)) - (FlightSpread * FlightSpread / 2)), family, random);
            left -= amount;
            crowd[k][gate] = amount;
        }
    }

    /// <summary>
    /// A crowd flight of a gate of <paramref name="family"/> near <paramref name="wanted"/>: as many chips as the family's
    /// flights have (<see cref="RouletteVirtualShape.Chips"/>), and a small chip in it — its thousands not 0 — as often as theirs
    /// (<see cref="RouletteVirtualShape.SmallChipShare"/>), none otherwise.
    /// </summary>
    private static long Flight(double wanted, RouletteGateFamily family, Random random)
    {
        var chips = 1 + Pick(RouletteVirtualShape.Chips(family), random);
        var near = (long)Math.Min(wanted, MaxWanted);
        return random.Next(100) < RouletteVirtualShape.SmallChipShare(family)
            ? RouletteChips.WithSmallChip(RouletteChips.Shape(near, chips, RouletteChips.Smallest), SmallChip(random))
            : RouletteChips.Shape(near, chips, RoundChip);
    }

    /// <summary>
    /// What a crowd flight's chips keep of what it meant, on average, by family — a flight of one chip keeps the chip below:
    /// the plan's own <see cref="Flight"/>, measured once on flights the size the family's flights have at the peak. The plan
    /// asks for that much more than it means, so that a gate's money comes out as meant on average — not short, and not late
    /// on the ramp (as Sicbo's).
    /// </summary>
    private static readonly Dictionary<RouletteGateFamily, double> KeptShare = Enum.GetValues<RouletteGateFamily>().ToDictionary(family => family, MeasureKept);

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak: <see cref="FlightShare"/> of the live rate.</summary>
    private static double FlightsASecond(RouletteGateFamily family) => FlightShare * RouletteVirtualShape.EntriesASecond(family);

    private static double MeasureKept(RouletteGateFamily family)
    {
        const int Draws = 20_000;
        var flights = FlightsASecond(family) * RouletteVirtualShape.Window.TotalSeconds;
        var median = family switch
        {
            RouletteGateFamily.EvenMoney => RouletteVirtualShape.EvenMoneyMedian,
            RouletteGateFamily.TwoToOne => RouletteVirtualShape.TwoToOneMedian,
            RouletteGateFamily.Straight => RouletteVirtualShape.StraightsMedian / ((RouletteVirtualShape.FewestStraights + RouletteVirtualShape.MostStraights) / 2.0),
            _ => RouletteVirtualShape.InsideMedian / ((RouletteVirtualShape.FewestInside + RouletteVirtualShape.MostInside) / 2.0),
        };
        var share = median / Math.Max(1, flights);
        var random = new Random(KeptSeed + (int)family);
        double meant = 0;
        double kept = 0;
        for (var i = 0; i < Draws; i++)
        {
            var wanted = share * Math.Exp((FlightSpread * Normal(random)) - (FlightSpread * FlightSpread / 2));
            meant += wanted;
            kept += Flight(wanted, family, random);
        }

        return kept / meant;
    }

    /// <summary>A bound on one flight's wanted amount: a draw's far tail.</summary>
    private const double MaxWanted = 1e9;

    /// <summary>The smallest chip of an amount without a small chip in it: 10K.</summary>
    private const long RoundChip = 10_000;

    private const int KeptSeed = 3_971;

    private static long SmallChip(Random random) => random.Next(2) == 0 ? RouletteChips.Smallest : RouletteChips.Five;

    // `count` distinct frames of `frames`, ascending.
    private static List<int> DistinctFrames(int count, int frames, Random random)
    {
        var all = Enumerable.Range(0, frames).ToArray();
        for (var i = 0; i < count; i++)
        {
            var j = i + random.Next(frames - i);
            (all[i], all[j]) = (all[j], all[i]);
        }

        return [.. all.Take(count).Order()];
    }

    // An index drawn by its weight.
    private static int Pick(IReadOnlyList<int> weights, Random random)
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

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    // A standard normal draw (Box–Muller).
    private static double Normal(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    private static int Seed(long roundId, ulong salt, long other) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)roundId ^ salt) ^ (ulong)other) & int.MaxValue);
}

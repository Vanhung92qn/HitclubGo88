using Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>What the virtual table shows bet in one frame of a round's betting time — what one <c>tbr</c> tells of it.</summary>
/// <param name="Crowd">The crowd's new money by gate, whole coins: one flight from the crowd each.</param>
/// <param name="Guests">The guests' new bets, under their ids: each flies from its seat, or from the crowd when it has none.</param>
internal sealed record BaccaratVirtualFrame(IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedBet> Guests);

/// <summary>
/// A round of the virtual table (<see cref="BaccaratVirtualPlan.ForRound"/>): who is at the table, in the order they sit, and
/// what is shown bet in each <paramref name="Frame"/> of the betting time — frame k is what was bet in [k, k + 1) frames
/// after betting opened, told once it is over. The guests' bets are numbered in the order they are told.
/// </summary>
/// <param name="Guests">The crowd's names at the table, in seating order: the richest first.</param>
internal sealed record BaccaratVirtualRound(long RoundId, TimeSpan Frame, IReadOnlyList<BaccaratCrowdName> Guests, IReadOnlyList<BaccaratVirtualFrame> Frames);

/// <summary>
/// Draws a round of Kim Tài's virtual table (docs/THIET-KE-BACCARAT.md §4.12) — Sicbo's (SicboVirtualPlan) on Kim Tài's five
/// gates. Pure: the same round, guests, fullness, seats and guests' money give the same round, on every host; no clock, no
/// database, no ledger. Its draws come from seeds derived from the round's id (<see cref="Random"/>: no money depends on
/// them). The shape is <see cref="BaccaratVirtualShape"/>'s:
/// <list type="bullet">
/// <item><b>Guests:</b> the crowd's names CrowdNames gives the game when its round opens (<see cref="BaccaratCrowd.GuestsAt"/>:
///   seat candidates holding the seat band, standing guests below it). They sit the richest first, as the seven richest at
///   the table sit, a player or a guest alike — so nobody left standing in the players list holds more than a seat.</item>
/// <item><b>Seated guests:</b> the richest, in the seats the players leave, bet most rounds, a few entries a round, a side
///   most of all — never both sides —, now and then the tie or a pair, a chip or two; never past their money down to the
///   richest left standing, who bets nothing, nor to the least a guest holds (<see cref="BaccaratVirtualTable.LeastMoney"/>),
///   nor past a gate's limit.</item>
/// <item><b>The crowd</b> ("a"): every gate, its money around its median times the fullness, in flights spread over the
///   betting time at <see cref="FlightShare"/> of the rate of the family's live flights, the money ramping up to the close,
///   each flight a sum of chips with the family's count of chips and, as often as theirs, a small chip in it.</item>
/// </list>
/// </summary>
internal static class BaccaratVirtualPlan
{
    /// <summary>The share of the live rate of crowd flights the virtual table flies: Sicbo's two thirds (owner, 2026-10-13: "hạ nhẹ số lượng hiệu ứng chip bay vào").</summary>
    public const double FlightShare = 2.0 / 3;

    /// <summary>The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: Sicbo's live flights' 1.2.</summary>
    public const double FlightSpread = 1.2;

    private const ulong SeatSalt = 0xBACC_5EA7_0000_0002UL;
    private const ulong CrowdSalt = 0xBACC_C20D_0000_0003UL;

    /// <summary>
    /// The round <paramref name="roundId"/> as the virtual table shows it: <paramref name="guests"/> at the table, its frames
    /// over a betting time of <paramref name="window"/>. <paramref name="fullness"/> is how full the table is, 1 at the evening
    /// peak (the audience's share of its peak): it scales the crowd's money and its flights. <paramref name="seats"/> are the
    /// seats the guests take beside the players at the table (BaccaratRoom.SeatsFor), of <paramref name="seatCount"/> the table
    /// has — a version's own number, 7 at Kim Tài and 6 at Ktek 3997 —, <paramref name="standingPlayersMoney"/>
    /// the most a player left standing holds, <paramref name="limits"/> each gate's limit. <paramref name="moneyOf"/> is a
    /// guest's money now: the guests sit by it, the richest first (ties: the lower id).
    /// </summary>
    public static BaccaratVirtualRound ForRound(
        long roundId,
        TimeSpan window,
        TimeSpan frame,
        IReadOnlyList<BaccaratCrowdName> guests,
        double fullness,
        int seats,
        int seatCount,
        long standingPlayersMoney,
        GateLimits limits,
        Func<long, long> moneyOf,
        int betPercent = BaccaratVirtualShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(moneyOf);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seatCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seats, seatCount);
        if (!(fullness > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(fullness), fullness, "A table is fuller than empty.");
        }

        var frames = FramesOf(window, frame);
        List<BaccaratCrowdName> richestFirst = [.. guests.OrderByDescending(guest => moneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId)];
        var crowd = new Dictionary<int, long>[frames];
        var seated = new List<PlacedBet>[frames];
        for (var k = 0; k < frames; k++)
        {
            crowd[k] = [];
            seated[k] = [];
        }

        PlanSeats(roundId, richestFirst, Math.Min(seats, richestFirst.Count), standingPlayersMoney, frames, limits, moneyOf, seated, betPercent);
        PlanCrowd(roundId, window, frames, fullness, crowd);

        // The guests' bets numbered in the order they are told: frame by frame, the guests' in seating order.
        long betId = 0;
        var told = new BaccaratVirtualFrame[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = new BaccaratVirtualFrame(crowd[k], [.. seated[k].Select(bet => bet with { BetId = ++betId })]);
        }

        return new BaccaratVirtualRound(roundId, frame, richestFirst, told);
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
        List<BaccaratCrowdName> guests,
        int sitting,
        long standingPlayersMoney,
        int frames,
        GateLimits limits,
        Func<long, long> moneyOf,
        List<PlacedBet>[] seated,
        int betPercent)
    {
        var floor = Math.Max(
            Math.Max(BaccaratVirtualTable.LeastMoney, standingPlayersMoney), sitting < guests.Count ? moneyOf(guests[sitting].PlayerId) : 0);
        foreach (var guest in guests.Take(sitting))
        {
            var random = new Random(Seed(roundId, SeatSalt, guest.PlayerId));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var entries = (int)Math.Round(BaccaratVirtualShape.SeatEntriesMedian * Math.Exp(BaccaratVirtualShape.SeatEntriesSpread * Normal(random)));
            var available = moneyOf(guest.PlayerId) - floor;
            var held = new Dictionary<int, long>();
            foreach (var frame in DistinctFrames(Math.Clamp(entries, 1, Math.Min(BaccaratVirtualShape.SeatEntriesMost, frames)), frames, random))
            {
                var entry = new List<int>();
                var gates = 1 + Pick(BaccaratVirtualShape.SeatGatesAnEntry, random);
                for (var i = 0; i < gates; i++)
                {
                    var gate = SeatGate(held, entry, random);
                    var median = BaccaratVirtualShape.FamilyOf(Gates.Of(gate)) == BaccaratGateFamily.Side
                        ? BaccaratVirtualShape.SeatSideMedian
                        : BaccaratVirtualShape.SeatLongShotMedian;
                    var amount = BaccaratChips.Shape(
                        (long)Math.Min(BaccaratVirtualShape.SeatAmountMost, median * Math.Exp(BaccaratVirtualShape.SeatAmountSpread * Normal(random))),
                        1 + Pick(BaccaratVirtualShape.SeatChips, random),
                        RoundChip);
                    if (random.Next(100) < BaccaratVirtualShape.SeatSmallChipShare)
                    {
                        amount = BaccaratChips.WithSmallChip(amount, SmallChip(random));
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

    // A seat's gate: one it holds, often, or a new one by the seats' shares — the other side of a side it holds is that side:
    // a seat follows a side, it does not back both.
    private static int SeatGate(Dictionary<int, long> held, List<int> entry, Random random)
    {
        var again = held.Keys.Where(gate => !entry.Contains(gate)).Order().ToList();
        if (again.Count > 0 && random.Next(100) < BaccaratVirtualShape.SeatAddsToHeld)
        {
            return again[random.Next(again.Count)];
        }

        var gate = 1 + Pick(BaccaratVirtualShape.SeatGateShares, random);
        var other = gate == (int)Gate.Player ? (int)Gate.Banker : gate == (int)Gate.Banker ? (int)Gate.Player : 0;
        return other != 0 && held.ContainsKey(other) ? other : gate;
    }

    // Every gate's crowd money: its median times the fullness, spread between rounds, told in flights at FlightShare of the
    // family's live rate on the ramp, each flight a sum of chips — what is cut off by its chips is carried to the gate's next
    // flights.
    private static void PlanCrowd(long roundId, TimeSpan window, int frames, double fullness, Dictionary<int, long>[] crowd)
    {
        var random = new Random(Seed(roundId, CrowdSalt, 0));
        var weights = new double[frames];
        for (var k = 0; k < frames; k++)
        {
            weights[k] = BaccaratVirtualShape.Ramp((k + 1.0) / frames) - BaccaratVirtualShape.Ramp((double)k / frames);
        }

        foreach (var gate in Gates.All)
        {
            var family = BaccaratVirtualShape.FamilyOf(gate);
            var left = BaccaratVirtualShape.GateMedians[(int)gate - 1] * fullness * Math.Exp(BaccaratVirtualShape.TotalSpread(family) * Normal(random));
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
                // Every gate gets money each round, as on Sicbo's live table.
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
                crowd[k][(int)gate] = amount;
            }
        }
    }

    /// <summary>
    /// A crowd flight of a gate of <paramref name="family"/> near <paramref name="wanted"/>: as many chips as the family's
    /// flights have (<see cref="BaccaratVirtualShape.Chips"/>), and a small chip in it — its thousands not 0 — as often as theirs
    /// (<see cref="BaccaratVirtualShape.SmallChipShare"/>), none otherwise.
    /// </summary>
    private static long Flight(double wanted, BaccaratGateFamily family, Random random)
    {
        var chips = 1 + Pick(BaccaratVirtualShape.Chips(family), random);
        var near = (long)Math.Min(wanted, MaxWanted);
        return random.Next(100) < BaccaratVirtualShape.SmallChipShare(family)
            ? BaccaratChips.WithSmallChip(BaccaratChips.Shape(near, chips, BaccaratChips.Smallest), SmallChip(random))
            : BaccaratChips.Shape(near, chips, RoundChip);
    }

    /// <summary>
    /// What a crowd flight's chips keep of what it meant, on average, by family — a flight of one chip keeps the chip below:
    /// the plan's own <see cref="Flight"/>, measured once on flights the size the family's flights have at the peak. The plan
    /// asks for that much more than it means, so that a gate's money comes out as meant on average — not short, and not late
    /// on the ramp (as Sicbo's).
    /// </summary>
    private static readonly Dictionary<BaccaratGateFamily, double> KeptShare = Enum.GetValues<BaccaratGateFamily>().ToDictionary(family => family, MeasureKept);

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak: <see cref="FlightShare"/> of the live rate.</summary>
    private static double FlightsASecond(BaccaratGateFamily family) => FlightShare * BaccaratVirtualShape.EntriesASecond(family);

    private static double MeasureKept(BaccaratGateFamily family)
    {
        const int Draws = 20_000;
        var flights = FlightsASecond(family) * BaccaratVirtualShape.Window.TotalSeconds;
        var share = Gates.All.Where(gate => BaccaratVirtualShape.FamilyOf(gate) == family)
            .Average(gate => BaccaratVirtualShape.GateMedians[(int)gate - 1] / flights);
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

    private static long SmallChip(Random random) => random.Next(2) == 0 ? BaccaratChips.Smallest : BaccaratChips.Five;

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

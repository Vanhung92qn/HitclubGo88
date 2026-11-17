using Games.Keno;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>What the virtual table shows bet in one frame of a round's betting time — what one <c>tbr</c> tells of it.</summary>
/// <param name="Crowd">The crowd's new money by gate, whole coins: one flight from the crowd each.</param>
/// <param name="Guests">The guests' new bets, under their ids: each flies from its seat, or from the crowd when it has none.</param>
/// <param name="Tickets">The crowd's new tickets of six and of eight numbers: only the "soi số" boxes count them (<c>hn</c>).</param>
internal sealed record KenoVirtualFrame(IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedBet> Guests, IReadOnlyList<PlacedTicket> Tickets);

/// <summary>
/// A round of the virtual table (<see cref="KenoVirtualPlan.ForRound"/>): who is at the table, in the order they sit, and what is shown bet in
/// each <paramref name="Frame"/> of the betting time — frame k is what was bet in [k, k + 1) frames after betting opened, told once it is over.
/// The guests' bets are numbered in the order they are told, and so are the crowd's tickets.
/// </summary>
/// <param name="Guests">The crowd's names at the table, in seating order: the richest first.</param>
internal sealed record KenoVirtualRound(long RoundId, TimeSpan Frame, IReadOnlyList<KenoCrowdName> Guests, IReadOnlyList<KenoVirtualFrame> Frames);

/// <summary>
/// Draws a round of Keno's virtual table (docs/THIET-KE-KENO.md §4.14) — Roulette's plan on Keno's twenty side gates, with the crowd's tickets.
/// Pure: the same round, guests, fullness, seats, hot balls and guests' money give the same round, on every host; no clock, no database, no
/// ledger. Its draws come from seeds derived from the round's id (<see cref="Random"/>: no money depends on them). The shape is
/// <see cref="KenoVirtualShape"/>'s:
/// <list type="bullet">
/// <item><b>Guests:</b> they sit the richest first, so nobody left standing in the players list holds more than a seat.</item>
/// <item><b>Seated guests:</b> bet most rounds, a few entries a round, the side gates more than the others — never both sides of a pair —; never
///   past their money down to the richest left standing, nor to the least a guest holds, nor past a gate's limit. They buy no ticket.</item>
/// <item><b>The crowd</b> ("a"): every side and middle gate each round and a few long shots, its money around the family's median times the
///   fullness, in flights spread over the betting time, the money ramping up to the close, each flight a sum of chips; and its tickets of six
///   and of eight numbers, leaning to the hot balls, spread the same way.</item>
/// </list>
/// </summary>
internal static class KenoVirtualPlan
{
    /// <summary>The share of the live rate of crowd flights the virtual table flies: Sicbo's two thirds (owner, 2026-10-13: "hạ nhẹ số lượng hiệu ứng chip bay vào").</summary>
    public const double FlightShare = 2.0 / 3;

    /// <summary>The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: Sicbo's live flights' 1.2.</summary>
    public const double FlightSpread = 1.2;

    private const ulong SeatSalt = 0x3995_5EA7_0000_0002UL;
    private const ulong CrowdSalt = 0x3995_C20D_0000_0003UL;
    private const ulong TicketSalt = 0x3995_71C7_0000_0004UL;
    private const ulong OwnerSalt = 0x3995_0A3E_0000_0005UL;

    /// <summary>
    /// The round <paramref name="roundId"/> as the virtual table shows it: <paramref name="guests"/> at the table, its frames over a betting time of
    /// <paramref name="window"/>. <paramref name="fullness"/> is how full the table is, 1 at the evening peak (the audience's share of its peak): it
    /// scales the crowd's money, its flights and its tickets. <paramref name="seats"/> are the seats the guests take beside the players at the
    /// table (KenoRoom.SeatsFor), <paramref name="standingPlayersMoney"/> the most a player left standing holds, <paramref name="limits"/> each
    /// gate's limit, <paramref name="hot"/> the table's hot balls. <paramref name="moneyOf"/> is a guest's money now: the guests sit by it, the
    /// richest first (ties: the lower id).
    /// </summary>
    public static KenoVirtualRound ForRound(
        long roundId,
        TimeSpan window,
        TimeSpan frame,
        IReadOnlyList<KenoCrowdName> guests,
        double fullness,
        int seats,
        long standingPlayersMoney,
        GateLimits limits,
        IReadOnlyList<int> hot,
        Func<long, long> moneyOf,
        int betPercent = KenoVirtualShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(hot);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(moneyOf);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seats, KenoRoom.SeatCount);
        if (!(fullness > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(fullness), fullness, "A table is fuller than empty.");
        }

        var frames = FramesOf(window, frame);
        List<KenoCrowdName> richestFirst = [.. guests.OrderByDescending(guest => moneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId)];
        var crowd = new Dictionary<int, long>[frames];
        var seated = new List<PlacedBet>[frames];
        var tickets = new List<PlacedTicket>[frames];
        for (var k = 0; k < frames; k++)
        {
            crowd[k] = [];
            seated[k] = [];
            tickets[k] = [];
        }

        var weights = new double[frames];
        for (var k = 0; k < frames; k++)
        {
            weights[k] = KenoVirtualShape.Ramp((k + 1.0) / frames) - KenoVirtualShape.Ramp((double)k / frames);
        }

        PlanSeats(roundId, richestFirst, Math.Min(seats, richestFirst.Count), standingPlayersMoney, frames, limits, moneyOf, seated, betPercent);
        PlanCrowd(roundId, window, frames, fullness, weights, crowd);
        PlanTickets(roundId, fullness, hot, weights, tickets);
        NameTickets(roundId, guests, tickets);

        // The guests' bets and the crowd's tickets numbered in the order they are told: frame by frame, the guests' in seating order.
        long betId = 0;
        long ticketId = 0;
        var told = new KenoVirtualFrame[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = new KenoVirtualFrame(
                crowd[k],
                [.. seated[k].Select(bet => bet with { BetId = ++betId })],
                [.. tickets[k].Select(ticket => ticket with { TicketId = ++ticketId, Index = (int)ticketId })]);
        }

        return new KenoVirtualRound(roundId, frame, richestFirst, told);
    }

    /// <summary>
    /// The frames of a betting time: as many as fit, less the last — told at the close it would never fly (the narrator's last <c>tbr</c> comes a
    /// frame before it).
    /// </summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => Math.Max(1, (int)(window / frame) - 1);

    // The guests who sit — the richest, `sitting` of them — bet as a seat does, each from its own seed, never below the money of the richest left
    // standing — a guest, who bets nothing, or a player (`standingPlayersMoney`) — nor below the least a guest holds: nobody in the players list is
    // shown richer than a seated guest, through the betting and after it.
    private static void PlanSeats(
        long roundId,
        List<KenoCrowdName> guests,
        int sitting,
        long standingPlayersMoney,
        int frames,
        GateLimits limits,
        Func<long, long> moneyOf,
        List<PlacedBet>[] seated,
        int betPercent)
    {
        var floor = Math.Max(
            Math.Max(KenoVirtualTable.LeastMoney, standingPlayersMoney), sitting < guests.Count ? moneyOf(guests[sitting].PlayerId) : 0);
        foreach (var guest in guests.Take(sitting))
        {
            var random = new Random(Seed(roundId, SeatSalt, guest.PlayerId));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var entries = (int)Math.Round(KenoVirtualShape.SeatEntriesMedian * Math.Exp(KenoVirtualShape.SeatEntriesSpread * Normal(random)));
            var available = moneyOf(guest.PlayerId) - floor;
            var held = new Dictionary<int, long>();
            foreach (var frame in DistinctFrames(Math.Clamp(entries, 1, Math.Min(KenoVirtualShape.SeatEntriesMost, frames)), frames, random))
            {
                var entry = new List<int>();
                var gates = 1 + Pick(KenoVirtualShape.SeatGatesAnEntry, random);
                for (var i = 0; i < gates; i++)
                {
                    var gate = SeatGate(held, entry, random);
                    var amount = KenoChips.Shape(
                        (long)Math.Min(KenoVirtualShape.SeatAmountMost, KenoVirtualShape.SeatMedian(KenoVirtualShape.FamilyOf(gate)) * Math.Exp(KenoVirtualShape.SeatAmountSpread * Normal(random))),
                        1 + Pick(KenoVirtualShape.SeatChips, random),
                        RoundChip);
                    if (random.Next(100) < KenoVirtualShape.SeatSmallChipShare)
                    {
                        amount = KenoChips.WithSmallChip(amount, SmallChip(random));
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

    // A seat's gate: one it holds, often, or a new one by the seats' shares — the other side of a pair it holds is that side: a seat follows a
    // side, it does not back both.
    private static int SeatGate(Dictionary<int, long> held, List<int> entry, Random random)
    {
        var again = held.Keys.Where(gate => !entry.Contains(gate)).Order().ToList();
        if (again.Count > 0 && random.Next(100) < KenoVirtualShape.SeatAddsToHeld)
        {
            return again[random.Next(again.Count)];
        }

        var family = OfFamily[(KenoGateFamily)Pick(KenoVirtualShape.SeatFamilyShares, random)];
        var gate = family[random.Next(family.Count)];
        var other = KenoVirtualShape.OtherSide(gate);
        return other != 0 && held.ContainsKey(other) ? other : gate;
    }

    private static readonly Dictionary<KenoGateFamily, IReadOnlyList<int>> OfFamily = Enum.GetValues<KenoGateFamily>().ToDictionary(
        family => family,
        family => (IReadOnlyList<int>)[.. Enumerable.Range(1, KenoWireGates).Where(gate => KenoVirtualShape.FamilyOf(gate) == family)]);

    /// <summary>The side gates, 1..20.</summary>
    private const int KenoWireGates = 20;

    // Every gate the crowd is on: its money around its median times the fullness, spread between rounds, told in flights at FlightShare of the
    // family's rate on the ramp, each flight a sum of chips — what is cut off by its chips is carried to the gate's next flights. A thin room is on
    // fewer long shots, with less on each.
    private static void PlanCrowd(long roundId, TimeSpan window, int frames, double fullness, double[] weights, Dictionary<int, long>[] crowd)
    {
        var random = new Random(Seed(roundId, CrowdSalt, 0));
        foreach (var gate in OfFamily[KenoGateFamily.Side])
        {
            PlanGate(gate, KenoVirtualShape.SideMedian, KenoGateFamily.Side, window, frames, fullness, weights, crowd, random);
        }

        foreach (var gate in OfFamily[KenoGateFamily.Middle])
        {
            PlanGate(gate, KenoVirtualShape.MiddleMedian, KenoGateFamily.Middle, window, frames, fullness, weights, crowd, random);
        }

        var count = Few(KenoVirtualShape.FewestLongShots, KenoVirtualShape.MostLongShots, fullness, random);
        var longShots = new HashSet<int>();
        while (longShots.Count < count)
        {
            longShots.Add(OfFamily[KenoGateFamily.LongShot][random.Next(OfFamily[KenoGateFamily.LongShot].Count)]);
        }

        foreach (var gate in longShots.Order())
        {
            PlanGate(gate, KenoVirtualShape.LongShotsMedian / (double)count, KenoGateFamily.LongShot, window, frames, fullness, weights, crowd, random);
        }
    }

    // The crowd's tickets of six and of eight numbers: around their medians times the fullness, spread between rounds, each in a frame drawn by
    // the ramp, its numbers leaning to the table's hot balls, its price by the shape's weights.
    private static void PlanTickets(long roundId, double fullness, IReadOnlyList<int> hot, double[] weights, List<PlacedTicket>[] tickets)
    {
        var random = new Random(Seed(roundId, TicketSalt, 0));
        foreach (var (numbers, median) in new[] { (6, KenoVirtualShape.SixTicketsMedian), (8, KenoVirtualShape.EightTicketsMedian) })
        {
            var count = (int)Math.Round(median * Math.Min(1, fullness) * Math.Exp(KenoVirtualShape.TicketsSpread * Normal(random)));
            for (var i = 0; i < count; i++)
            {
                var picked = new SortedSet<int>();
                while (picked.Count < numbers)
                {
                    picked.Add(hot.Count > 0 && random.Next(100) < KenoVirtualShape.HotChance
                        ? hot[random.Next(hot.Count)]
                        : 1 + random.Next(Balls.Count));
                }

                tickets[ByWeight(weights, random)].Add(new PlacedTicket(0, CrowdBettor, 0, [.. picked], TicketAmount(random)));
            }
        }
    }

    /// <summary>Whose the crowd's tickets are before they are named: nobody's — "a" — as the crowd's money is (<see cref="KenoNarration.CrowdBettor"/>).</summary>
    private const long CrowdBettor = KenoNarration.CrowdBettor;

    // Each crowd ticket under one of the round's guests, drawn from the round's id among them in id order — not by who sits, which the players at each
    // host decide —, so every host names a ticket alike: a pop of its tier is shared to that name (docs/THIET-KE-KENO.md §4.15). Shown nowhere else.
    // No guest: the tickets stay the crowd's, and none of them can be a pop's.
    private static void NameTickets(long roundId, IReadOnlyList<KenoCrowdName> guests, List<PlacedTicket>[] tickets)
    {
        if (guests.Count == 0)
        {
            return;
        }

        List<KenoCrowdName> byId = [.. guests.OrderBy(guest => guest.PlayerId)];
        var random = new Random(Seed(roundId, OwnerSalt, 0));
        foreach (var frame in tickets)
        {
            for (var i = 0; i < frame.Count; i++)
            {
                frame[i] = frame[i] with { PlayerId = byId[random.Next(byId.Count)].PlayerId };
            }
        }
    }

    /// <summary>
    /// What round <paramref name="round"/> shows bought by its close, for its jackpots: every frame's crowd tickets — they all add to their tier's pool,
    /// as the players' do — each under the name it was drawn for. The players see the name only on a pop's notice and in the jackpot's history.
    /// </summary>
    public static KenoJackpotClose ShownToTheClose(KenoVirtualRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var names = round.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        return new KenoJackpotClose([.. round.Frames
            .SelectMany(frame => frame.Tickets)
            .Where(ticket => names.ContainsKey(ticket.PlayerId))
            .Select(ticket => new KenoShownTicket(ticket.PlayerId, names[ticket.PlayerId], ticket.Index, ticket.Numbers, ticket.Amount))]);
    }

    // How many of a family the crowd is on: between its fewest and its most at the peak, its fewest down with the fullness, one at least.
    private static int Few(int fewest, int most, double fullness, Random random) =>
        Math.Max(1, (int)Math.Round((fewest + random.Next(most - fewest + 1)) * Math.Min(1, fullness)));

    private static void PlanGate(int gate, double median, KenoGateFamily family, TimeSpan window, int frames, double fullness, double[] weights, Dictionary<int, long>[] crowd, Random random)
    {
        var left = median * fullness * Math.Exp(KenoVirtualShape.TotalSpread(family) * Normal(random));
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
    /// A crowd flight of a gate of <paramref name="family"/> near <paramref name="wanted"/>: as many chips as the family's flights have
    /// (<see cref="KenoVirtualShape.Chips"/>), and a small chip in it — its thousands not 0 — as often as theirs
    /// (<see cref="KenoVirtualShape.SmallChipShare"/>), none otherwise.
    /// </summary>
    private static long Flight(double wanted, KenoGateFamily family, Random random)
    {
        var chips = 1 + Pick(KenoVirtualShape.Chips(family), random);
        var near = (long)Math.Min(wanted, MaxWanted);
        return random.Next(100) < KenoVirtualShape.SmallChipShare(family)
            ? KenoChips.WithSmallChip(KenoChips.Shape(near, chips, KenoChips.Smallest), SmallChip(random))
            : KenoChips.Shape(near, chips, RoundChip);
    }

    /// <summary>
    /// What a crowd flight's chips keep of what it meant, on average, by family — a flight of one chip keeps the chip below: the plan's own
    /// <see cref="Flight"/>, measured once on flights the size the family's flights have at the peak. The plan asks for that much more than it
    /// means, so that a gate's money comes out as meant on average — not short, and not late on the ramp (as Sicbo's and Roulette's).
    /// </summary>
    private static readonly Dictionary<KenoGateFamily, double> KeptShare = Enum.GetValues<KenoGateFamily>().ToDictionary(family => family, MeasureKept);

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak: <see cref="FlightShare"/> of the live rate.</summary>
    private static double FlightsASecond(KenoGateFamily family) => FlightShare * KenoVirtualShape.EntriesASecond(family);

    private static double MeasureKept(KenoGateFamily family)
    {
        const int Draws = 20_000;
        var flights = FlightsASecond(family) * KenoVirtualShape.Window.TotalSeconds;
        var median = family switch
        {
            KenoGateFamily.Side => KenoVirtualShape.SideMedian,
            KenoGateFamily.Middle => KenoVirtualShape.MiddleMedian,
            _ => KenoVirtualShape.LongShotsMedian / ((KenoVirtualShape.FewestLongShots + KenoVirtualShape.MostLongShots) / 2.0),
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

    private const int KeptSeed = 3_995;

    private static long SmallChip(Random random) => random.Next(2) == 0 ? KenoChips.Smallest : KenoChips.Five;

    // A crowd ticket's price, by the shape's weights.
    private static long TicketAmount(Random random)
    {
        var roll = random.Next(KenoVirtualShape.TicketAmounts.Sum(price => price.Weight));
        foreach (var (amount, weight) in KenoVirtualShape.TicketAmounts)
        {
            if (roll < weight)
            {
                return amount;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    // A frame drawn by its weight.
    private static int ByWeight(double[] weights, Random random)
    {
        var roll = random.NextDouble() * weights.Sum();
        for (var k = 0; k < weights.Length; k++)
        {
            if (roll < weights[k])
            {
                return k;
            }

            roll -= weights[k];
        }

        return weights.Length - 1;
    }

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

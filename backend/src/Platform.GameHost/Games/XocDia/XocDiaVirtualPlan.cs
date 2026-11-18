using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A guest of the virtual table: a crowd name (kind 3), by its id and the name players see.</summary>
internal sealed record XocDiaGuest(long PlayerId, string DisplayName);

/// <summary>What the virtual table shows bet in one frame of a room's betting time — what one 901 tells of it.</summary>
/// <param name="Crowd">The crowd's new money by gate: one flight from the hidden players each.</param>
/// <param name="Guests">The seated guests' new clicks, under their ids: each flies from its seat.</param>
internal sealed record XocDiaVirtualFrame(IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedBet> Guests);

/// <summary>
/// A room's round of the virtual table (<see cref="XocDiaVirtualPlan.ForRound"/>): its guests, the richest first, and what is
/// shown bet in each <paramref name="Frame"/> of the betting time — frame k is what was bet in [k, k + 1) frames after betting
/// opened, told once it is over. The guests' clicks are numbered in the order they are told.
/// </summary>
internal sealed record XocDiaVirtualRound(long RoundId, TimeSpan Frame, IReadOnlyList<XocDiaGuest> Guests, IReadOnlyList<XocDiaVirtualFrame> Frames);

/// <summary>The salts a version's plans are drawn under: its seats' and its crowd's, its own (no two versions share a draw).</summary>
internal readonly record struct XocDiaPlanSalts(ulong Seat, ulong Crowd);

/// <summary>
/// Draws a room's round of a version's virtual table — Sicbo's (<see cref="Sicbo.SicboVirtualPlan"/>) in a room of the family,
/// with the version's numbers of the room (<see cref="XocDiaRoomShape"/>), the gates it shows, its chips and its own salts. Pure:
/// the same round, shape, guests, fullness, seats and guests' money give the same round, on every host; no clock, no database,
/// no ledger. Its draws come from seeds derived from the round's id and the version's salts (<see cref="Random"/>: no money
/// depends on them).
/// <list type="bullet">
/// <item><b>Seated guests:</b> the richest, in the seats the players leave, bet as the live seats did — most rounds, about five
///   clicks a round, often on a gate they hold already, Chẵn or Lẻ most — each click one chip (the client flies one), never
///   past their money down to the richest left standing, nor to the least a guest of the room holds: no one in the players list
///   outshines a seat. A guest plays one side of Chẵn and Lẻ in a round, never both.</item>
/// <item><b>The crowd:</b> every gate the room shows, its money around the room's median times the fullness, in flights spread
///   over the betting time on the live ramp, at the room's share of the live rate.</item>
/// </list>
/// </summary>
internal static class XocDiaVirtualPlan
{
    /// <summary>The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: the live flights'.</summary>
    public const double FlightSpread = 1.2;

    /// <summary>
    /// Round <paramref name="roundId"/> of a room of <paramref name="shape"/> as the virtual table shows it — the gates it
    /// <paramref name="shows"/>, clicked in its <paramref name="chips"/>, drawn under its version's <paramref name="salts"/>: its
    /// <paramref name="guests"/>, its frames over a betting time of <paramref name="window"/>. <paramref name="fullness"/> is
    /// how full the room is, 1 at the evening peak: it scales the crowd's money and flights. <paramref name="seats"/> are the
    /// seats the guests take beside the players in the room (the eight richest others sit, a player or a guest alike),
    /// <paramref name="standingPlayersMoney"/> the most a player left standing holds. <paramref name="moneyOf"/> is a guest's
    /// money now: the guests sit by it, the richest first (ties: the lower id).
    /// </summary>
    public static XocDiaVirtualRound ForRound(
        long roundId,
        XocDiaRoomShape shape,
        Func<int, bool> shows,
        XocDiaVirtualChips chips,
        XocDiaPlanSalts salts,
        TimeSpan window,
        TimeSpan frame,
        IReadOnlyList<XocDiaGuest> guests,
        double fullness,
        int seats,
        long standingPlayersMoney,
        Func<long, long> moneyOf,
        int seatBetChance = Sicbo.SicboLiveShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(shows);
        ArgumentNullException.ThrowIfNull(chips);
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(moneyOf);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        if (!(fullness > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(fullness), fullness, "A room is fuller than empty.");
        }

        var frames = FramesOf(window, frame);
        List<XocDiaGuest> sitting = [.. guests.OrderByDescending(guest => moneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId)];
        var crowd = new Dictionary<int, long>[frames];
        var seated = new List<PlacedBet>[frames];
        for (var k = 0; k < frames; k++)
        {
            crowd[k] = [];
            seated[k] = [];
        }

        PlanSeats(roundId, salts.Seat, shape, shows, chips, sitting, Math.Min(seats, sitting.Count), standingPlayersMoney, frames, moneyOf, seatBetChance, seated);
        PlanCrowd(roundId, salts.Crowd, shape, shows, chips, window, frames, fullness, crowd);

        // The guests' clicks numbered in the order they are told: frame by frame, the guests' in seating order.
        long betId = 0;
        var told = new XocDiaVirtualFrame[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = new XocDiaVirtualFrame(crowd[k], [.. seated[k].Select(bet => bet with { BetId = ++betId })]);
        }

        return new XocDiaVirtualRound(roundId, frame, sitting, told);
    }

    /// <summary>
    /// The frames of a betting time: as many as fit, less the last — told at the close it would never fly (the narrator's last
    /// 901 of the betting comes before it).
    /// </summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => Math.Max(1, (int)(window / frame) - 1);

    // The guests who sit — the richest, `sitting` of them — bet as the live seats did, each from its own seed, never below the
    // money of the richest left standing — a guest, who bets nothing, or a player (`standingPlayersMoney`) — nor below the
    // least a seat of the room holds (Hoàng Kim Long's 100 million): nobody in the players list is shown richer than a seat.
    private static void PlanSeats(
        long roundId,
        ulong seatSalt,
        XocDiaRoomShape shape,
        Func<int, bool> shows,
        XocDiaVirtualChips chips,
        List<XocDiaGuest> guests,
        int sitting,
        long standingPlayersMoney,
        int frames,
        Func<long, long> moneyOf,
        int seatBetChance,
        List<PlacedBet>[] seated)
    {
        var floor = Math.Max(
            Math.Max(shape.SeatLeastMoney, standingPlayersMoney), sitting < guests.Count ? moneyOf(guests[sitting].PlayerId) : 0);
        int[] sides = [.. Gates.All.Select(gate => (int)gate).Where(eid => shows(eid) && XocDiaVirtualRhythm.FamilyOf(eid) == XocDiaGateFamily.Side)];
        foreach (var guest in guests.Take(sitting))
        {
            var random = new Random(Seed(roundId, seatSalt, guest.PlayerId));
            if (random.Next(100) >= seatBetChance)
            {
                continue;
            }

            // One side of Chẵn and Lẻ for the round: nobody is seen backing both.
            var evenOdd = random.Next(2) == 0 ? (int)Gate.Even : (int)Gate.Odd;
            var entries = (int)Math.Round(XocDiaVirtualRhythm.SeatEntriesMedian * Math.Exp(XocDiaVirtualRhythm.SeatEntriesSpread * Normal(random)));
            var available = moneyOf(guest.PlayerId) - floor;
            var held = new Dictionary<int, long>();
            foreach (var k in DistinctFrames(Math.Clamp(entries, 1, Math.Min(XocDiaVirtualRhythm.SeatEntriesMost, frames)), frames, random))
            {
                var gate = SeatGate(held, evenOdd, sides, random);
                var amount = chips.Click(
                    (long)Math.Min(shape.SeatAmountMost, shape.SeatAmountMedian * Math.Exp(shape.SeatAmountSpread * Normal(random))));
                if (amount > available)
                {
                    continue;
                }

                available -= amount;
                held[gate] = held.GetValueOrDefault(gate) + amount;
                seated[k].Add(new PlacedBet(0, guest.PlayerId, gate, amount));
            }
        }
    }

    // A seat's gate: one it holds, as often as live, or a new one — its side of Chẵn and Lẻ most, a long-odds gate otherwise.
    private static int SeatGate(Dictionary<int, long> held, int evenOdd, int[] sides, Random random)
    {
        var again = held.Keys.Order().ToList();
        if (again.Count > 0 && random.Next(100) < XocDiaVirtualRhythm.SeatAddsToHeld)
        {
            return again[random.Next(again.Count)];
        }

        return sides.Length == 0 || random.Next(100) < XocDiaVirtualRhythm.SeatEvenOddShare ? evenOdd : sides[random.Next(sides.Length)];
    }

    // Every gate the room shows: its crowd money at the lock drawn first — around the room's median times the fullness, spread
    // as between rounds — then told in flights at the room's share of the live rate, each flight its share of that money by its
    // frame's weight on the live ramp and a spread of its own: the gate's money is the owner's band whatever its flights drew,
    // and comes in on the ramp.
    private static void PlanCrowd(
        long roundId,
        ulong crowdSalt,
        XocDiaRoomShape shape,
        Func<int, bool> shows,
        XocDiaVirtualChips chips,
        TimeSpan window,
        int frames,
        double fullness,
        Dictionary<int, long>[] crowd)
    {
        var random = new Random(Seed(roundId, crowdSalt, 0));
        var ramp = new double[frames];
        for (var k = 0; k < frames; k++)
        {
            ramp[k] = XocDiaVirtualRhythm.Ramp((k + 1.0) / frames) - XocDiaVirtualRhythm.Ramp((double)k / frames);
        }

        foreach (var eid in Gates.All.Select(gate => (int)gate).Where(shows))
        {
            var family = XocDiaVirtualRhythm.FamilyOf(eid);
            var (median, spread) = shape.CrowdOf(family);
            var money = (long)Math.Round(median * fullness * Math.Exp(spread * Normal(random)) / chips.Unit) * chips.Unit;
            var chance = Math.Min(1, XocDiaVirtualRhythm.FlightsASecond(family) * shape.FlightScale * window.TotalSeconds * fullness / frames);
            var flights = new List<(int Frame, double Weight)>();
            for (var k = 0; k < frames; k++)
            {
                if (random.NextDouble() < chance)
                {
                    flights.Add((k, ramp[k] * Math.Exp(FlightSpread * Normal(random))));
                }
            }

            if (flights.Count == 0)
            {
                // Every gate gets money each round, as on the live table.
                flights.Add((random.Next(frames), 1));
            }

            // Shares of the gate's money, each whole thousands; the last flight takes what the others left.
            var weights = flights.Sum(flight => flight.Weight);
            var left = Math.Max(chips.Unit * flights.Count, money);
            for (var i = 0; i < flights.Count; i++)
            {
                var others = flights.Count - 1 - i;
                var amount = i == flights.Count - 1
                    ? left
                    : Math.Clamp(
                        (long)Math.Round(money * flights[i].Weight / weights / chips.Unit) * chips.Unit,
                        chips.Unit,
                        left - (chips.Unit * others));
                left -= amount;
                crowd[flights[i].Frame][eid] = amount;
            }
        }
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

    // A standard normal draw (Box–Muller).
    private static double Normal(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    private static int Seed(long roundId, ulong salt, long other) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)roundId ^ salt) ^ (ulong)other) & int.MaxValue);
}

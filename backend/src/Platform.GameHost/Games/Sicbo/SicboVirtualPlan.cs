using Games.Sicbo;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>What the virtual table shows bet in one frame of a round's betting time — what one <c>tbr</c> tells of it.</summary>
/// <param name="Crowd">The crowd's new money by gate, whole coins: one flight from the crowd each.</param>
/// <param name="Guests">The guests' new bets, under their ids: each flies from its seat, or from the crowd when it has none.</param>
internal sealed record SicboVirtualFrame(IReadOnlyDictionary<int, long> Crowd, IReadOnlyList<PlacedBet> Guests);

/// <summary>
/// A round of the virtual table (<see cref="SicboVirtualPlan.ForRound"/>): who is at the table, in the order they sit, and
/// what is shown bet in each <paramref name="Frame"/> of the betting time — frame k is what was bet in [k, k + 1) frames
/// after betting opened, told once it is over. The guests' bets are numbered in the order they are told.
/// </summary>
/// <param name="Guests">The bots at the table, in seating order: the richest first.</param>
internal sealed record SicboVirtualRound(long RoundId, TimeSpan Frame, IReadOnlyList<SicboBot> Guests, IReadOnlyList<SicboVirtualFrame> Frames);

/// <summary>
/// Draws a round of Sicbo's virtual table (owner, 2026-10-13: every Sicbo bot is display-only — "tiền cược với bot có thể fake
/// kiểu sicbo người dùng không check được … cho server nhẹ nhàng nhất có thể"). Pure: the same round, roster, fullness, seats
/// and guests' money give the same round, on every host; no clock, no database, no ledger. Its draws come from seeds derived
/// from the round's id (<see cref="Random"/>: no money depends on them). The shape is the live table's
/// (<see cref="SicboLiveShape"/>):
/// <list type="bullet">
/// <item><b>Guests:</b> the crowd names CrowdNames gives Sicbo when Crowd:Uses names Sicbo's (SicboCrowd.GuestsAt: seat
///   candidates holding the seat band, standing guests below it); otherwise bots of the roster at the table in sessions of
///   <see cref="SessionRounds"/> rounds (<see cref="Guests"/>), about
///   <see cref="GuestsAtPeak"/> of them at the peak and never fewer than <see cref="FewestGuests"/>. They sit the richest
///   first, as the live table seats its seven richest — so nobody left standing in the players list holds more than a seated
///   bot (owner, 2026-10-13: "người chơi cùng bàn lại nhiều tiền hơn người ngồi ghế"). Their money is spread as a real
///   table's (<see cref="SicboVirtualTable.InitialMoney"/>): the seven richest of a full table hold tens of millions to 200
///   million, most of the others a few million.</item>
/// <item><b>Seated guests:</b> the richest, in the seats the players leave, bet as the live seats did — most rounds, about five
///   entries a round, a gate or two an entry, often one they hold already, Tổng and Bộ ba most, a chip or two of about 50K —
///   never past their money down to the richest guest left standing, who bets nothing, nor to the least a guest holds
///   (<see cref="SicboVirtualTable.LeastMoney"/>), nor past a gate's limit: no one in the players list outshines a seat.</item>
/// <item><b>The crowd</b> ("a"): every gate, its money around the live median times the fullness, in flights spread over the
///   betting time at <see cref="FlightShare"/> of the live rate — some 15 gates every 400 ms at the peak, live 23 — the money
///   ramping up to the close as live, each flight a sum of chips with the live count of chips and, as often as live, a small
///   chip in it.</item>
/// </list>
/// </summary>
internal static class SicboVirtualPlan
{
    /// <summary>The guests at the table at the peak (the audience full): with it, the count shows ~1,100 as live.</summary>
    public const int GuestsAtPeak = 100;

    /// <summary>The fewest guests at the table, in the small hours.</summary>
    public const int FewestGuests = 40;

    /// <summary>
    /// The rounds a guest stays at a time before it may leave, about five minutes (owner, 2026-10-13: "bot ngồi ghế ít đổi chỗ
    /// quá" — at 20 rounds, 96 % of the seats stayed as they were from one round to the next). With the richest seated, a
    /// seat changes when a seated guest leaves or a richer one comes: one or two of the seven a round, at any hour, with a
    /// roster larger than the table (a roster no larger keeps every bot at the table, and the seven richest in the seats).
    /// </summary>
    public const int SessionRounds = 5;

    /// <summary>
    /// The share of the live table's crowd flights the virtual table flies (owner, 2026-10-13: "hạ nhẹ số lượng hiệu ứng chip
    /// bay vào"): two thirds — the same money in fewer flights, each larger, each with the live count of chips.
    /// </summary>
    public const double FlightShare = 2.0 / 3;

    /// <summary>
    /// The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: the live flights' p75 is ~5
    /// times their p25 in every family (Appendix A).
    /// </summary>
    public const double FlightSpread = 1.2;

    private const ulong PresenceScale = 10_000;
    private const ulong OffsetSalt = 0x5EA7_0FF5_E7A1_0001UL;
    private const ulong SeatSalt = 0x5EA7_5EA7_0000_0002UL;
    private const ulong CrowdSalt = 0xC20D_0A11_0000_0003UL;

    /// <summary>
    /// The round <paramref name="roundId"/> as the virtual table shows it: <paramref name="guests"/> at the table (the crowd
    /// names CrowdNames gives Sicbo, or <see cref="Guests"/> of the bots' roster), its frames over a betting time of
    /// <paramref name="window"/>. <paramref name="fullness"/> is how full the table is, 1 at the evening peak (the audience's
    /// share of its peak): it scales the crowd's money and its flights. <paramref name="seats"/> are the seats the guests take
    /// beside the players at the table (the seven richest sit, a player or a guest alike: SicboRoom.SeatsFor),
    /// <paramref name="standingPlayersMoney"/> the most a player left standing holds. <paramref name="moneyOf"/> is a guest's
    /// money now: the guests sit by it, the richest first (ties: the lower id). The same round, guests, fullness, seats and
    /// money give the same round on every host.
    /// </summary>
    public static SicboVirtualRound ForRound(
        long roundId, TimeSpan window, TimeSpan frame, IReadOnlyList<SicboBot> guests, double fullness, int seats, long standingPlayersMoney, Func<long, long> moneyOf,
        int betPercent = SicboLiveShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(moneyOf);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seats, SicboWire.SeatCount);
        if (!(fullness > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(fullness), fullness, "A table is fuller than empty.");
        }

        var frames = FramesOf(window, frame);
        List<SicboBot> richestFirst = [.. guests.OrderByDescending(guest => moneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId)];
        var crowd = new Dictionary<int, long>[frames];
        var seated = new List<PlacedBet>[frames];
        for (var k = 0; k < frames; k++)
        {
            crowd[k] = [];
            seated[k] = [];
        }

        PlanSeats(roundId, richestFirst, Math.Min(seats, richestFirst.Count), standingPlayersMoney, frames, moneyOf, seated, betPercent);
        PlanCrowd(roundId, window, frames, fullness, crowd);

        // The guests' bets numbered in the order they are told: frame by frame, the guests' in seating order.
        long betId = 0;
        var told = new SicboVirtualFrame[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = new SicboVirtualFrame(crowd[k], [.. seated[k].Select(bet => bet with { BetId = ++betId })]);
        }

        return new SicboVirtualRound(roundId, frame, richestFirst, told);
    }

    /// <summary>
    /// The frames of a betting time: as many as fit, less the last — told at the close it would never fly (the narrator's
    /// last <c>tbr</c> comes a frame before it).
    /// </summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => Math.Max(1, (int)(window / frame) - 1);

    /// <summary>
    /// The bots of <paramref name="roster"/> at the table in round <paramref name="roundId"/>, in the roster's order: each bot
    /// comes for sessions of <see cref="SessionRounds"/> rounds, staggered by its id, so the table changes a few guests at a
    /// time; as many come as make <see cref="GuestsAtPeak"/> at the peak, <see cref="FewestGuests"/> at the least — every bot,
    /// from a roster smaller than that.
    /// </summary>
    public static IReadOnlyList<SicboBot> Guests(long roundId, IReadOnlyList<SicboBot> roster, double fullness)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (roster.Count == 0)
        {
            return [];
        }

        var wanted = Math.Clamp((int)Math.Round(GuestsAtPeak * fullness), FewestGuests, GuestsAtPeak);
        var threshold = (ulong)Math.Round(Math.Min(1.0, (double)wanted / roster.Count) * PresenceScale);
        var here = new List<SicboBot>();
        foreach (var bot in roster)
        {
            var offset = (long)(BotPresence.Mix((ulong)bot.PlayerId ^ OffsetSalt) % SessionRounds);
            if (Here(bot.PlayerId, Math.Max(0, roundId + offset) / SessionRounds, threshold))
            {
                here.Add(bot);
            }
        }

        return here;
    }

    // Whether a bot is at the table for a session: a share `threshold` of the bots, drawn anew each session.
    private static bool Here(long botId, long session, ulong threshold) =>
        threshold >= PresenceScale
        || BotPresence.Mix(((ulong)botId * 0x9E3779B97F4A7C15UL) ^ ((ulong)session * 0xC2B2AE3D27D4EB4FUL)) % PresenceScale < threshold;

    // The guests who sit — the richest, `sitting` of them — bet as the live seats did, each from its own seed, never below the
    // money of the richest left standing — a guest, who bets nothing, or a player (`standingPlayersMoney`) — nor below the
    // least a guest holds: nobody in the players list is shown richer than a seated guest, through the betting and after it.
    private static void PlanSeats(
        long roundId, List<SicboBot> guests, int sitting, long standingPlayersMoney, int frames, Func<long, long> moneyOf, List<PlacedBet>[] seated, int betPercent)
    {
        var floor = Math.Max(
            Math.Max(SicboVirtualTable.LeastMoney, standingPlayersMoney), sitting < guests.Count ? moneyOf(guests[sitting].PlayerId) : 0);
        foreach (var guest in guests.Take(sitting))
        {
            var random = new Random(Seed(roundId, SeatSalt, guest.PlayerId));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var entries = (int)Math.Round(SicboLiveShape.SeatEntriesMedian * Math.Exp(SicboLiveShape.SeatEntriesSpread * Normal(random)));
            var available = moneyOf(guest.PlayerId) - floor;
            var held = new Dictionary<int, long>();
            foreach (var frame in DistinctFrames(Math.Clamp(entries, 1, Math.Min(SicboLiveShape.SeatEntriesMost, frames)), frames, random))
            {
                var entry = new List<int>();
                var gates = 1 + Pick(SicboLiveShape.SeatGatesAnEntry, random);
                for (var i = 0; i < gates; i++)
                {
                    var gate = SeatGate(held, entry, random);
                    var amount = SicboChips.Shape(
                        (long)Math.Min(SicboLiveShape.SeatAmountMost, SicboLiveShape.SeatAmountMedian * Math.Exp(SicboLiveShape.SeatAmountSpread * Normal(random))),
                        1 + Pick(SicboLiveShape.SeatChips, random),
                        RoundChip);
                    if (random.Next(100) < SicboLiveShape.SeatSmallChipShare)
                    {
                        amount = SicboChips.WithSmallChip(amount, SmallChip(random));
                    }

                    var stake = held.GetValueOrDefault(gate) + amount;
                    if (entry.Contains(gate) || amount > available || stake > GateLimits.Measured.Of(gate))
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

    // A seat's gate: one it holds, as often as live, or a new one of the seats' families.
    private static int SeatGate(Dictionary<int, long> held, List<int> entry, Random random)
    {
        var again = held.Keys.Where(gate => !entry.Contains(gate)).Order().ToList();
        if (again.Count > 0 && random.Next(100) < SicboLiveShape.SeatAddsToHeld)
        {
            return again[random.Next(again.Count)];
        }

        var families = Enum.GetValues<GateFamily>();
        var family = families[Pick([.. families.Select(SicboLiveShape.SeatShare)], random)];
        var gates = Gates.All.Where(gate => SicboLiveShape.FamilyOf(gate.Kind) == family).ToList();
        return gates[random.Next(gates.Count)].Id;
    }

    // Every gate's crowd money: its live median times the fullness, spread as live between rounds, told in flights at
    // FlightShare of the live rate on the live ramp, each flight a sum of chips — what is cut off by its chips is carried to the
    // gate's next flights.
    private static void PlanCrowd(long roundId, TimeSpan window, int frames, double fullness, Dictionary<int, long>[] crowd)
    {
        var random = new Random(Seed(roundId, CrowdSalt, 0));
        var weights = new double[frames];
        for (var k = 0; k < frames; k++)
        {
            weights[k] = SicboLiveShape.Ramp((k + 1.0) / frames) - SicboLiveShape.Ramp((double)k / frames);
        }

        foreach (var gate in Gates.All)
        {
            var family = SicboLiveShape.FamilyOf(gate.Kind);
            var left = SicboLiveShape.GateMedians[gate.Id - 1] * fullness * Math.Exp(SicboLiveShape.TotalSpread(family) * Normal(random));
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
                // Every gate gets money each round, as on the live table (52 of 52 in 18 of 18 rounds).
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
                crowd[k][gate.Id] = amount;
            }
        }
    }

    /// <summary>
    /// A crowd flight of a gate of <paramref name="family"/> near <paramref name="wanted"/>: as many chips as the live flights of
    /// the family had (<see cref="SicboLiveShape.Chips"/>), and a small chip in it — its thousands not 0 — as often as theirs
    /// (<see cref="SicboLiveShape.SmallChipShare"/>), none otherwise.
    /// </summary>
    private static long Flight(double wanted, GateFamily family, Random random)
    {
        var chips = 1 + Pick(SicboLiveShape.Chips(family), random);
        var near = (long)Math.Min(wanted, MaxWanted);
        return random.Next(100) < SicboLiveShape.SmallChipShare(family)
            ? SicboChips.WithSmallChip(SicboChips.Shape(near, chips, SicboChips.Smallest), SmallChip(random))
            : SicboChips.Shape(near, chips, RoundChip);
    }

    /// <summary>
    /// What a crowd flight's chips keep of what it meant, on average, by family — a flight of one chip keeps the chip below:
    /// the plan's own <see cref="Flight"/>, measured once on flights the size the family's flights have at the peak (a gate's
    /// live median money over its flights a round, <see cref="FlightsASecond"/>). The plan asks for that much more than it
    /// means, so that a gate's money comes out as meant on average — not short, and not late on the ramp, which the shortfall
    /// carried to the gate's next flights made it.
    /// </summary>
    private static readonly Dictionary<GateFamily, double> KeptShare = Enum.GetValues<GateFamily>().ToDictionary(family => family, MeasureKept);

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak: <see cref="FlightShare"/> of the live table's.</summary>
    private static double FlightsASecond(GateFamily family) => FlightShare * SicboLiveShape.EntriesASecond(family);

    private static double MeasureKept(GateFamily family)
    {
        const int Draws = 20_000;
        var flights = FlightsASecond(family) * SicboLiveShape.Window.TotalSeconds;
        var share = Gates.All.Where(gate => SicboLiveShape.FamilyOf(gate.Kind) == family)
            .Average(gate => SicboLiveShape.GateMedians[gate.Id - 1] / flights);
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

    /// <summary>A bound on one flight's wanted amount, far above any the live table showed (15.9 million): a draw's far tail.</summary>
    private const double MaxWanted = 1e9;

    /// <summary>The smallest chip of an amount without a small chip in it: 10K.</summary>
    private const long RoundChip = 10_000;

    private const int KeptSeed = 3_979;

    private static long SmallChip(Random random) => random.Next(2) == 0 ? SicboChips.Smallest : SicboChips.Five;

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

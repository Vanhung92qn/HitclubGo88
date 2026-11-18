using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua;

/// <summary>One chip entry a guest is shown putting down: one gate, one amount — never a bet, a row or a ledger entry.</summary>
internal readonly record struct BauCuaVirtualBet(long PlayerId, int Gate, long Amount);

/// <summary>
/// A round of the virtual table (<see cref="BauCuaVirtualPlan.ForRound"/>): its guests, in the order given, and what they are
/// shown betting in each <paramref name="Frame"/> of the betting time — frame k is what was put down in [k, k + 1) frames after
/// betting opened, told once it is over. What a guest cannot afford, or a seated guest may not spend, is the table's to leave
/// out (<see cref="BauCuaVirtualTable"/>).
/// </summary>
internal sealed record BauCuaVirtualRound(long Gn, TimeSpan Frame, IReadOnlyList<BauCuaBot> Guests, IReadOnlyList<IReadOnlyList<BauCuaVirtualBet>> Frames);

/// <summary>
/// Draws a round of Bầu Cua's virtual table (docs/THIET-KE-BAU-CUA.md §4.11; owner, 2026-10-15: as Sicbo's, near 100 at the
/// table). Pure: the same round and guests give the same round on every host — no clock, no database, no ledger, no money;
/// its draws come from seeds derived from the round's number (<see cref="Random"/>: no money depends on them). The shape is
/// the live table's (<see cref="BauCuaLiveShape"/>, §11):
/// <list type="bullet">
/// <item><b>Guests</b> are given: the crowd's names the bot layer puts at the table (BauCuaCrowd, CrowdNames).</item>
/// <item><b>Bets:</b> a guest bets in a round as often as the live table's players with money did, its entries as many,
///   on the gates and of the amounts the live table's were, spread over the betting time on its ramp.</item>
/// <item><b>Money</b> a guest comes with: a seat's name the seats' (<see cref="SeatMoney"/>), a standing guest the live
///   table's (<see cref="InitialMoney"/>).</item>
/// </list>
/// </summary>
internal static class BauCuaVirtualPlan
{
    private const ulong BetSalt = 0xBA0C_0A00_0000_0003UL;
    private const ulong MoneySalt = 0xBA0C_0A00_0000_0004UL;
    private const ulong SeatSalt = 0xBA0C_0A00_0000_0005UL;

    /// <summary>
    /// The round <paramref name="gn"/> as the virtual table shows it: the bets of its <paramref name="guests"/> (everybody at the
    /// table but the players: the seats' names and the standing guests), its frames over a betting time of <paramref name="window"/>.
    /// </summary>
    /// <param name="betChance">The share of the guests that bet a round: the bot settings', or the live table's.</param>
    public static BauCuaVirtualRound ForRound(
        long gn, TimeSpan window, TimeSpan frame, IReadOnlyList<BauCuaBot> guests, double betChance = BauCuaLiveShape.BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frame, TimeSpan.Zero);
        var frames = FramesOf(window, frame);
        var told = new List<BauCuaVirtualBet>[frames];
        for (var k = 0; k < frames; k++)
        {
            told[k] = [];
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(gn, BetSalt, guest.PlayerId));
            if (random.NextDouble() >= betChance)
            {
                continue;
            }

            var entries = Pick(BauCuaLiveShape.EntriesARound, random);
            for (var i = 0; i < entries; i++)
            {
                var k = Math.Min(frames - 1, (int)(BauCuaLiveShape.TimeOf(random.NextDouble()) * frames));
                var gate = PickIndex(BauCuaLiveShape.GateWeights, random);
                var amount = Pick(BauCuaLiveShape.EntryAmounts, random);
                told[k].Add(new BauCuaVirtualBet(guest.PlayerId, gate, amount));
            }
        }

        return new BauCuaVirtualRound(gn, frame, guests, told);
    }

    /// <summary>
    /// The frames of a betting time: as many as fit, less the last — told at the close it would never fly (the narrator's
    /// last telling comes a frame before it).
    /// </summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => Math.Max(1, (int)(window / frame) - 1);

    /// <summary>
    /// The money a guest comes to the table with, drawn from its id: the live table's players' (<see cref="BauCuaLiveShape.GoldAt"/>)
    /// — a fifth with nothing, half under 100K, a tenth over 5 million —, in whole thousands.
    /// </summary>
    public static long InitialMoney(long botId) =>
        BauCuaLiveShape.GoldAt((BotPresence.Mix(BotPresence.Mix((ulong)botId ^ MoneySalt)) >> 11) * (1.0 / (1UL << 53)));

    /// <summary>The least a seat's name comes to the table with (owner, 2026-10-16: Bầu Cua's seats 20 to 200 million, choice A).</summary>
    public const long SeatLeast = 20_000_000;

    /// <summary>The most a seat's name comes to the table with.</summary>
    public const long SeatMost = 200_000_000;

    /// <summary>
    /// The money a seat's name comes to the table with, drawn from its id: between <see cref="SeatLeast"/> and
    /// <see cref="SeatMost"/>, spread evenly in log — the seats a staircase, as a real table's richest are —, in whole thousands.
    /// </summary>
    public static long SeatMoney(long nameId)
    {
        var u = (BotPresence.Mix(BotPresence.Mix((ulong)nameId ^ SeatSalt)) >> 11) * (1.0 / (1UL << 53));
        var money = SeatLeast * Math.Pow((double)SeatMost / SeatLeast, u);
        return Math.Clamp((long)(money / 1_000) * 1_000, SeatLeast, SeatMost);
    }

    // A value drawn by its weight.
    private static T Pick<T>(IReadOnlyList<(T Value, int Weight)> table, Random random)
    {
        var roll = random.Next(table.Sum(entry => entry.Weight));
        foreach (var (value, weight) in table)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    // An index drawn by its weight.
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

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    private static int Seed(long gn, ulong salt, long other) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)gn ^ salt) ^ (ulong)other) & int.MaxValue);
}

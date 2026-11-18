using Games.Qilin;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Qilin;

namespace Platform.GameHost.Games.Qilin;

/// <summary>A bet a guest is shown putting down: never a bet, a row or a ledger entry.</summary>
/// <param name="PlacedMs">How long after the round opened it is put down.</param>
internal readonly record struct QilinVirtualBet(long PlayerId, Gate Gate, long Stake, long PlacedMs);

/// <summary>
/// Draws what the guests of a round are shown betting (docs/THIET-KE-QILIN.md §12). Pure: the same round and guests give the same bets on every host,
/// from seeds derived from the round's number (<see cref="Random"/>: no money depends on them). 🔴 It takes the round's number and the names, never its
/// throw: nothing a guest bets depends on where the qilin stops, and every bet comes before the close (<see cref="BettingShare"/>). The numbers are a
/// proposal, not a measure: the game was never measured live.
/// </summary>
internal static class QilinVirtualPlan
{
    /// <summary>How many of a table's guests bet in a round, per cent.</summary>
    public const int BetChance = 55;

    /// <summary>The bets come in the first part of the betting time: nobody's last click is shown after the close.</summary>
    public const double BettingShare = 0.9;

    /// <summary>The least a guest comes to the table with.</summary>
    public const long LeastMoney = 1_000_000;

    /// <summary>The most a guest comes to the table with.</summary>
    public const long MostMoney = 200_000_000;

    private const ulong BetSalt = 0x0508_7000_0000_0001UL;
    private const ulong MoneySalt = 0x0508_7000_0000_0002UL;

    // How many gates a bettor puts chips on: mostly one, now and then a colour and a parity together.
    private static readonly (int Gates, int Weight)[] GateCounts = [(1, 60), (2, 32), (3, 8)];

    // Which gates, by how often people pick them: the 1:2 Chẵn and Lẻ most, then the 1:3 Tím and Lam, the 1:5 Đỏ, the 1:10 Vàng and Hồng
    // least (the rules picture's odds).
    private static readonly (Gate Gate, int Weight)[] GateWeights =
    [
        (Gate.Even, 24), (Gate.Odd, 24), (Gate.Purple, 14), (Gate.Blue, 14), (Gate.Red, 11), (Gate.Yellow, 7), (Gate.Pink, 6),
    ];

    // The client's chips (QilinWire.Chips: 1K to 100M), by how often a guest stakes them; the big ones rarely.
    private static readonly (long Chip, int Weight)[] Chips =
    [
        (1_000, 8), (5_000, 16), (10_000, 24), (50_000, 14), (100_000, 14), (500_000, 11), (1_000_000, 7), (5_000_000, 4), (10_000_000, 2),
    ];

    // How many times the chip is clicked on a gate.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    /// <summary>The bets of round <paramref name="gn"/>, in the order they are put down, over a betting time of <paramref name="betting"/>.</summary>
    public static IReadOnlyList<QilinVirtualBet> ForRound(long gn, TimeSpan betting, IReadOnlyList<QilinBot> guests) =>
        ForRound(gn, betting, guests, BetChance);

    /// <summary>The round's bets (as the overload without a share), <paramref name="betChance"/> per cent of the guests betting: the bot settings'.</summary>
    public static IReadOnlyList<QilinVirtualBet> ForRound(long gn, TimeSpan betting, IReadOnlyList<QilinBot> guests, int betChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var window = betting.TotalMilliseconds * BettingShare;
        var bets = new List<QilinVirtualBet>();
        foreach (var guest in guests)
        {
            var random = new Random(Seed(gn, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var gates = new HashSet<Gate>();
            var wanted = Pick(GateCounts, random);
            while (gates.Count < wanted)
            {
                gates.Add(Pick(GateWeights, random));
            }

            foreach (var gate in gates.Order())
            {
                // Later rather than earlier, as people do.
                bets.Add(new QilinVirtualBet(guest.PlayerId, gate, Pick(Chips, random) * Pick(Clicks, random), (long)(Math.Pow(random.NextDouble(), 0.6) * window)));
            }
        }

        return [.. bets.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate)];
    }

    /// <summary>The money a guest comes to the table with, from its id: spread evenly in log, in whole thousands, so that a table's money does not bunch.</summary>
    public static long InitialMoney(long botId)
    {
        var u = (BotPresence.Mix(BotPresence.Mix((ulong)botId ^ MoneySalt)) >> 11) * (1.0 / (1UL << 53));
        var money = LeastMoney * Math.Pow((double)MostMoney / LeastMoney, u);
        return Math.Clamp((long)(money / 1_000) * 1_000, LeastMoney, MostMoney);
    }

    private static T Pick<T>((T Value, int Weight)[] table, Random random)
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

    private static int Seed(long gn, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)gn ^ BetSalt) ^ (ulong)playerId) & int.MaxValue);
}

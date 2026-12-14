using Games.Aviator;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>A bet a guest is shown putting down: never a bet, a row or a ledger entry.</summary>
/// <param name="PlacedMs">How long after the round opened it is put down.</param>
/// <param name="TargetRate">The rate it leaves at, whole hundredths, drawn on its own: told only once the bird has flown past it.</param>
internal readonly record struct AviatorSunPhungVirtualBet(long PlayerId, int Panel, long Stake, long PlacedMs, int TargetRate);

/// <summary>
/// Draws what the guests of a round are shown doing (docs/THIET-KE-AVIATOR.md §14). Pure: the same round and guests give the same bets on every host, from seeds derived from
/// the round's number (<see cref="Random"/>: no money depends on them). 🔴 It takes no crash point and no flight: a target is a person's plan, so that whether the bird gets
/// there depends on the flight alone. The numbers are a proposal, not a measure: the game was never measured live (§14 says what to change).
/// </summary>
internal static class AviatorSunPhungVirtualPlan
{
    /// <summary>How many of a table's guests bet in a round, per cent.</summary>
    public const int BetChance = 60;

    /// <summary>How many of those bet on both panels, per cent.</summary>
    public const int SecondPanelChance = 25;

    /// <summary>The bets come in the first part of the betting time: nobody's last click is shown after the close.</summary>
    public const double BettingShare = 0.9;

    /// <summary>The least a guest comes to the table with.</summary>
    public const long LeastMoney = 1_000_000;

    /// <summary>The most a guest comes to the table with.</summary>
    public const long MostMoney = 200_000_000;

    /// <summary>The lowest rate a guest leaves at when it picks no round number: under the client's first bubbles, as a nervous hand.</summary>
    public const int LeastTarget = 105;

    /// <summary>The share of targets that are a round number, as an automatic rate set by hand is (per cent).</summary>
    private const int RoundTargetChance = 35;

    /// <summary>The tail of the other targets: P(target ≥ x) = (least ÷ x)^this, half of them under about 1.79.</summary>
    private const double TargetTail = 1.3;

    private const ulong BetSalt = 0xA71A_7000_0000_0001UL;
    private const ulong MoneySalt = 0xA71A_7000_0000_0002UL;

    // The chips of the client (AviatorGamePlayBetChip: 1K to 50M), by how often a guest stakes them.
    private static readonly (long Stake, int Weight)[] Stakes =
    [
        (1_000, 10), (5_000, 20), (10_000, 25), (50_000, 20), (100_000, 12), (500_000, 8), (1_000_000, 4), (5_000_000, 1),
    ];

    private static readonly (int Rate, int Weight)[] RoundTargets =
    [
        (110, 6), (120, 10), (130, 8), (150, 16), (200, 28), (300, 12), (500, 10), (1_000, 7), (2_000, 3),
    ];

    /// <summary>The bets of round <paramref name="gn"/>, in the order they are put down, over a betting time of <paramref name="betting"/>.</summary>
    public static IReadOnlyList<AviatorSunPhungVirtualBet> ForRound(long gn, TimeSpan betting, IReadOnlyList<AviatorBot> guests) =>
        ForRound(gn, betting, guests, BetChance);

    /// <summary>The round's bets (as the overload without a share), <paramref name="betChance"/> per cent of the guests betting: the bot settings'.</summary>
    public static IReadOnlyList<AviatorSunPhungVirtualBet> ForRound(long gn, TimeSpan betting, IReadOnlyList<AviatorBot> guests, int betChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var window = betting.TotalMilliseconds * BettingShare;
        var bets = new List<AviatorSunPhungVirtualBet>();
        foreach (var guest in guests)
        {
            var random = new Random(Seed(gn, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var panel = random.Next(100) < 60 ? 1 : 2;
            bets.Add(Bet(guest, panel, window, random));
            if (random.Next(100) < SecondPanelChance)
            {
                bets.Add(Bet(guest, 3 - panel, window, random));
            }
        }

        return [.. bets.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Panel)];
    }

    /// <summary>The money a guest comes to the table with, from its id: spread evenly in log, in whole thousands, so that a table's money does not bunch.</summary>
    public static long InitialMoney(long botId)
    {
        var u = (BotPresence.Mix(BotPresence.Mix((ulong)botId ^ MoneySalt)) >> 11) * (1.0 / (1UL << 53));
        var money = LeastMoney * Math.Pow((double)MostMoney / LeastMoney, u);
        return Math.Clamp((long)(money / 1_000) * 1_000, LeastMoney, MostMoney);
    }

    private static AviatorSunPhungVirtualBet Bet(AviatorBot guest, int panel, double window, Random random) => new(
        guest.PlayerId,
        panel,
        Pick(Stakes, random),
        // Later rather than earlier, as people do.
        (long)(Math.Pow(random.NextDouble(), 0.6) * window),
        Target(random));

    private static int Target(Random random)
    {
        if (random.Next(100) < RoundTargetChance)
        {
            return Pick(RoundTargets, random);
        }

        var drawn = LeastTarget / Math.Pow(1 - random.NextDouble(), 1 / TargetTail);
        return (int)Math.Min(drawn, BetAdmission.MostAutoRate);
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

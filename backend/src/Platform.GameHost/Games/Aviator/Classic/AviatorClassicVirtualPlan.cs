using Games.Aviator;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>A bet a guest is shown putting down: never a bet, a row or a ledger entry.</summary>
/// <param name="PlacedMs">How long after the round opened it is put down.</param>
/// <param name="TargetRate">The rate it leaves at, whole hundredths, drawn on its own: told only once the bird has flown to it.</param>
internal sealed record AviatorClassicVirtualBet(AviatorClassicGuest Guest, int Panel, long Stake, long PlacedMs, int TargetRate);

/// <summary>
/// Draws what the guests of a Classic round are shown doing (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8). Pure: the same round and guests give
/// the same bets on every host and after a restart, from seeds derived from the round's number (<see cref="Random"/>: no money depends on
/// them). 🔴 It takes no crash point and no flight: a target is a person's plan, so whether the bird gets there depends on the flight alone.
/// </summary>
internal static class AviatorClassicVirtualPlan
{
    /// <summary>How many of the table's guests bet in a round without bot settings (a test's configuration), per cent.</summary>
    public const int BetPercent = 60;

    /// <summary>How many of those bet on both panels, per cent.</summary>
    public const int SecondPanelPercent = 25;

    /// <summary>The bets come in the first part of the betting time: nobody's last click is shown after the close.</summary>
    public const double BettingShare = 0.9;

    /// <summary>The lowest rate a guest leaves at when it picks no round number: a nervous hand.</summary>
    public const int LeastTarget = 105;

    /// <summary>The share of targets that are a round number, as an automatic rate set by hand is (per cent).</summary>
    private const int RoundTargetPercent = 35;

    /// <summary>The tail of the other targets: P(target ≥ x) = (least ÷ x)^this, half of them under about 1.79.</summary>
    private const double TargetTail = 1.3;

    private const ulong BetSalt = 0xA71A_2506_0000_0001UL;

    private static readonly (long Stake, int Weight)[] Stakes =
    [
        (1_000, 10), (5_000, 20), (10_000, 25), (50_000, 20), (100_000, 12), (500_000, 8), (1_000_000, 4), (5_000_000, 1),
    ];

    private static readonly (int Rate, int Weight)[] RoundTargets =
    [
        (110, 6), (120, 10), (130, 8), (150, 16), (200, 28), (300, 12), (500, 10), (1_000, 7), (2_000, 3),
    ];

    /// <summary>
    /// The bets of round <paramref name="gn"/>, in the order they are put down, over a betting time of <paramref name="betting"/>,
    /// <paramref name="betPercent"/> per cent of the guests betting.
    /// </summary>
    public static IReadOnlyList<AviatorClassicVirtualBet> ForRound(long gn, TimeSpan betting, IReadOnlyList<AviatorClassicGuest> guests, int betPercent)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var window = betting.TotalMilliseconds * BettingShare;
        var bets = new List<AviatorClassicVirtualBet>();
        foreach (var guest in guests)
        {
            var random = new Random((int)(BotPresence.Mix(BotPresence.Mix((ulong)gn ^ BetSalt) ^ (ulong)guest.PlayerId) & int.MaxValue));
            if (random.Next(100) >= betPercent)
            {
                continue;
            }

            var panel = random.Next(100) < 60 ? BetAdmission.PanelOne : BetAdmission.PanelTwo;
            bets.Add(Bet(guest, panel, window, random));
            if (random.Next(100) < SecondPanelPercent)
            {
                bets.Add(Bet(guest, BetAdmission.PanelOne + BetAdmission.PanelTwo - panel, window, random));
            }
        }

        return [.. bets.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.Guest.PlayerId).ThenBy(bet => bet.Panel)];
    }

    private static AviatorClassicVirtualBet Bet(AviatorClassicGuest guest, int panel, double window, Random random) => new(
        guest,
        panel,
        Pick(Stakes, random),
        // Later rather than earlier, as people do.
        (long)(Math.Pow(random.NextDouble(), 0.6) * window),
        Target(random));

    private static int Target(Random random)
    {
        if (random.Next(100) < RoundTargetPercent)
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
}

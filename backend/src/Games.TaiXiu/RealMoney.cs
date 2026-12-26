using Games.TaiXiu.Md5;

namespace Games.TaiXiu;

/// <summary>
/// A real player's bet in a round still taking bets, and what its own side took after it (<paramref name="Later"/>): balancing gives the
/// heavier side's last coins back first, so those two numbers say what this bet would get back.
/// </summary>
public readonly record struct StandingBet(long PlayerId, Side Side, long Amount, long Later);

/// <summary>
/// What the house keeps of the real players' stakes on each side's win, were the betting to stop now — for the admin's page alone; no money
/// moves by it. The whole round is balanced, the crowd's and the bots' coins with the real ones; of the outcome only the real players'
/// part is counted. The same rules as <see cref="RoundRules.Resolve"/>, which the settlement pays by, without reading every bet of the round
/// (RealMoneyTests holds the two together). Pure.
/// </summary>
public static class RealMoney
{
    /// <param name="tai">Everything staked on Tài, whoever staked it.</param>
    /// <param name="xiu">Everything staked on Xỉu.</param>
    /// <param name="bets">Every real player's bet of the round.</param>
    /// <returns>+ the house keeps, − it pays out of what is not theirs: were Tài to win, were Xỉu to win.</returns>
    public static (long Tai, long Xiu) HouseKeeps(long tai, long xiu, IReadOnlyList<StandingBet> bets, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var heavier = tai > xiu ? Side.Tai : Side.Xiu;
        var excess = Math.Abs(checked(tai - xiu));
        var matched = new Dictionary<(long Player, Side Side), long>();
        foreach (var bet in bets)
        {
            var refund = bet.Side == heavier ? Math.Clamp(excess - bet.Later, 0, bet.Amount) : 0;
            matched[(bet.PlayerId, bet.Side)] = checked(matched.GetValueOrDefault((bet.PlayerId, bet.Side)) + bet.Amount - refund);
        }

        return (KeptIf(Side.Tai), KeptIf(Side.Xiu));

        long KeptIf(Side winner) => matched.Sum(m => m.Key.Side == winner ? RoundRules.RakeOf(m.Value, rakeBasisPoints) - m.Value : m.Value);
    }

    /// <summary>
    /// The same question of a Tài Xỉu MD5 round, which balances nothing: the house takes every bet whole and returns
    /// <see cref="Md5Settlement.ReturnOf"/> of each on the side that wins.
    /// </summary>
    public static (long Tai, long Xiu) HouseKeepsWhole(IReadOnlyList<StandingBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var staked = bets.Sum(bet => bet.Amount);
        return (staked - ReturnedIf(Side.Tai), staked - ReturnedIf(Side.Xiu));

        long ReturnedIf(Side winner) => bets.Where(bet => bet.Side == winner).Sum(bet => Md5Settlement.ReturnOf(bet.Amount));
    }
}

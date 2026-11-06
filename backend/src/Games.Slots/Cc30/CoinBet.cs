namespace Games.Slots.Cc30;

/// <summary>
/// A bet of the cc30 slot family ("mitek", docs/HOP-DONG-SLOT-CC30.md §4): a bet level, whose key prices one coin, and an
/// extra level, whose key is how many coins one spin costs. The client names a bet by the two keys joined (<c>betId</c>
/// "15": bet level 1, extra level 5; BetData.ts:76-78) and charges coin × coins (BetData.ts:68-70). A win of c coins pays
/// c × the coin: the extra level changes the symbols, never the price of a coin.
/// </summary>
/// <param name="BetLevel">The bet level's key, 1 for the cheapest coin.</param>
/// <param name="ExtraLevel">The extra level's key, 1 for the fewest coins.</param>
/// <param name="Coin">What one coin is worth at this bet level.</param>
/// <param name="Coins">How many coins one spin costs at this extra level.</param>
public readonly record struct CoinBet(int BetLevel, int ExtraLevel, long Coin, int Coins)
{
    /// <summary>What a spin costs: the coin times the coins.</summary>
    public long TotalBet => checked(Coin * Coins);

    /// <summary>The client's name for this bet: the two keys joined.</summary>
    public string Id => string.Concat(BetLevel.ToString(System.Globalization.CultureInfo.InvariantCulture), ExtraLevel.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>What <paramref name="coins"/> coins pay at this bet.</summary>
    public long Pay(long coins) => checked(coins * Coin);
}

/// <summary>
/// A version's bets: the coin of each bet level and the coins of each extra level, keyed from 1. The client takes each
/// key as the first character of its entry (Director.ts:404-416), so a version has at most nine of either.
/// </summary>
public sealed class BetLadder
{
    /// <param name="coins">Each bet level's coin, from level 1, ascending.</param>
    /// <param name="extraCoins">Each extra level's coins a spin, from level 1, ascending.</param>
    public BetLadder(IReadOnlyList<long> coins, IReadOnlyList<int> extraCoins)
    {
        ArgumentNullException.ThrowIfNull(coins);
        ArgumentNullException.ThrowIfNull(extraCoins);
        if (coins.Count is < 1 or > 9 || extraCoins.Count is < 1 or > 9)
        {
            throw new ArgumentException("A ladder has one to nine levels: the client keys each by one character.");
        }

        if (coins.Any(coin => coin < 1) || extraCoins.Any(count => count < 1))
        {
            throw new ArgumentException("A coin and a spin's coins are whole and above zero.");
        }

        if (!coins.Zip(coins.Skip(1)).All(pair => pair.First < pair.Second) || !extraCoins.Zip(extraCoins.Skip(1)).All(pair => pair.First < pair.Second))
        {
            throw new ArgumentException("A ladder ascends.");
        }

        Coins = [.. coins];
        ExtraCoins = [.. extraCoins];
    }

    /// <summary>Each bet level's coin: level <c>n</c> at index <c>n − 1</c>.</summary>
    public IReadOnlyList<long> Coins { get; }

    /// <summary>Each extra level's coins a spin: level <c>n</c> at index <c>n − 1</c>.</summary>
    public IReadOnlyList<int> ExtraCoins { get; }

    /// <summary>The bet of these two levels; null for a level this version does not have.</summary>
    public CoinBet? At(int betLevel, int extraLevel) =>
        betLevel >= 1 && betLevel <= Coins.Count && extraLevel >= 1 && extraLevel <= ExtraCoins.Count
            ? new CoinBet(betLevel, extraLevel, Coins[betLevel - 1], ExtraCoins[extraLevel - 1])
            : null;

    /// <summary>The bet a client's <c>betId</c> names: exactly the two keys, each a level of this version; null otherwise.</summary>
    public CoinBet? Of(string? betId)
    {
        if (betId is not { Length: 2 } || !char.IsAsciiDigit(betId[0]) || !char.IsAsciiDigit(betId[1]))
        {
            return null;
        }

        return At(betId[0] - '0', betId[1] - '0');
    }
}

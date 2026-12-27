namespace Games.Slots.Cc30;

/// <summary>
/// A bet of the cc30 slot family ("mitek", docs/HOP-DONG-SLOT-CC30.md §4): a bet level, whose key prices one coin, and an
/// extra level, whose key is how many coins one spin costs. The client names a bet by the two keys joined (<c>betId</c>
/// "15": bet level 1, extra level 5; BetData.ts:76-78) and charges coin × coins (BetData.ts:68-70). A win of c coins pays
/// c × the coin: the extra level changes the symbols, never the price of a coin.
/// </summary>
/// <param name="BetLevel">The bet level's key, 1 for the cheapest coin.</param>
/// <param name="ExtraLevel">The extra level's key: the ladder's first key (1, or 0 for a version keyed from 0) for the fewest coins.</param>
/// <param name="Coin">What one coin is worth at this bet level.</param>
/// <param name="Coins">How many coins one spin costs at this extra level.</param>
public readonly record struct CoinBet(int BetLevel, int ExtraLevel, long Coin, int Coins)
{
    /// <summary>What a spin costs: the coin times the coins.</summary>
    public long TotalBet => checked(Coin * Coins);

    /// <summary>The client's name for this bet: the two keys joined ("a0" for bet level 10 of a version keyed from 0).</summary>
    public string Id => string.Concat(BetLadder.KeyOf(BetLevel), ExtraLevel.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>What <paramref name="coins"/> coins pay at this bet.</summary>
    public long Pay(long coins) => checked(coins * Coin);
}

/// <summary>
/// A version's bets: the coin of each bet level, keyed from 1, and the coins of each extra level, keyed from 1 — or from 0, for a
/// version whose client keys its one extra level "0". The client takes each key as the first character of its entry
/// (Director.ts:404-416): a bet level's key is "1" to "9", then "a", "b", "c" and "d", so a version has at most thirteen bet
/// levels; an extra level's key is a digit, so at most nine of those.
/// </summary>
public sealed class BetLadder
{
    /// <summary>
    /// The most bet levels a version has: keys "1" to "9", then "a", "b", "c" and "d". Thirteen is what Sư Tử Hộ Vệ offers — the
    /// recorded frames of the real server list a pool of each of them, 9775_1_GRAND to 9775_d_GRAND
    /// (ktek_slotv3_9775/_frompack/TutorialData9775_VND.json, <c>tJ</c>) — and what the database's four CHECKs allow (V1080). Eleven
    /// was the limit until then, which is what Hắc Thoại Ngộ Không offers (Config9831.js:83-95 STEPS 1…9, a, b) and the USD
    /// ladder of another version keys a twelfth, "c" (Config9985.js:181).
    /// </summary>
    public const int MostBetLevels = 13;

    /// <summary>A bet level's key as the client writes it in <c>mb</c>, a <c>bId</c> and a pool's key: "1" to "9", then "a", "b", "c", "d".</summary>
    public static string KeyOf(int betLevel) => betLevel is >= 1 and <= MostBetLevels
        ? Keys[betLevel - 1]
        : throw new ArgumentOutOfRangeException(nameof(betLevel), betLevel, "A bet level is 1 to 13.");

    private static readonly string[] Keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "a", "b", "c", "d"];

    /// <summary>The bet level a key names; null for a character that names none.</summary>
    public static int? LevelOf(char key) => key switch
    {
        >= '1' and <= '9' => key - '0',
        >= 'a' and <= 'd' => key - 'a' + 10,
        _ => null,
    };

    /// <param name="coins">Each bet level's coin, from level 1, ascending.</param>
    /// <param name="extraCoins">Each extra level's coins a spin, from level <paramref name="firstExtraKey"/>, ascending.</param>
    /// <param name="firstExtraKey">The key of the extra level of the fewest coins: 1, or 0.</param>
    public BetLadder(IReadOnlyList<long> coins, IReadOnlyList<int> extraCoins, int firstExtraKey = 1)
    {
        ArgumentNullException.ThrowIfNull(coins);
        ArgumentNullException.ThrowIfNull(extraCoins);
        if (firstExtraKey is not (0 or 1))
        {
            throw new ArgumentException("Extra levels are keyed from 1, or from 0.", nameof(firstExtraKey));
        }

        if (coins.Count is < 1 or > MostBetLevels || extraCoins.Count < 1 || firstExtraKey + extraCoins.Count - 1 > 9)
        {
            throw new ArgumentException("A ladder has one to thirteen bet levels and one to nine extra levels, keyed by one character each: the client keys each by one.");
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
        FirstExtraKey = firstExtraKey;
    }

    /// <summary>Each bet level's coin: level <c>n</c> at index <c>n − 1</c>.</summary>
    public IReadOnlyList<long> Coins { get; }

    /// <summary>Each extra level's coins a spin: level <c>n</c> at index <c>n − </c><see cref="FirstExtraKey"/>.</summary>
    public IReadOnlyList<int> ExtraCoins { get; }

    /// <summary>The key of the extra level of the fewest coins: 1, or 0.</summary>
    public int FirstExtraKey { get; }

    /// <summary>The extra levels' keys, ascending.</summary>
    public IEnumerable<int> ExtraKeys => Enumerable.Range(FirstExtraKey, ExtraCoins.Count);

    /// <summary>Every bet of the version: each bet level with each extra level.</summary>
    public IEnumerable<CoinBet> All =>
        from betLevel in Enumerable.Range(1, Coins.Count)
        from extraLevel in ExtraKeys
        select new CoinBet(betLevel, extraLevel, Coins[betLevel - 1], ExtraCoins[extraLevel - FirstExtraKey]);

    /// <summary>The bet of these two levels; null for a level this version does not have.</summary>
    public CoinBet? At(int betLevel, int extraLevel) =>
        betLevel >= 1 && betLevel <= Coins.Count && extraLevel >= FirstExtraKey && extraLevel < FirstExtraKey + ExtraCoins.Count
            ? new CoinBet(betLevel, extraLevel, Coins[betLevel - 1], ExtraCoins[extraLevel - FirstExtraKey])
            : null;

    /// <summary>The bet a client's <c>betId</c> names: exactly the two keys ("15", "a0"), each a level of this version; null otherwise.</summary>
    public CoinBet? Of(string? betId)
    {
        if (betId is not { Length: 2 } || LevelOf(betId[0]) is not { } betLevel || !char.IsAsciiDigit(betId[1]))
        {
            return null;
        }

        return At(betLevel, betId[1] - '0');
    }
}

using System.Globalization;
using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// What Tài Xỉu's rounds are played under, read once at startup: a host with an invalid value dies there. An absent key
/// takes the value the owner decided on 2026-10-09 (docs/THIET-KE-P5.md §11: E2 rake 2%, E3 50 s + 15 s, E4 1,000). The
/// staging stack shortens the durations for its end-to-end runs; production sets none.
/// </summary>
internal sealed class TaiXiuOptions
{
    public const string BettingSecondsKey = "TaiXiu:BettingSeconds";

    public const string PayingSecondsKey = "TaiXiu:PayingSeconds";

    public const string RakeBasisPointsKey = "TaiXiu:RakeBasisPoints";

    public const string MinimumStakeKey = "TaiXiu:MinimumStake";

    public const int DefaultBettingSeconds = 50;

    public const int DefaultPayingSeconds = 15;

    public const int DefaultRakeBasisPoints = 200;

    public const long DefaultMinimumStake = 1_000;

    /// <summary>
    /// The shortest paying time a host starts with, in seconds: the first whole second past the settlement. The next
    /// round opens the paying time after the close, and only once this one is settled (<see cref="RoundDriver.SettleDelay"/>
    /// after it): a paying time the settlement outlasts would end, on the client's countdown, before the round it counts
    /// down to can open.
    /// </summary>
    public static readonly int MinimumPayingSeconds = (int)Math.Floor(RoundDriver.SettleDelay.TotalSeconds) + 1;

    public TaiXiuOptions(short gameId, RoundParameters round)
    {
        GameId = gameId;
        Round = round;
    }

    /// <summary>The game these rounds are: its switch, its rows in the database, the game its bets and chat are banned from.</summary>
    public short GameId { get; }

    /// <summary>The parameters every new round is opened with.</summary>
    public RoundParameters Round { get; }

    public static TaiXiuOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var betting = WholeNumber(configuration, BettingSecondsKey, DefaultBettingSeconds, 1, 3_600);
        var paying = WholeNumber(configuration, PayingSecondsKey, DefaultPayingSeconds, MinimumPayingSeconds, 3_600);
        var rake = WholeNumber(configuration, RakeBasisPointsKey, DefaultRakeBasisPoints, 0, BasisPoints.Whole);
        var minimum = WholeNumber(configuration, MinimumStakeKey, DefaultMinimumStake, 1, MoneyLimits.MaxAbsoluteAmount);
        return new TaiXiuOptions(TaiXiuClassicGame.GameId, new RoundParameters(TimeSpan.FromSeconds(betting), TimeSpan.FromSeconds(paying), (int)rake, minimum));
    }

    /// <summary>The whole number under <paramref name="key"/>, <paramref name="fallback"/> when absent; anything else outside [min, max] stops the host.</summary>
    internal static long WholeNumber(IConfiguration configuration, string key, long fallback, long min, long max)
    {
        var text = configuration[key];
        if (text is null)
        {
            return fallback;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new InvalidOperationException($"{key} must be a whole number between {min} and {max}; got '{text}'.");
    }
}

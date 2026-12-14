using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Platform.Core.Ledger;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// What Tài Xỉu MD5's rounds are played under (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §0), read once at startup: a host with an invalid value
/// dies there. An absent key takes the rule the lead set on 2026-12-14: 50 s of bets and 15 s of paying (C5), a minimum of 1,000 (C4), caps
/// of 500,000,000 a bet and 1,000,000,000 a player's round (C2). No rake, and no key for one: the house's edge is the return below twice the
/// stake (<see cref="Md5Settlement"/>).
/// </summary>
internal sealed class TaiXiuMd5Options
{
    public const string BettingSecondsKey = "TaiXiu:Md5:BettingSeconds";

    public const string PayingSecondsKey = "TaiXiu:Md5:PayingSeconds";

    public const string MinimumStakeKey = "TaiXiu:Md5:MinimumStake";

    public const string BetCapKey = "TaiXiu:Md5:BetCap";

    public const string RoundCapKey = "TaiXiu:Md5:RoundCap";

    public const long DefaultBetCap = 500_000_000;

    public const long DefaultRoundCap = 1_000_000_000;

    public TaiXiuMd5Options(TaiXiuOptions rounds, Md5Limits limits)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentNullException.ThrowIfNull(limits);
        if (rounds.GameId != TaiXiuMd5Game.GameId)
        {
            throw new ArgumentException($"Tài Xỉu MD5's rounds are game {TaiXiuMd5Game.GameId}'s, not {rounds.GameId}'s.", nameof(rounds));
        }

        if (rounds.Round.RakeBasisPoints != 0)
        {
            throw new ArgumentException("Tài Xỉu MD5 takes no rake.", nameof(rounds));
        }

        if (rounds.Round.MinimumStake > limits.BetCap)
        {
            throw new ArgumentException($"A minimum of {rounds.Round.MinimumStake} is above a bet's cap of {limits.BetCap}: no bet could be taken.", nameof(limits));
        }

        Rounds = rounds;
        Limits = limits;
    }

    /// <summary>The game and the parameters every new round is opened with — the driver's and the narrator's options, as Tài Xỉu 100's.</summary>
    public TaiXiuOptions Rounds { get; }

    /// <summary>The caps a round opened here is given: copied into its commitment at the open, and judged from there.</summary>
    public Md5Limits Limits { get; }

    public static TaiXiuMd5Options FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var betting = TaiXiuOptions.WholeNumber(configuration, BettingSecondsKey, TaiXiuOptions.DefaultBettingSeconds, 1, 3_600);
        var paying = TaiXiuOptions.WholeNumber(configuration, PayingSecondsKey, TaiXiuOptions.DefaultPayingSeconds, TaiXiuOptions.MinimumPayingSeconds, 3_600);
        var minimum = TaiXiuOptions.WholeNumber(configuration, MinimumStakeKey, TaiXiuOptions.DefaultMinimumStake, 1, MoneyLimits.MaxAbsoluteAmount);
        var betCap = TaiXiuOptions.WholeNumber(configuration, BetCapKey, DefaultBetCap, 1, MoneyLimits.MaxAbsoluteAmount);
        var roundCap = TaiXiuOptions.WholeNumber(configuration, RoundCapKey, DefaultRoundCap, 1, MoneyLimits.MaxAbsoluteAmount);
        Md5Limits limits;
        try
        {
            limits = new Md5Limits(betCap, roundCap);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidOperationException($"{BetCapKey} and {RoundCapKey} must hold a bet's cap at most a round's; got {betCap} and {roundCap}.", ex);
        }

        var rounds = new TaiXiuOptions(
            TaiXiuMd5Game.GameId, new RoundParameters(TimeSpan.FromSeconds(betting), TimeSpan.FromSeconds(paying), 0, minimum));
        return minimum > betCap
            ? throw new InvalidOperationException($"{MinimumStakeKey} ({minimum}) must be at most {BetCapKey} ({betCap}).")
            : new TaiXiuMd5Options(rounds, limits);
    }
}

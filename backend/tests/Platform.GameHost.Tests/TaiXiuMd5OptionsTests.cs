using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a generation-B host takes for Tài Xỉu MD5's rounds (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §0; step M3b): without a setting, the
/// lead's rule — 50 s + 15 s, a minimum of 1,000, caps of 500,000,000 and 1,000,000,000, no rake —; a setting that cannot hold stops the
/// host at startup.
/// </summary>
public sealed class TaiXiuMd5OptionsTests
{
    [Fact]
    public void Without_a_setting_the_rounds_are_the_leads_rule()
    {
        var options = TaiXiuMd5Options.FromConfiguration(Configured([]));

        Assert.Equal(TaiXiuMd5Game.GameId, options.Rounds.GameId);
        Assert.Equal(
            (TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 0, 1_000L),
            (options.Rounds.Round.Betting, options.Rounds.Round.Paying, options.Rounds.Round.RakeBasisPoints, options.Rounds.Round.MinimumStake));
        Assert.Equal(new Md5Limits(500_000_000, 1_000_000_000), options.Limits);
    }

    [Fact]
    public void Each_setting_is_read_under_its_own_key()
    {
        var options = TaiXiuMd5Options.FromConfiguration(Configured(new()
        {
            [TaiXiuMd5Options.BettingSecondsKey] = "20",
            [TaiXiuMd5Options.PayingSecondsKey] = "12",
            [TaiXiuMd5Options.MinimumStakeKey] = "500",
            [TaiXiuMd5Options.BetCapKey] = "2000",
            [TaiXiuMd5Options.RoundCapKey] = "3000",
            // Tài Xỉu 100's keys are not this game's.
            [TaiXiuOptions.BettingSecondsKey] = "7",
            [TaiXiuOptions.MinimumStakeKey] = "9",
        }));

        Assert.Equal(
            (TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(12), 500L),
            (options.Rounds.Round.Betting, options.Rounds.Round.Paying, options.Rounds.Round.MinimumStake));
        Assert.Equal(new Md5Limits(2_000, 3_000), options.Limits);
    }

    [Theory]
    [InlineData(TaiXiuMd5Options.PayingSecondsKey, "9")]
    [InlineData(TaiXiuMd5Options.BettingSecondsKey, "0")]
    [InlineData(TaiXiuMd5Options.MinimumStakeKey, "-1")]
    [InlineData(TaiXiuMd5Options.BetCapKey, "nine")]
    [InlineData(TaiXiuMd5Options.RoundCapKey, "9007199254740992")]
    public void A_setting_that_cannot_hold_stops_the_host_at_startup(string key, string value)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => TaiXiuMd5Options.FromConfiguration(Configured(new() { [key] = value })));

        Assert.Contains(key, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Caps_that_could_take_no_bet_stop_the_host_at_startup()
    {
        // A round's cap below a bet's.
        Assert.Throws<InvalidOperationException>(() => TaiXiuMd5Options.FromConfiguration(Configured(new()
        {
            [TaiXiuMd5Options.BetCapKey] = "5000",
            [TaiXiuMd5Options.RoundCapKey] = "4000",
        })));
        // A minimum above a bet's cap.
        Assert.Throws<InvalidOperationException>(() => TaiXiuMd5Options.FromConfiguration(Configured(new()
        {
            [TaiXiuMd5Options.MinimumStakeKey] = "3000",
            [TaiXiuMd5Options.BetCapKey] = "2000",
        })));
    }

    private static IConfiguration Configured(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}

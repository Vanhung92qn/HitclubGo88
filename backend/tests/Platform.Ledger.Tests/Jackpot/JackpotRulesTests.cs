using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Ledger.Tests.Jackpot;

/// <summary>
/// The jackpot core's pure parts (docs/THIET-KE-HU.md model A — LAB ONLY): a pop shared out to the coin, the pool's growth
/// with its cap, Bầu Cua's pattern, and the switch — a game's jackpot runs only while public sign-up is explicitly closed.
/// </summary>
public sealed class JackpotRulesTests
{
    // ---- Shares (Phần 3) ----

    [Fact]
    public void A_pop_is_shared_by_stake_floored_and_the_coins_left_go_to_the_largest_remainders()
    {
        // 100 coins over 1 : 1 : 1 — 33 each, the coin left to the largest remainder; all tie, so the larger stake (all
        // equal), then the lower id.
        var shares = JackpotShares.Split(100, [new(3, "c", 10), new(1, "a", 10), new(2, "b", 10)]);

        Assert.Equal([new JackpotShare(1, "a", 10, 34), new JackpotShare(2, "b", 10, 33), new JackpotShare(3, "c", 10, 33)], shares);

        // 10 over 3 : 7 — exactly 3 and 7.
        Assert.Equal([new JackpotShare(9, "big", 7, 7), new JackpotShare(8, "small", 3, 3)], JackpotShares.Split(10, [new(8, "small", 3), new(9, "big", 7)]));
    }

    /// <summary>
    /// Version 2 (docs/THIET-KE-HU.md §5): a real player shares by the very rule a name of the virtual table does — its stake over
    /// the gate's whole, the same floor and remainders — and its share says it is a wallet's (paid), theirs that they are shown.
    /// One id both a name and a wallet is a fault, never shared either way.
    /// </summary>
    [Fact]
    public void A_wallet_shares_by_the_same_rule_as_the_virtual_tables_names_and_its_share_says_it_is_a_wallets()
    {
        var shares = JackpotShares.Split(100, [new(3, "c", 10), new(1, "me", 10, Wallet: true), new(2, "b", 10)]);

        Assert.Equal([new JackpotShare(1, "me", 10, 34, Wallet: true), new JackpotShare(2, "b", 10, 33), new JackpotShare(3, "c", 10, 33)], shares);
        Assert.Throws<InvalidOperationException>(() => JackpotShares.Split(100, [new(1, "a", 10), new(1, "a", 10, Wallet: true)]));
    }

    [Fact]
    public void A_name_staked_twice_is_one_name_and_nothing_staked_shares_nothing()
    {
        var shares = JackpotShares.Split(90, [new(1, "a", 10), new(2, "b", 20), new(1, "a", 30)]);

        Assert.Equal([new JackpotShare(1, "a", 40, 60), new JackpotShare(2, "b", 20, 30)], shares);
        Assert.Empty(JackpotShares.Split(90, []));
        Assert.Empty(JackpotShares.Split(90, [new(1, "a", 0), new(2, "b", -5)]));
    }

    [Fact]
    public void Shares_always_add_up_to_the_pop_each_within_a_coin_of_its_exact_part()
    {
        var random = new Random(20261018);
        for (var run = 0; run < 2_000; run++)
        {
            var jackpot = (long)random.NextInt64(1, 9_007_199_254_740_991);
            var stakes = Enumerable.Range(0, random.Next(1, 40))
                .Select(i => new JackpotStake(random.Next(1, 30), "n" + i, random.NextInt64(1, 200_000_000)))
                .ToList();

            var shares = JackpotShares.Split(jackpot, stakes);

            Assert.Equal(jackpot, shares.Sum(share => share.Won));
            var total = (decimal)shares.Sum(share => share.Stake);
            Assert.All(shares, share => Assert.InRange((decimal)share.Won - (jackpot * (share.Stake / total)), -1.000001m, 1.000001m));
            Assert.Equal(shares.Select(share => share.PlayerId).Distinct().Count(), shares.Count);
        }
    }

    // ---- Growth (Phần 1) ----

    [Fact]
    public void A_round_adds_its_rate_of_the_stakes_up_to_the_cap_and_a_lowered_cap_takes_nothing_away()
    {
        var pool = new JackpotPool(16, 40_000_000, 40_000_000, 650, 200_000_000, 0, DateTimeOffset.UnixEpoch);

        // 650 ten-thousandths of 1,520,000 (the live table's median round): 98,800.
        Assert.Equal(40_098_800, JackpotStore.Grown(pool, 20_000, 1_500_000));
        Assert.Equal(200_000_000, JackpotStore.Grown(pool with { Amount = 199_990_000 }, 0, 1_520_000));
        Assert.Equal(250_000_000, JackpotStore.Grown(pool with { Amount = 250_000_000 }, 0, 1_520_000));
        Assert.Equal(40_000_000, JackpotStore.Grown(pool, 0, 0));
        Assert.Equal(40_000_000, JackpotStore.Grown(pool, -5, -5));
        Assert.Equal(JackpotStore.MostAmount, JackpotStore.Grown(pool with { Cap = null, Amount = JackpotStore.MostAmount - 1 }, long.MaxValue, long.MaxValue));
    }

    // ---- Bầu Cua's pattern ----

    [Fact]
    public void Bau_Cuas_pattern_is_the_gates_animal_on_the_three_dice_and_on_both_reels_for_Loc_Thu()
    {
        Assert.Equal([4, 4, 4, 4, 4], BauCuaJackpotPattern.ResultsOf(4, reels: true));
        Assert.Equal([0, 0, 0], BauCuaJackpotPattern.ResultsOf(0, reels: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaJackpotPattern.ResultsOf(6, reels: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaJackpotPattern.ResultsOf(-1, reels: false));
        Assert.True(BauCuaJackpotPattern.DiceOf(5).IsTriple);
    }

    // ---- The switch: on only while sign-up is explicitly closed ----

    [Theory]
    [InlineData("true", "false", true)]
    [InlineData("true", null, false)]
    [InlineData("true", "", false)]
    [InlineData("true", "true", false)]
    [InlineData("false", "false", false)]
    [InlineData(null, "false", false)]
    public void A_games_jackpot_runs_only_with_its_switch_on_and_public_sign_up_explicitly_closed(string? enabled, string? registrationOpen, bool on)
    {
        var configuration = Configuration(("Jackpot:Games:16:Enabled", enabled), ("Identity:RegistrationOpen", registrationOpen));

        var (isOn, off) = JackpotSwitch.Read(configuration, 16);

        Assert.Equal(on, isOn);
        Assert.Equal(on, off is null);
        Assert.Equal(on ? [16] : [], JackpotSwitch.On(configuration));
    }

    [Fact]
    public void Every_game_named_is_read_and_a_value_that_is_not_true_or_false_stops_the_reader()
    {
        var configuration = Configuration(
            ("Jackpot:Games:16:Enabled", "true"), ("Jackpot:Games:12:Enabled", "true"), ("Jackpot:Games:14:Enabled", "false"),
            ("Identity:RegistrationOpen", "false"));

        Assert.Equal([12, 16], JackpotSwitch.On(configuration));
        Assert.Throws<InvalidOperationException>(() => JackpotSwitch.Read(Configuration(("Jackpot:Games:16:Enabled", "yes")), 16));
        Assert.Throws<InvalidOperationException>(() => JackpotSwitch.Read(Configuration(("Jackpot:Games:16:Enabled", "true"), ("Identity:RegistrationOpen", "closed")), 16));
        Assert.Throws<InvalidOperationException>(() => JackpotSwitch.On(Configuration(("Jackpot:Games:baucua:Enabled", "true"))));
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Where(v => v.Value is not null).Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
}

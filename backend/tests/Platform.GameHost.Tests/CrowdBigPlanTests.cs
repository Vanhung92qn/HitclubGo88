using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The big entries of a round (P7d; docs/THIET-KE-BOT-CHUNG.md §3.2): as many as the peak times the hour's share on average,
/// either side alike, inside the betting window but never in its quiet end, each a round 50 million and a person's stake on
/// top averaging the mean — none while the entries are off — written as one share under one big name only when the loss
/// ceiling has room for it as it is, and a big name entering a round once at the most.
/// </summary>
public sealed class CrowdBigPlanTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(50);

    private static CrowdSettings Settings(short peak = 3, long mean = 100_000_000, long max = 500_000_000, int quietMs = 1_500, short[]? hours = null) =>
        new(100, true, 2_500, 750_000_000, hours ?? [.. Enumerable.Repeat((short)100, 24)], 8, 2_500, 10_000_000, 5_000_000_000, 500_000_000, 70,
            quietMs, DateTimeOffset.UnixEpoch, "test")
        {
            BigEntriesPeak = peak,
            BigStakeMean = mean,
            BigStakeMax = max,
        };

    [Theory]
    [InlineData(3, 100, 3.0)]   // the peak hour at the planned peak: 3 a round
    [InlineData(3, 28, 0.84)]   // 5 h: 28 % of the peak
    [InlineData(20, 100, 20.0)] // the most V026 allows
    public void A_round_has_the_peak_times_the_hours_share_of_entries_on_average_either_side_alike(short peak, short percent, double mean)
    {
        var hours = Enumerable.Repeat(percent, 24).ToArray();
        var random = new Random((peak * 1_000) + percent);
        const int Rounds = 20_000;
        var counts = new int[Rounds];
        var tai = 0;
        for (var i = 0; i < Rounds; i++)
        {
            var entries = CrowdBigPlan.ForRound(Settings(peak, hours: hours), 9, Betting, random);
            counts[i] = entries.Count;
            tai += entries.Count(entry => entry.Side == Side.Tai);
        }

        // Poisson: the mean planned, as spread as a Poisson's (its variance its mean) — never a fixed number a round.
        var average = counts.Average();
        var variance = counts.Average(count => (count - average) * (count - average));
        Assert.InRange(average, mean * 0.97, mean * 1.03);
        Assert.InRange(variance, mean * 0.93, mean * 1.07);
        Assert.InRange((double)tai / counts.Sum(), 0.48, 0.52);
    }

    [Fact]
    public void An_entry_lands_from_three_seconds_after_the_opening_to_three_before_the_quiet_window_never_in_it()
    {
        var random = new Random(5);
        var seen = 0;
        for (var i = 0; i < 5_000; i++)
        {
            var quiet = random.Next(10_001);
            var betting = TimeSpan.FromSeconds(10 + random.Next(51));
            var entries = CrowdBigPlan.ForRound(Settings(20, quietMs: quiet), 9, betting, random);

            Assert.Equal(entries.OrderBy(entry => entry.At), entries); // in time order
            Assert.All(entries, entry => Assert.InRange(entry.At, TimeSpan.FromSeconds(3), betting - TimeSpan.FromMilliseconds(quiet) - TimeSpan.FromSeconds(3)));
            seen += entries.Count;
        }

        Assert.True(seen > 50_000, $"only {seen} entries");

        // Spread over the whole window — at the production numbers, 3 s to 45.5 s of 50 s — not bunched anywhere in it.
        var times = Enumerable.Range(0, 2_000).SelectMany(_ => CrowdBigPlan.ForRound(Settings(20), 9, Betting, random)).Select(entry => entry.At.TotalSeconds).ToList();
        Assert.InRange(times.Min(), 3.0, 3.1);
        Assert.InRange(times.Max(), 45.4, 45.5);
        Assert.InRange(times.Average(), 23.9, 24.6); // uniform: its middle, 24.25
    }

    [Fact]
    public void No_entry_while_the_entries_are_off_in_an_empty_hour_or_with_no_time_before_the_quiet_window()
    {
        var random = new Random(9);
        var hours = Enumerable.Repeat((short)100, 24).ToArray();
        hours[4] = 0;
        for (var i = 0; i < 2_000; i++)
        {
            Assert.Empty(CrowdBigPlan.ForRound(Settings(peak: 0), random.Next(24), Betting, random)); // the shipped default: off
            Assert.Empty(CrowdBigPlan.ForRound(Settings(20, hours: hours), 4, Betting, random));
            // 9 s of betting and a quiet end of 3.001 s: nothing is left between 3 s after the opening and 3 s before the quiet.
            Assert.Empty(CrowdBigPlan.ForRound(Settings(20, quietMs: 3_001), 9, TimeSpan.FromSeconds(9), random));
        }

        // A quiet end of exactly 3 s leaves that one instant.
        var instant = CrowdBigPlan.ForRound(Settings(20, quietMs: 3_000), 9, TimeSpan.FromSeconds(9), random);
        Assert.NotEmpty(instant);
        Assert.All(instant, entry => Assert.Equal(TimeSpan.FromSeconds(3), entry.At));
    }

    /// <summary>
    /// An entry stakes a round 50 million and a person's stake on top: above the floor, never on it, never past the most, and
    /// averaging <c>big_stake_mean</c> within 10 %. The part on top has a person's digits — as many round stakes and as many
    /// down to the coin as the crowd's shares (<see cref="CrowdSplit.DigitsPerMille"/>) — and the amounts are odd to the coin
    /// as often. No herd at one figure: no typed amount (a part of three digits or more) takes more than 0.5 % of the entries,
    /// and no round one (a part of one or two digits: 70 million is 50 + 20, 61 million 50 + 11) more than a tenth over what
    /// the crowd's own most common share takes of its shares (200K, about 5.5 %) — nearly half a person's stakes are round, on
    /// few figures a decade.
    /// </summary>
    [Theory]
    [InlineData(100_000_000, 500_000_000)] // the shipped default
    [InlineData(60_000_000, 200_000_000)]
    public void An_entry_stakes_fifty_million_and_a_persons_stake_on_top_averaging_the_mean_and_never_past_the_most(long mean, long max)
    {
        const int Draws = 100_000;
        var random = new Random(11);
        var settings = Settings(mean: mean, max: max);
        var amounts = Enumerable.Range(0, Draws).Select(_ => CrowdBigPlan.Amount(settings, random)).ToList();

        Assert.All(amounts, amount => Assert.InRange(amount, CrowdBigPlan.StakeFloor + 1, max));
        Assert.InRange(amounts.Average(), mean * 0.9, mean * 1.1);

        List<long> parts = [.. amounts.Select(amount => amount - CrowdBigPlan.StakeFloor)];
        foreach (var (digits, perMille) in CrowdSplit.DigitsPerMille)
        {
            Assert.InRange(PerMille(parts, digits), perMille - 15, perMille + 15);
        }

        Assert.InRange(PerMille(amounts, int.MaxValue), 439 - 40, 439 + 40);

        var counts = amounts.CountBy(amount => amount).ToList();
        var typed = counts.Where(count => CrowdSplit.Shown(count.Key - CrowdBigPlan.StakeFloor) >= 3).Max(count => count.Value);
        Assert.True(typed <= Draws * 0.005, $"{typed} entries at one typed amount");
        var crowd = Enumerable.Range(0, Draws).Select(_ => CrowdSplit.ShareAmount(500_000, 1_000, 10_000_000, random)).CountBy(share => share).Max(count => count.Value);
        var top = counts.Max(count => count.Value);
        Assert.True(top <= crowd * 1.1, $"the most common amount takes {top} entries; the crowd's most common share {crowd} shares");
    }

    /// <summary>
    /// V026 lets <c>big_stake_mean</c> sit at the floor: the entries are then the floor and a person's small stake on top —
    /// about a million, never the floor itself every time — and a <c>big_stake_max</c> at the floor too leaves the floor, the
    /// one amount those settings allow.
    /// </summary>
    [Fact]
    public void A_mean_at_the_floor_puts_a_small_persons_stake_on_top_and_a_most_at_the_floor_is_the_floor()
    {
        const int Draws = 20_000;
        var random = new Random(13);
        var amounts = Enumerable.Range(0, Draws).Select(_ => CrowdBigPlan.Amount(Settings(mean: 50_000_000, max: 500_000_000), random)).ToList();

        Assert.All(amounts, amount => Assert.InRange(amount, CrowdBigPlan.StakeFloor + 1, 500_000_000));
        Assert.InRange(amounts.Average() - CrowdBigPlan.StakeFloor, CrowdBigPlan.LeastAboveFloor * 0.9, CrowdBigPlan.LeastAboveFloor * 1.1);
        Assert.InRange(PerMille([.. amounts.Select(amount => amount - CrowdBigPlan.StakeFloor)], 1), 301 - 20, 301 + 20);
        Assert.All(Enumerable.Range(0, 1_000), _ => Assert.Equal(CrowdBigPlan.StakeFloor, CrowdBigPlan.Amount(Settings(mean: 50_000_000, max: 50_000_000), random)));
    }

    [Fact]
    public void An_entry_is_one_big_share_under_its_name_or_skipped_when_the_ceiling_has_no_room_never_made_smaller()
    {
        // Tài's pool holds 300 M for sure and 400 M at most (a chunk in flight), Xỉu's 100 M; the ceiling is 500 M: Tài has
        // room for 500 − (400 − 100) = 200 M, Xỉu for 500 − (100 − 300) = 700 M.
        var standing = new CrowdStanding(0, 0, 300_000_000, 100_000_000, 400_000_000, 100_000_000, 7, 3);
        const long Ceiling = 500_000_000;

        var fits = CrowdBigPlan.Shares(new CrowdBigEntry(Side.Tai, TimeSpan.FromSeconds(9), 200_000_000), 4_242, standing, Ceiling);

        Assert.NotNull(fits);
        Assert.True(fits.Big);
        Assert.Equal([4_242L], fits.IdentityIds);
        Assert.Equal([200_000_000L], fits.Amounts);
        Assert.Null(CrowdBigPlan.Shares(new CrowdBigEntry(Side.Tai, TimeSpan.FromSeconds(9), 200_000_001), 4_242, standing, Ceiling));
        Assert.Equal([700_000_000L], CrowdBigPlan.Shares(new CrowdBigEntry(Side.Xiu, TimeSpan.FromSeconds(9), 700_000_000), 7, standing, Ceiling)!.Amounts);
        Assert.Null(CrowdBigPlan.Shares(new CrowdBigEntry(Side.Xiu, TimeSpan.FromSeconds(9), 700_000_001), 7, standing, Ceiling));
    }

    [Fact]
    public void A_big_name_enters_a_round_once_at_the_most_in_the_rounds_order_a_round_taken_over_included()
    {
        // A round taken over mid-way: 12 and 21 have entered it already.
        var cast = new CrowdBigCast([11, 12, 13], [21, 22], [12, 21]);

        Assert.Equal(11, cast.Next(Side.Tai));
        Assert.Equal(11, cast.Next(Side.Tai)); // nothing changes until an entry is written
        cast.Enter(11);
        Assert.Equal(13, cast.Next(Side.Tai));
        cast.Enter(13);
        Assert.Null(cast.Next(Side.Tai)); // every big name of Tài has entered: no entry
        Assert.Equal(22, cast.Next(Side.Xiu));
        cast.Enter(22);
        Assert.Null(cast.Next(Side.Xiu));
    }

    // How many per mille of the amounts show so many significant digits: five or more for int.MaxValue, as DigitsPerMille counts.
    private static int PerMille(List<long> amounts, int digits) =>
        amounts.Count(amount => digits == int.MaxValue ? CrowdSplit.Shown(amount) >= 5 : CrowdSplit.Shown(amount) == digits) * 1_000 / amounts.Count;
}

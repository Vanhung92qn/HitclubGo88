namespace Games.Roulette.Tests;

/// <summary>The statistics blocks of the popups: only the rounds asked for, every share out of them, hot and cold as chosen.</summary>
public sealed class RoundStatisticsTests
{
    [Fact]
    public void No_rounds_is_all_zero_and_the_numbers_are_still_all_there()
    {
        var block = RoundStatistics.Of([], 50);
        Assert.Equal(0, block.Rounds);
        Assert.Equal(Wheel.Pockets, block.Numbers.Count);
        Assert.All(block.Numbers, share => Assert.Equal(new Share(0, 0), share));
        Assert.Equal(0, block.Red.Percent);
    }

    [Fact]
    public void Only_the_newest_rounds_of_the_size_count()
    {
        int[] results = [1, 1, 2, 2, 2, 2];
        var block = RoundStatistics.Of(results, 2);
        Assert.Equal(2, block.Rounds);
        Assert.Equal(2, block.Numbers[1].Count);
        Assert.Equal(0, block.Numbers[2].Count);
        Assert.Equal(100, block.Numbers[1].Percent);
    }

    [Fact]
    public void A_block_shorter_than_its_size_counts_what_there_is()
    {
        var block = RoundStatistics.Of([0, 1, 2, 3], 50);
        Assert.Equal(4, block.Rounds);
        Assert.Equal(25, block.Numbers[0].Percent);
    }

    [Fact]
    public void The_shares_are_those_of_the_gates()
    {
        // 1 red odd low, column 1, dozen 1 · 2 black even low, column 2 · 36 red even high, column 3, dozen 3 · 0 none.
        var block = RoundStatistics.Of([1, 2, 36, 0], 150);
        Assert.Equal(2, block.Red.Count);
        Assert.Equal(1, block.Black.Count);
        Assert.Equal(1, block.Odd.Count);
        Assert.Equal(2, block.Even.Count);
        Assert.Equal(2, block.Low.Count);
        Assert.Equal(1, block.High.Count);
        Assert.Equal([1, 1, 1], block.Columns.Select(share => share.Count));
        Assert.Equal([2, 0, 1], block.Dozens.Select(share => share.Count));
        Assert.Equal(50, block.Red.Percent);
        Assert.Equal(25, block.Numbers[0].Percent);
    }

    [Fact]
    public void Percent_rounds_half_up_to_two_decimals()
    {
        Assert.Equal(33.33, RoundStatistics.Of([1, 2, 3], 50).Numbers[1].Percent);
        Assert.Equal(66.67, RoundStatistics.Of([1, 1, 3], 50).Numbers[1].Percent);
    }

    [Fact]
    public void Hot_is_more_first_then_the_most_recent()
    {
        var block = RoundStatistics.Of([5, 6, 7, 8, 9, 10, 10, 11, 11], 50);
        Assert.Equal([10, 11, 5, 6, 7], block.Hot);
    }

    [Fact]
    public void Cold_is_never_seen_first_then_by_number()
    {
        var block = RoundStatistics.Of([0, 1, 2], 50);
        Assert.Equal([3, 4, 5, 6, 7], block.Cold);
    }

    [Fact]
    public void When_every_number_came_cold_is_the_one_seen_longest_ago()
    {
        var results = Enumerable.Range(0, Wheel.Pockets).ToList();
        var block = RoundStatistics.Of(results, 50);
        Assert.Equal([36, 35, 34, 33, 32], block.Cold);
        Assert.Equal([0, 1, 2, 3, 4], block.Hot);
    }

    [Fact]
    public void A_number_off_the_wheel_is_refused() =>
        Assert.Throws<ArgumentException>(() => RoundStatistics.Of([37], 50));
}

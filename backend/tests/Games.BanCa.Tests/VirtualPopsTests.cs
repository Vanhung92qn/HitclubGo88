namespace Games.BanCa.Tests;

/// <summary>
/// Rooms 3 and 4's virtual pops (VirtualPops.cs, docs/THIET-KE-BAN-CA.md §12.3): the same history from the same room, seed, levels,
/// names and day; about <see cref="VirtualPops.PerDay"/> pops a day; each within its business day, at one of the room's levels, for
/// the seed and what the jackpot grew since the previous one; its popper a name made by then — so adding names never changes the past.
/// </summary>
public sealed class VirtualPopsTests
{
    private const long Seed = 50_000_000;

    private static readonly long[] Bets = [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];

    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    private static readonly DateTimeOffset Long = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), Vietnam);

    private static VirtualPopper[] Names(int count, DateTimeOffset? since = null) =>
        [.. Enumerable.Range(1, count).Select(id => new VirtualPopper(id * 7L, since ?? Long))];

    [Fact]
    public void A_history_is_the_same_every_time_and_differs_by_room()
    {
        var through = VirtualPops.Epoch.AddDays(30);
        var dragon = VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(50), through, StartOf);

        Assert.Equal(dragon, VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(50), through, StartOf));
        Assert.NotEqual(dragon, VirtualPops.Of(RoomKind.Frog, Seed, Bets, Names(50), through, StartOf));
        Assert.NotEmpty(dragon);
    }

    [Fact]
    public void A_room_pops_about_one_and_a_half_times_a_day_within_each_business_day()
    {
        const int days = 4_000;
        var through = VirtualPops.Epoch.AddDays(days - 1);
        var pops = VirtualPops.Of(RoomKind.Frog, Seed, Bets, Names(50), through, StartOf);

        Assert.InRange(pops.Count / (double)days, VirtualPops.PerDay - 0.08, VirtualPops.PerDay + 0.08);
        Assert.Equal(pops.OrderBy(pop => pop.At), pops);
        Assert.All(pops, pop =>
        {
            var local = pop.At.ToOffset(Vietnam);
            Assert.InRange(DateOnly.FromDateTime(local.DateTime), VirtualPops.Epoch, through);
        });

        // Some days none, some days two or more, as a Poisson law gives.
        var byDay = pops.GroupBy(pop => DateOnly.FromDateTime(pop.At.ToOffset(Vietnam).DateTime)).ToDictionary(day => day.Key, day => day.Count());
        Assert.InRange(days - byDay.Count, (int)(days * 0.18), (int)(days * 0.27));
        Assert.Contains(byDay.Values, count => count >= 3);
    }

    [Fact]
    public void A_pop_holds_the_seed_and_what_it_grew_since_the_previous_one_in_whole_tens_at_a_level_of_the_room()
    {
        var pops = VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(50), VirtualPops.Epoch.AddDays(400), StartOf);
        var since = StartOf(VirtualPops.Epoch);
        foreach (var pop in pops)
        {
            var minutes = (long)(pop.At - since).TotalMinutes;
            var grown = Seed + (Seed * VirtualPops.GrowthBpPerDay * minutes / (10_000L * 24 * 60));
            Assert.InRange(pop.Amount, grown / 10 * 10, grown + (Seed * VirtualPops.MostExtraBp / 10_000));
            Assert.Equal(0, pop.Amount % 10);
            Assert.Contains(pop.Bet, Bets);
            since = pop.At;
        }

        // The middle levels the most, the dearest the least, every one of them now and then.
        var byLevel = pops.GroupBy(pop => pop.Bet).ToDictionary(level => level.Key, level => level.Count());
        Assert.Equal(Bets.Length, byLevel.Count);
        Assert.True(byLevel[10_000] > byLevel[1_000_000]);
        Assert.True(byLevel[20_000] > byLevel[1_000]);
    }

    [Fact]
    public void A_room_with_fewer_levels_pops_at_its_own()
    {
        long[] bets = [1_000, 5_000];
        var pops = VirtualPops.Of(RoomKind.Dragon, Seed, bets, Names(10), VirtualPops.Epoch.AddDays(60), StartOf);

        Assert.NotEmpty(pops);
        Assert.All(pops, pop => Assert.Contains(pop.Bet, bets));
    }

    [Fact]
    public void A_name_made_later_never_takes_a_past_pop()
    {
        var through = VirtualPops.Epoch.AddDays(120);
        var cut = StartOf(VirtualPops.Epoch.AddDays(60));
        var before = VirtualPops.Of(RoomKind.Frog, Seed, Bets, Names(40), through, StartOf);
        VirtualPopper[] more = [.. Names(40), .. Enumerable.Range(1, 40).Select(id => new VirtualPopper(10_000 + id, cut))];
        var after = VirtualPops.Of(RoomKind.Frog, Seed, Bets, more, through, StartOf);

        Assert.Equal(before.Where(pop => pop.At < cut), after.Where(pop => pop.At < cut));
        Assert.Contains(after, pop => pop.At >= cut && pop.NameId > 10_000);

        // The times, levels and amounts do not hang on the names at all.
        Assert.Equal(before.Select(pop => (pop.At, pop.Bet, pop.Amount)), after.Select(pop => (pop.At, pop.Bet, pop.Amount)));
        Assert.All(after, pop => Assert.Contains(pop.NameId, more.Select(name => name.Id)));
    }

    [Fact]
    public void Adding_a_name_moves_few_pops_to_it()
    {
        var through = VirtualPops.Epoch.AddDays(1_000);
        var before = VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(100), through, StartOf);
        var after = VirtualPops.Of(RoomKind.Dragon, Seed, Bets, [.. Names(100), new VirtualPopper(99_999, Long)], through, StartOf);

        var moved = before.Zip(after).Count(pair => pair.First.NameId != pair.Second.NameId);
        Assert.All(before.Zip(after).Where(pair => pair.First.NameId != pair.Second.NameId), pair => Assert.Equal(99_999, pair.Second.NameId));
        Assert.InRange(moved, 1, before.Count / 25);
    }

    [Fact]
    public void No_jackpot_no_level_or_no_name_yet_no_pop()
    {
        var through = VirtualPops.Epoch.AddDays(30);

        Assert.Empty(VirtualPops.Of(RoomKind.Normal, Seed, Bets, Names(10), through, StartOf));
        Assert.Empty(VirtualPops.Of(RoomKind.Dragon, 0, Bets, Names(10), through, StartOf));
        Assert.Empty(VirtualPops.Of(RoomKind.Dragon, Seed, [], Names(10), through, StartOf));
        Assert.Empty(VirtualPops.Of(RoomKind.Dragon, Seed, Bets, [], through, StartOf));
        Assert.Empty(VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(10, StartOf(through.AddDays(1))), through, StartOf));
        Assert.Empty(VirtualPops.Of(RoomKind.Dragon, Seed, Bets, Names(10), VirtualPops.Epoch.AddDays(-1), StartOf));
    }
}

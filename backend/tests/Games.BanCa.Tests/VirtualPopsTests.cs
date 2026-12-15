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

    /// <summary>
    /// The room's one jackpot (pot 0) keeps the history it showed before the gods' (step P4d): pinned on the code before it, so Sunwin's
    /// past does not move. A god's (Hải Thần's room 4: 79, 39) is its own sequence of the room and the day, the two gods' apart.
    /// </summary>
    [Fact]
    public void The_rooms_one_jackpot_keeps_its_history_and_each_gods_draws_its_own()
    {
        var through = VirtualPops.Epoch.AddDays(60);
        var parts = new List<string>();
        foreach (var kind in new[] { RoomKind.Dragon, RoomKind.Frog })
        {
            var pops = VirtualPops.Of(kind, Seed, Bets, Names(50), through, StartOf);
            Assert.Equal(pops, VirtualPops.Of(kind, 0, Seed, null, Bets, Names(50), through, StartOf));
            parts.Add($"{pops.Count}:{pops.Sum(p => p.Amount)}:{pops.Sum(p => p.NameId)}:{pops.Sum(p => p.Bet)}:{pops.Sum(p => p.At.ToUnixTimeSeconds())}");
        }

        Assert.Equal("95:5566166430:17724:9988000:170697946330|81:4870857530:13230:6138000:145525148799", string.Join("|", parts));

        var room = VirtualPops.Of(RoomKind.Frog, Seed, Bets, Names(50), through, StartOf);
        var golden = VirtualPops.Of(RoomKind.Frog, 79, Seed, null, Bets, Names(50), through, StartOf);
        var silver = VirtualPops.Of(RoomKind.Frog, 39, Seed, null, Bets, Names(50), through, StartOf);
        Assert.NotEmpty(golden);
        Assert.NotEmpty(silver);
        Assert.NotEqual(room.Select(pop => pop.At), golden.Select(pop => pop.At));
        Assert.NotEqual(golden.Select(pop => pop.At), silver.Select(pop => pop.At));
        Assert.Equal(golden, VirtualPops.Of(RoomKind.Frog, 79, Seed, null, Bets, Names(50), through, StartOf));
    }

    /// <summary>
    /// A god's virtual pops never show more than its jackpot can hold (V605 <c>full_at</c>, the ceiling its real one never passes): a
    /// ceiling just above the seed caps nearly every pop at it. A ceiling not above the seed, or past a JavaScript number, is refused.
    /// </summary>
    [Fact]
    public void A_gods_pop_never_shows_more_than_its_ceiling()
    {
        const long seed = 2_000_000;
        const long fullAt = seed + 1_000;
        var pops = VirtualPops.Of(RoomKind.Frog, 39, seed, fullAt, Bets, Names(50), VirtualPops.Epoch.AddDays(60), StartOf);

        Assert.NotEmpty(pops);
        Assert.All(pops, pop => Assert.InRange(pop.Amount, seed, fullAt));
        Assert.Contains(pops, pop => pop.Amount == fullAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => VirtualPops.Of(RoomKind.Frog, 39, seed, seed, Bets, Names(50), VirtualPops.Epoch, StartOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => VirtualPops.Of(RoomKind.Frog, 39, seed, 9_007_199_254_740_992, Bets, Names(50), VirtualPops.Epoch, StartOf));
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

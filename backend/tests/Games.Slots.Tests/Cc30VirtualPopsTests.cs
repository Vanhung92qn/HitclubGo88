using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The virtual jackpot history of the cc30 family (docs/HOP-DONG-SLOT-CC30.md §13): every version with a jackpot has pops of the tiers its
/// popup asks for, at a bet that plays for the pool, for the pool's seed and a little more; the same on every host; none for a version
/// without a jackpot, none without names.
/// </summary>
public sealed class Cc30VirtualPopsTests(ITestOutputHelper output)
{
    private const int Days = 200;

    private static readonly DateOnly Through = SlotVirtualBoard.Epoch.AddDays(Days - 1);

    private static readonly VirtualName[] Names =
        [.. Enumerable.Range(1, 40).Select(i => new VirtualName(9_000 + i, $"khach{i:00}", DayStart(SlotVirtualBoard.Epoch.AddDays(60)).AddMinutes(i)))];

    public static TheoryData<short> WithAJackpot => [.. Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count > 0).Select(slot => slot.GameId)];

    private static DateTimeOffset DayStart(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));

    [Theory]
    [MemberData(nameof(WithAJackpot))]
    public void A_version_s_pools_pop_now_and_then_for_their_seed_and_a_little_more_at_a_bet_that_plays_for_them(short game)
    {
        var slot = Cc30Slots.Of(game)!;
        var pops = Cc30VirtualPops.Of(slot, Names, Through, DayStart);
        Assert.Equal(pops.Select(Line), Cc30VirtualPops.Of(slot, Names, Through, DayStart).Select(Line));
        Assert.Equal(pops.OrderBy(pop => pop.At), pops);

        // GRAND in every one of them: the popup asks "GRAND-MAJOR", so its first page is full within days of the epoch.
        var told = slot.Jackpots.Tiers.Where(Cc30VirtualPops.PopsPerDay.ContainsKey).ToList();
        Assert.Contains(JackpotTier.Grand, told);
        foreach (var tier in told)
        {
            var mine = pops.Where(pop => pop.Description == JackpotTiers.Name(tier)).ToList();
            Assert.InRange(mine.Count, Days * Cc30VirtualPops.PopsPerDay[tier] * 0.75, Days * Cc30VirtualPops.PopsPerDay[tier] * 1.25);
            Assert.All(mine, pop =>
            {
                Assert.True(pop is { Jackpot: true, SessionId: > 0 });
                Assert.Contains(Names, name => name.Id == pop.NameId && name.Name == pop.Name);
                Assert.Contains(slot.Bets.All, bet => bet.TotalBet == pop.Stake
                    && slot.Jackpots.Seed(tier, slot.PoolBet(bet)) is var seed && pop.Paid >= seed && pop.Paid <= seed * 2);
            });
        }

        // Nothing but those tiers: a MINI or a MINOR no popup asks for is not told of.
        Assert.All(pops, pop => Assert.Contains(told, tier => JackpotTiers.Name(tier) == pop.Description));
        output.WriteLine($"{game}: {string.Join(", ", pops.GroupBy(pop => pop.Description).Select(tier => $"{tier.Count()} {tier.Key} from {tier.Min(pop => pop.Paid):N0} to {tier.Max(pop => pop.Paid):N0}"))} in {Days} days");
    }

    [Fact]
    public void A_version_without_a_jackpot_has_none_and_no_names_no_pops()
    {
        var without = Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count == 0).ToList();
        Assert.NotEmpty(without);
        Assert.All(without, slot => Assert.Empty(Cc30VirtualPops.Of(slot, Names, Through, DayStart)));
        Assert.All(Cc30Slots.All, slot => Assert.Empty(Cc30VirtualPops.Of(slot, [], Through, DayStart)));
    }

    [Fact]
    public void Two_tiers_of_a_version_and_two_versions_do_not_pop_together()
    {
        var both = Cc30Slots.All.First(slot => slot.Jackpots.Tiers.Contains(JackpotTier.Major) && slot.Jackpots.Tiers.Contains(JackpotTier.Grand));
        var pops = Cc30VirtualPops.Of(both, Names, Through, DayStart);
        var other = Cc30VirtualPops.Of(Cc30Slots.All.First(slot => slot.Jackpots.Tiers.Count > 0 && slot != both), Names, Through, DayStart);

        // An instant is drawn to the minute: a few may meet, a series drawn twice would meet every time.
        var major = pops.Where(pop => pop.Description == "MAJOR").Select(pop => pop.At).ToHashSet();
        Assert.True(pops.Count(pop => pop.Description == "GRAND" && major.Contains(pop.At)) <= 5);
        Assert.True(other.Count(pop => major.Contains(pop.At)) <= 5);
    }

    private static string Line(VirtualWin win) => $"{win with { Symbols = [] }}";
}

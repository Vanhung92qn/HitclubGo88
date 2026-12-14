using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Who a round's crowd is and what each share shows (P7c §6.1): one side a round for every name, names made before the round
/// and in the room for a shift, shares that are stacks of the table's chips within the round's bounds, a chunk that shows new
/// names before repeats and never passes the room the loss ceiling leaves — and nothing changed until a chunk is kept.
/// </summary>
public sealed class CrowdSplitTests
{
    private static readonly DateTimeOffset Opening = new(2026, 10, 14, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_name_takes_one_side_a_round_and_the_room_splits_about_evenly()
    {
        const long Round = 4_242;
        var tai = Enumerable.Range(1, 10_000).Count(id => CrowdSplit.SideOf(id, Round) == Side.Tai);

        Assert.InRange(tai, 4_800, 5_200);
        Assert.All(Enumerable.Range(1, 100), id => Assert.Equal(CrowdSplit.SideOf(id, Round), CrowdSplit.SideOf(id, Round)));
        // From round to round a name changes sides as people do.
        Assert.InRange(Enumerable.Range(1, 10_000).Count(id => CrowdSplit.SideOf(id, Round) != CrowdSplit.SideOf(id, Round + 1)), 4_800, 5_200);
    }

    [Fact]
    public void A_rounds_names_are_made_before_it_in_the_room_and_on_one_side_only()
    {
        var identities = Enumerable.Range(1, 6_000).Select(id => new CrowdIdentity(id, Opening.AddDays(-1))).ToList();
        identities.Add(new CrowdIdentity(6_001, Opening.AddSeconds(1))); // made after the opening: never in this round

        var tai = CrowdSplit.Names(identities, 77, Side.Tai, Opening, presence: 0.5);
        var xiu = CrowdSplit.Names(identities, 77, Side.Xiu, Opening, presence: 0.5);

        Assert.Empty(tai.Intersect(xiu));
        Assert.DoesNotContain(6_001, tai.Concat(xiu));
        Assert.InRange(tai.Count + xiu.Count, 2_800, 3_200); // half the room present
        Assert.All(tai, id => Assert.Equal(Side.Tai, CrowdSplit.SideOf(id, 77)));
        Assert.Equal(tai, CrowdSplit.Names(identities, 77, Side.Tai, Opening, presence: 0.5)); // same round, same order
        // The whole room present: every name made before the round — but the big names, which show in their entries only.
        var big = Enumerable.Range(1, 6_000).Count(id => CrowdSplit.IsBigName(id));
        Assert.Equal(6_000 - big, CrowdSplit.Names(identities, 77, Side.Tai, Opening, 1.0).Count + CrowdSplit.Names(identities, 77, Side.Xiu, Opening, 1.0).Count);
    }

    /// <summary>
    /// The big names (P7d): a fixed 1 % of the names, never among a round's names whatever the list and the room — a big name
    /// shows in its entries only — and drawn for those on the crowd's own terms: made before the round, in the room at its
    /// opening, one side a round, in the round's own order. Together the two are every name the side may show.
    /// </summary>
    [Fact]
    public void A_big_name_is_never_one_of_a_rounds_names_and_enters_on_the_crowds_terms()
    {
        var identities = Enumerable.Range(1, 20_000).Select(id => new CrowdIdentity(id, Opening.AddDays(-1))).ToList();
        var bigIds = identities.Select(identity => identity.Id).Where(CrowdSplit.IsBigName).ToList();
        var late = Enumerable.Range(20_001, 1_000).First(id => CrowdSplit.IsBigName(id));
        identities.Add(new CrowdIdentity(late, Opening.AddSeconds(1))); // a big name made after the opening: never in this round
        Assert.InRange(bigIds.Count, 160, 240); // about 200 of 20,000

        foreach (var presence in new[] { 0.2, 0.6, 1.0 })
        {
            for (var round = 1L; round <= 30; round++)
            {
                foreach (var side in (Side[])[Side.Tai, Side.Xiu])
                {
                    var names = CrowdSplit.Names(identities, round, side, Opening, presence);
                    var big = CrowdSplit.BigNames(identities, round, side, Opening, presence);

                    Assert.DoesNotContain(names, CrowdSplit.IsBigName);
                    Assert.All(big, id => Assert.True(CrowdSplit.IsBigName(id) && CrowdSplit.SideOf(id, round) == side && CrowdSplit.Present(id, Opening, presence)));
                    Assert.DoesNotContain(late, big);
                    var showable = identities
                        .Where(identity => identity.CreatedAt < Opening && CrowdSplit.Present(identity.Id, Opening, presence) && CrowdSplit.SideOf(identity.Id, round) == side)
                        .Select(identity => identity.Id);
                    Assert.Equal(showable.Order(), names.Concat(big).Order());
                }
            }
        }

        // The round's own order, the same on every read; the whole room present, every big name enters on one side or the other.
        Assert.Equal(CrowdSplit.BigNames(identities, 7, Side.Tai, Opening, 0.6), CrowdSplit.BigNames([.. Enumerable.Reverse(identities)], 7, Side.Tai, Opening, 0.6));
        Assert.Equal(bigIds.Count, CrowdSplit.BigNames(identities, 7, Side.Tai, Opening, 1.0).Count + CrowdSplit.BigNames(identities, 7, Side.Xiu, Opening, 1.0).Count);
    }

    [Fact]
    public void The_room_keeps_its_faces_for_a_shift_and_changes_over_the_day()
    {
        var ids = Enumerable.Range(1, 5_000).ToArray();
        int Same(DateTimeOffset a, DateTimeOffset b) => ids.Count(id => CrowdSplit.Present(id, a, 0.5) == CrowdSplit.Present(id, b, 0.5));

        Assert.True(Same(Opening, Opening.AddMinutes(2)) > 4_600);      // a round later: nearly the same room
        Assert.InRange(Same(Opening, Opening.AddHours(5)), 2_250, 2_750); // hours later: chance alone
        Assert.InRange(ids.Count(id => CrowdSplit.Present(id, Opening, 0.3)), 1_350, 1_650);
    }

    /// <summary>
    /// A share keeps as many significant digits as a real player's stake (the old system's measure, 27,861 bets): round ones,
    /// typed ones, and nearly half down to the last coin — within the round's minimum and the largest share, and not piled up
    /// at the largest.
    /// </summary>
    [Fact]
    public void A_share_keeps_as_many_digits_as_a_persons_stake_within_the_minimum_and_the_largest_share()
    {
        var random = new Random(11);
        const int Draws = 40_000;
        var amounts = Enumerable.Range(0, Draws).Select(_ => CrowdSplit.ShareAmount(300_000, 1_000, 10_000_000, random)).ToList();

        Assert.All(amounts, amount => Assert.InRange(amount, 1_000, 10_000_000));
        Assert.InRange(amounts.Average(), 200_000, 400_000);
        Assert.True(amounts.Count(a => a <= 100_000) > Draws / 5);   // many bets small...
        Assert.InRange(amounts.Count(a => a == 10_000_000), 0, Draws / 100); // ...none piled up at the largest share
        foreach (var (digits, perMille) in CrowdSplit.DigitsPerMille)
        {
            var seen = digits == int.MaxValue ? amounts.Count(a => Significant(a) >= 5) : amounts.Count(a => Significant(a) == digits);
            Assert.InRange(seen * 1_000 / Draws, perMille - 15, perMille + 15);
        }

        Assert.All(Enumerable.Range(0, 1_000), _ => Assert.Equal(10_000, CrowdSplit.ShareAmount(10, 10_000, 10_000_000, random)));
        Assert.Equal((123_000L, 120_000L, 100_000L, 123_457L), (CrowdSplit.Significant(123_457, 3, long.MaxValue), CrowdSplit.Significant(123_457, 2, long.MaxValue), CrowdSplit.Significant(123_457, 1, long.MaxValue), CrowdSplit.Significant(123_457, int.MaxValue, long.MaxValue)));
        Assert.Equal(9_000_000, CrowdSplit.Significant(9_600_000, 1, 9_999_999)); // rounding would pass the limit: rounded down
    }

    // How many significant digits an amount shows: 521,000 three, 1,234,567 seven.
    private static int Significant(long amount)
    {
        var text = amount.ToString(System.Globalization.CultureInfo.InvariantCulture).TrimEnd('0');
        return text.Length;
    }

    [Fact]
    public void A_chunk_shows_new_names_first_then_repeats_of_names_already_shown()
    {
        var cast = new CrowdCast([.. Enumerable.Range(1, 100).Select(i => (long)i)], []);
        var random = new Random(5);

        var first = cast.Draw(1_000_000, newcomers: 10, counter: 0, headroom: long.MaxValue, 10_000_000, 1_000, random)!;
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i), first.Shares.IdentityIds.Order()); // no one to repeat yet
        cast.Keep(first);

        var second = cast.Draw(1_000_000, newcomers: 10, counter: 0, headroom: long.MaxValue, 10_000_000, 1_000, random)!;
        var fresh = second.Shares.IdentityIds.Where(id => id > 10).ToList();
        Assert.Equal(Enumerable.Range(11, 10).Select(i => (long)i), fresh.Order());
        Assert.All(second.Shares.IdentityIds.Where(id => id <= 10), id => Assert.InRange(id, 1, 10)); // repeats: shown names only
        Assert.Equal(second.Shares.IdentityIds.Count, second.Shares.Amounts.Count);
    }

    [Fact]
    public void A_drawn_chunk_changes_nothing_until_it_is_kept()
    {
        var cast = new CrowdCast([1, 2, 3, 4, 5, 6], []);
        var random = new Random(9);

        var once = cast.Draw(100_000, 3, 0, long.MaxValue, 10_000_000, 1_000, random)!;
        var again = cast.Draw(100_000, 3, 0, long.MaxValue, 10_000_000, 1_000, random)!;

        Assert.Equal(once.Shares.IdentityIds.Order(), again.Shares.IdentityIds.Order());
        Assert.Equal(0, cast.ShownCount);
        cast.Keep(again);
        Assert.Equal(3, cast.ShownCount);
        Assert.Equal([4L, 5L, 6L], cast.Draw(100_000, 3, 0, long.MaxValue, 10_000_000, 1_000, random)!.Shares.IdentityIds.Where(id => id > 3).Order());
    }

    [Fact]
    public void A_chunk_never_passes_the_room_the_loss_ceiling_leaves()
    {
        var random = new Random(13);
        for (var i = 0; i < 2_000; i++)
        {
            var cast = new CrowdCast([.. Enumerable.Range(1, 500).Select(n => (long)n)], [600, 601]);
            var headroom = random.NextInt64(0, 300_000_000);

            var draw = cast.Draw(50_000_000, 40, counter: 400_000_000, headroom, 10_000_000, 1_000, random);

            if (draw is null)
            {
                continue;
            }

            Assert.True(draw.Shares.Amounts.Sum() <= headroom);
            Assert.InRange(draw.Shares.Amounts.Count, 1, TaiXiuClassicCrowdStore.MaxShares);
        }

        Assert.Null(new CrowdCast([1, 2], []).Draw(50_000, 2, 0, headroom: 999, 10_000_000, 1_000, random)); // not even one chip fits
    }

    [Fact]
    public void Leaning_brings_in_new_names_with_bigger_stacks_and_stays_within_a_chunks_thousand_shares()
    {
        var random = new Random(17);
        var cast = new CrowdCast([.. Enumerable.Range(1, 5_000).Select(n => (long)n)], []);

        var plain = cast.Draw(50_000_000, 60, 0, long.MaxValue, 10_000_000, 1_000, random)!;
        var leaning = cast.Draw(50_000_000, 60, 500_000_000, long.MaxValue, 10_000_000, 1_000, random)!;
        var huge = cast.Draw(50_000_000, 60, 100_000_000_000, long.MaxValue, 10_000_000, 1_000, random)!;

        Assert.True(leaning.Shares.Amounts.Sum() > plain.Shares.Amounts.Sum() + 200_000_000);
        Assert.True(leaning.Shares.IdentityIds.Distinct().Count() > plain.Shares.IdentityIds.Distinct().Count());
        Assert.Equal(TaiXiuClassicCrowdStore.MaxShares, huge.Shares.Amounts.Count);
    }

    [Fact]
    public void A_round_taken_over_mid_way_skips_the_names_it_has_shown()
    {
        var cast = new CrowdCast([1, 2, 3, 4, 5, 6, 7, 8], shown: [1, 2, 3]);

        var draw = cast.Draw(100_000, newcomers: 3, counter: 0, long.MaxValue, 10_000_000, 1_000, new Random(1))!;

        Assert.Equal([4L, 5L, 6L], draw.Shares.IdentityIds.Where(id => id > 3).Order());
    }
}

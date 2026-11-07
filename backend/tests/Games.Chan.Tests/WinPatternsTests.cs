using System.Collections.Immutable;

namespace Games.Chan.Tests;

/// <summary>
/// Each pattern on a hand built from its help picture's definition (IMG-CU1…7), the points of the money picture's examples
/// (IMG-TT) and the call rules of IMG-LC6 (docs/HOP-DONG-CHAN.md §12.4–12.6).
/// </summary>
public sealed class WinPatternsTests
{
    // Faces by client number: 0–7 Nhị…Cửu Vạn, 8–15 Nhị…Cửu Văn, 16–23 Nhị…Cửu Sách, 24 Chi Chi.
    private static ImmutableArray<Face> F(params int[] faces) => [.. faces.Select(face => new Face(face))];

    private static WinContext Win(
        int[] hand,
        int? winning,
        WinWay way = WinWay.Drawn,
        LaidGroup[]? laid = null,
        bool ownSpot = false,
        bool earth = false,
        bool streak = false,
        int claims = 0,
        int fours = 0,
        bool noPair = false) =>
        new(F(hand), winning is { } card ? new Face(card) : null, [.. laid ?? []], way, ownSpot, earth, streak, claims, fours, noPair);

    private static PatternTally Call(params Pattern[] patterns) => PatternTally.FromIds(patterns.Select(pattern => (int)pattern))!;

    private static PatternTally Only(WinContext win)
    {
        var readings = WinPatterns.Readings(win);
        return Assert.Single(readings);
    }

    // Seven same pairs and three rank pairs, won on Thất Sách into a rank pair: nothing special.
    private static readonly int[] PlainHand = [0, 0, 9, 9, 10, 10, 12, 12, 14, 14, 24, 24, 3, 3, 5, 15, 23, 1, 17];
    private const int PlainWinning = 21;

    // Bạch Thủ shapes: five same pairs, four rank pairs, one loose card.
    private static readonly int[] LoneOnTwoMyriads = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23, 0];

    [Fact]
    public void A_win_with_nothing_special_is_plain()
    {
        var win = Win(PlainHand, PlainWinning);
        Assert.Equal(Call(Pattern.Plain), Only(win));

        var right = WinPatterns.Judge(win, Call(Pattern.Plain));
        Assert.Equal(CallOutcome.Right, right.Outcome);
        Assert.Equal(2, right.Points);

        var wrong = WinPatterns.Judge(win, Call(Pattern.Streak));
        Assert.Equal(CallOutcome.Wrong, wrong.Outcome);
        Assert.Equal([Pattern.Streak], wrong.Invalid);

        Assert.Equal(CallOutcome.Silent, WinPatterns.Judge(win, PatternTally.Empty).Outcome);
    }

    /// <summary>IMG-TT example 1: Bạch Thủ (4) + Thông (1) + Trì (1) = 6 points.</summary>
    [Fact]
    public void Money_example_one_lone_wait_streak_own_spot_is_six_points()
    {
        var win = Win(LoneOnTwoMyriads, 0, ownSpot: true, streak: true);
        Assert.Equal(Call(Pattern.Streak, Pattern.OwnSpot, Pattern.LoneWait), Only(win));

        var verdict = WinPatterns.Judge(win, Call(Pattern.LoneWait, Pattern.Streak, Pattern.OwnSpot));
        Assert.Equal(CallOutcome.Right, verdict.Outcome);
        Assert.Equal(6, verdict.Points);

        // Short of an optional pattern: still right, paid for what was called.
        Assert.Equal(4, WinPatterns.Judge(win, Call(Pattern.LoneWait)).Points);

        // Short of the mandatory lone wait: wrong.
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.Streak, Pattern.OwnSpot)).Outcome);
    }

    /// <summary>IMG-TT example 3: Tám Đỏ (8) + Thông (1) + 2 Lèo (4) = 13 points.</summary>
    [Fact]
    public void Money_example_three_eight_red_streak_two_trios_is_thirteen_points()
    {
        int[] hand = [7, 7, 22, 22, 24, 24, 6, 6, 0, 0, 9, 9, 2, 10, 3, 11, 4, 20, 5];
        var win = Win(hand, 13, streak: true);
        Assert.Equal(Call(Pattern.Streak, Pattern.EightRed, Pattern.RedTrio, Pattern.RedTrio), Only(win));

        var verdict = WinPatterns.Judge(win, Call(Pattern.EightRed, Pattern.Streak, Pattern.RedTrio, Pattern.RedTrio));
        Assert.Equal(CallOutcome.Right, verdict.Outcome);
        Assert.Equal(13, verdict.Points);

        // Three Lèo where there are two: wrong.
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.RedTrio, Pattern.RedTrio, Pattern.RedTrio)).Outcome);
    }

    /// <summary>IMG-TT example 5: Hoa Rơi Cửa Phật (20) + Kính Tứ Chi (9) = 29 points before the table's cap.</summary>
    [Fact]
    public void Money_example_five_points_before_the_cap()
    {
        Assert.Equal(29, Call(Pattern.FlowerAtTemple, Pattern.FourChiChi).Points);
    }

    [Fact]
    public void Flower_at_temple_may_stand_alone_or_with_the_lone_wait_and_own_spot_paying_nothing()
    {
        // A rank pair with Ngũ Vạn (Chùa) eaten; an own-spot lone wait won on Nhị Vạn (Hoa).
        int[] hand = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 0];
        var win = Win(hand, 0, laid: [new LaidGroup(LaidKind.Eaten, new Face(3), new Face(19))], ownSpot: true);
        Assert.Equal(Call(Pattern.OwnSpot, Pattern.LoneWait, Pattern.FlowerAtTemple), Only(win));

        Assert.Equal(20, WinPatterns.Judge(win, Call(Pattern.FlowerAtTemple)).Points);
        Assert.Equal(20, WinPatterns.Judge(win, Call(Pattern.FlowerAtTemple, Pattern.LoneWait, Pattern.OwnSpot)).Points);
        Assert.Equal(5, WinPatterns.Judge(win, Call(Pattern.LoneWait, Pattern.OwnSpot)).Points);
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.OwnSpot)).Outcome);
    }

    [Fact]
    public void Mansion_needs_four_and_five_myriads_pairs_in_hand()
    {
        int[] hand = [2, 2, 3, 3, 24, 24, 9, 9, 12, 12, 1, 17, 5, 21, 14, 22, 15, 23, 0];
        var win = Win(hand, 0, ownSpot: true);
        Assert.Equal(Call(Pattern.OwnSpot, Pattern.LoneWait, Pattern.MansionFlower), Only(win));
        Assert.Equal(30, WinPatterns.Judge(win, Call(Pattern.MansionFlower)).Points);

        // Not in the own spot: a plain lone wait, no picture.
        Assert.Equal(Call(Pattern.LoneWait), Only(Win(hand, 0)));
    }

    [Fact]
    public void Fisherman_needs_chi_chi_and_five_strings_pairs_in_hand()
    {
        int[] hand = [24, 24, 19, 19, 9, 9, 10, 10, 12, 12, 1, 17, 2, 18, 5, 21, 15, 23, 6];
        var win = Win(hand, 6, ownSpot: true);
        Assert.Equal(Call(Pattern.OwnSpot, Pattern.LoneWait, Pattern.Fisherman), Only(win));
        Assert.Equal(30, WinPatterns.Judge(win, Call(Pattern.Fisherman)).Points);
    }

    [Fact]
    public void Fish_in_courtyard_eats_five_myriads_and_wins_on_eight_myriads()
    {
        int[] hand = [24, 24, 9, 9, 10, 10, 12, 12, 23, 23, 1, 17, 2, 18, 5, 21, 6];
        var win = Win(hand, 6, laid: [new LaidGroup(LaidKind.Eaten, new Face(11), new Face(3))], ownSpot: true);
        Assert.Equal(Call(Pattern.OwnSpot, Pattern.LoneWait, Pattern.FishInCourtyard), Only(win));
    }

    [Fact]
    public void A_lone_wait_on_chi_chi_is_its_own_pattern()
    {
        int[] hand = [0, 0, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23, 24];
        var win = Win(hand, 24);
        Assert.Equal(Call(Pattern.LoneWaitChiChi), Only(win));
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.LoneWait)).Outcome);
        Assert.Equal(6, WinPatterns.Judge(win, Call(Pattern.LoneWaitChiChi)).Points);
    }

    [Fact]
    public void Ten_same_pairs()
    {
        // Lục Văn and Lục Sách pairs also read as two rank pairs (eight same pairs: still a win, a plain one) — two readings,
        // the better first; calling Suông fits the second (owner decision Q3).
        int[] hand = [0, 0, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14, 20, 20, 23, 23, 24];
        var win = Win(hand, 24);
        Assert.Equal([Call(Pattern.TenPairs), Call(Pattern.Plain)], WinPatterns.Readings(win));
        Assert.Equal(12, WinPatterns.Judge(win, Call(Pattern.TenPairs)).Points);
        Assert.Equal(CallOutcome.Right, WinPatterns.Judge(win, Call(Pattern.Plain)).Outcome);
    }

    [Fact]
    public void All_black_four_chi_chi_and_shrimp()
    {
        int[] black = [0, 0, 9, 9, 10, 10, 12, 12, 14, 14, 3, 3, 1, 17, 2, 18, 5, 21, 4];
        Assert.Equal(Call(Pattern.AllBlack), Only(Win(black, 20)));

        int[] chiChi = [24, 24, 24, 24, 0, 0, 9, 9, 10, 10, 12, 12, 1, 17, 2, 18, 5, 4, 20];
        Assert.Equal(Call(Pattern.FourChiChi), Only(Win(chiChi, 21)));

        int[] shrimp = [0, 0, 9, 9, 10, 10, 12, 12, 14, 14, 24, 24, 1, 17, 5, 15, 23, 4, 20];
        Assert.Equal(Call(Pattern.Shrimp), Only(Win(shrimp, 13)));
    }

    [Fact]
    public void Double_pair_and_the_win_on_a_double_pair()
    {
        var twoEaten = new[] { new LaidGroup(LaidKind.Eaten, new Face(9), new Face(9)), new LaidGroup(LaidKind.Eaten, new Face(9), new Face(9)) };
        int[] hand = [0, 0, 10, 10, 12, 12, 14, 14, 1, 17, 5, 21, 15, 23, 4];
        Assert.Equal(Call(Pattern.DoublePair), Only(Win(hand, 20, laid: twoEaten)));

        var oneEaten = new[] { new LaidGroup(LaidKind.Eaten, new Face(9), new Face(9)) };
        int[] waiting = [0, 0, 10, 10, 12, 12, 14, 14, 1, 17, 5, 21, 15, 23, 4, 20, 9];
        var win = Win(waiting, 9, laid: oneEaten);
        Assert.Equal(Call(Pattern.DoublePairWin, Pattern.LoneWait), Only(win));
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.DoublePairWin)).Outcome);
        Assert.Equal(5, WinPatterns.Judge(win, Call(Pattern.DoublePairWin, Pattern.LoneWait)).Points);
    }

    [Fact]
    public void A_heaven_win_may_leave_its_lone_wait_uncalled()
    {
        // The plain hand also pairs as six same pairs and four rank pairs (Tam Văn's pair split into two rank pairs with Tam Vạn
        // and Tam Sách): as dealt, that reading is a lone wait too.
        int[] plain = [.. PlainHand, PlainWinning];
        var heaven = Win(plain, null, WinWay.AtDeal);
        Assert.Equal([Call(Pattern.HeavenWin, Pattern.LoneWait), Call(Pattern.HeavenWin)], WinPatterns.Readings(heaven));
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(heaven, Call(Pattern.Plain)).Outcome);
        Assert.Equal(4, WinPatterns.Judge(heaven, Call(Pattern.HeavenWin)).Points);

        int[] lone = [.. LoneOnTwoMyriads, 0];
        var heavenLone = Win(lone, null, WinWay.AtDeal);
        Assert.Equal(Call(Pattern.HeavenWin, Pattern.LoneWait), Only(heavenLone));
        Assert.Equal(4, WinPatterns.Judge(heavenLone, Call(Pattern.HeavenWin)).Points);
        Assert.Equal(5, WinPatterns.Judge(heavenLone, Call(Pattern.HeavenWin, Pattern.LoneWait)).Points);
    }

    [Fact]
    public void A_claim_win_on_the_fourth_card_and_earlier_claims()
    {
        int[] hand = [3, 3, 3, 0, 0, 9, 9, 10, 10, 12, 12, 24, 24, 1, 17, 5, 21, 15, 23];
        var win = Win(hand, 3, WinWay.ClaimWin, earth: true);

        // Read with Tam Văn's pair split, the fourth Ngũ Vạn closes a lone wait: two readings.
        Assert.Equal(
            [Call(Pattern.EarthWin, Pattern.ClaimWin, Pattern.LoneWait), Call(Pattern.EarthWin, Pattern.ClaimWin)],
            WinPatterns.Readings(win));
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.EarthWin)).Outcome);
        Assert.Equal(5, WinPatterns.Judge(win, Call(Pattern.EarthWin, Pattern.ClaimWin)).Points);
        Assert.Equal(6, WinPatterns.Judge(win, Call(Pattern.EarthWin, Pattern.ClaimWin, Pattern.LoneWait)).Points);

        var claims = Win(PlainHand, PlainWinning, claims: 2);
        Assert.Equal(Call(Pattern.Claim, Pattern.Claim), Only(claims));
        Assert.Equal(4, WinPatterns.Judge(claims, Call(Pattern.Claim, Pattern.Claim)).Points);
        Assert.Equal(3, WinPatterns.Judge(claims, Call(Pattern.Claim)).Points);
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(claims, Call(Pattern.Claim, Pattern.Claim, Pattern.Claim)).Outcome);
    }

    [Fact]
    public void Plain_calls_alone()
    {
        var win = Win(PlainHand, PlainWinning, streak: true);
        Assert.Equal(Call(Pattern.Streak), Only(win));
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.Plain)).Outcome);
        Assert.Equal(CallOutcome.Wrong, WinPatterns.Judge(win, Call(Pattern.Plain, Pattern.Streak)).Outcome);
    }

    [Fact]
    public void Heaven_four_and_no_pair_start_come_from_the_deal()
    {
        var win = Win(PlainHand, PlainWinning, fours: 2, noPair: true);
        Assert.Equal(Call(Pattern.HeavenFour, Pattern.HeavenFour, Pattern.NoPairStart), Only(win));
        Assert.Equal(12 + 1 + 1, WinPatterns.Judge(win, Call(Pattern.NoPairStart, Pattern.HeavenFour, Pattern.HeavenFour)).Points);
    }

    [Fact]
    public void An_unknown_id_is_no_call_and_cards_that_do_not_win_cannot_be_judged()
    {
        Assert.Null(PatternTally.FromIds([17]));
        Assert.Null(PatternTally.FromIds([0]));
        Assert.Equal([21, 21, 2], PatternTally.FromIds([21, 2, 21])!.Ids.OrderDescending());
        Assert.Throws<ArgumentException>(() => WinPatterns.Judge(Win(PlainHand, 4), Call(Pattern.Plain)));
    }
}

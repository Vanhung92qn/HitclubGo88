using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

public sealed class NaturalsTests
{
    [Theory]
    [InlineData("As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh", NaturalKind.Dragon)]
    [InlineData("2s 3s 4s 5s 6s | 7s 8s 9s Ts Js | Qs Ks As", NaturalKind.DragonOneSuit)] // the client alone would call it a dragon
    [InlineData("As Ac Kd Kh Qs | Qc Jd Jh Ts Tc | 9d 9h 2s", NaturalKind.SixPairs)]
    [InlineData("As Ac Ad Kh Ks | Qc Qd Jh Js Tc | Td 9h 9s", NaturalKind.FivePairsAndTriple)]
    [InlineData("7s 7c 7d 7h Ks | Kc Qs Qc Js Jc | Ts Tc 2s", NaturalKind.SixPairs)] // four sevens are two pairs
    [InlineData("As Ks Qs Js 9s | Ac Kc Qc Jc 9c | 2s 3c 4s", NaturalKind.OneColor)] // thirteen black
    [InlineData("3s 4c 5d 6h 7s | 9c Td Jh Qs Kc | Ah 2d 3h", NaturalKind.ThreeStraights)]
    [InlineData("2h 5h 9h Jh Kh | 3d 6d 8d Td Qd | 4c 7c 9c", NaturalKind.ThreeFlushes)]
    public void A_hand_is_the_mau_binh_the_client_shows(string hand, NaturalKind kind) =>
        Assert.Equal(kind, Naturals.Of(Hand(hand)));

    [Theory]
    [InlineData("As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd 2h")] // twelve ranks
    [InlineData("As Ac Kd Kh Qs | Qc Jd Jh Ts Tc | 9d 8h 2s")] // five pairs
    [InlineData("3s 4c 5d 6h 7s | 9c Td Jh Qs Kc | Ah 2d 4h")] // the three is not three in a row
    [InlineData("As Ks Qs Js 9s | Ac Kc Qc Jc 9c | 2s 3c 4d")] // twelve black
    public void A_near_miss_is_no_mau_binh(string hand) => Assert.Null(Naturals.Of(Hand(hand)));

    [Fact]
    public void Three_straights_and_three_flushes_depend_on_the_rows_as_laid_out()
    {
        // The same thirteen cards as the three straights above, the three-card row swapped with two of the middle.
        Assert.Null(Naturals.Of(Hand("3s 4c 5d 6h 7s | 9c Td Ah 2d Kc | Jh Qs 3h")));
    }

    /// <summary>L3 — and the wire codes the client prints (BV:1137): 4 is six pairs and 5 five pairs and a triple, unlike Go88.</summary>
    [Theory]
    [InlineData(NaturalKind.ThreeStraights, 2, 8)]
    [InlineData(NaturalKind.ThreeFlushes, 3, 8)]
    [InlineData(NaturalKind.SixPairs, 4, 8)]
    [InlineData(NaturalKind.FivePairsAndTriple, 5, 10)]
    [InlineData(NaturalKind.OneColor, 8, 30)]
    [InlineData(NaturalKind.Dragon, 10, 50)]
    [InlineData(NaturalKind.DragonOneSuit, 11, 100)]
    public void A_mau_binh_has_its_code_and_its_payout(NaturalKind kind, int code, int payout)
    {
        Assert.Equal(code, (int)kind);
        Assert.Equal(payout, Naturals.Payout(kind));
        Assert.True(Naturals.Payout(kind) <= Naturals.HighestPayout);
    }
}

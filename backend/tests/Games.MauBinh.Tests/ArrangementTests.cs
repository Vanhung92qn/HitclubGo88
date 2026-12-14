using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

public sealed class ArrangementTests
{
    private static readonly Arrangement Sound = Hand("As Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c");

    [Fact]
    public void The_wire_order_is_chi_1_then_middle_then_the_three()
    {
        Assert.Equal(Row("As Ac 7d 7h 2s"), Sound.Back);
        Assert.Equal(Row("Ks Kd 9c 8h 3s"), Sound.Middle);
        Assert.Equal(Row("Qs Jd 4c"), Sound.Front);
        Assert.Equal(Sound.Back, Sound.Row(RowPosition.Back));
        Assert.Equal(Sound.Front, Sound.Row(RowPosition.Front));
    }

    [Theory]
    [InlineData("As Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c", false)]
    [InlineData("Ks Kd 9c 8h 3s | As Ac 7d 7h 2s | Qs Jd 4c", true)] // middle above chi 1
    [InlineData("Ks Qc 9d 5h 3s | Kc Qd 8d 6h 4s | 2s 3c 5d", false)] // the client's tie: K-Q-9 not below K-Q-8
    [InlineData("Kc Qd 8d 6h 4s | Ks Qc 9d 5h 3s | 2s 3c 5d", false)] // ... nor the other way round
    [InlineData("9s 8c 6d 5h 3s | Ts 7c 4d 2h 2s | Js Jd 3c", true)] // chi 1 high cards below the middle's pair
    [InlineData("As Kc 9d 7h 6s | Qs Jc 8d 5h 4c | Ah Kh Qh", true)] // high cards: the three's ace over the middle's queen
    public void Binh_lung_is_what_the_client_says_it_is(string hand, bool fouled) =>
        Assert.Equal(fouled, FlatScoopsRules.Rules.IsFouled(Hand(hand)));

    [Fact]
    public void A_sent_arrangement_must_be_exactly_the_hand_dealt()
    {
        var dealt = Sound.Cards;
        var shuffled = Sound.Codes.Reverse().ToArray();
        Assert.Equal(shuffled, Arrangement.Parse(shuffled, dealt)!.Codes);

        Assert.Null(Arrangement.Parse(null, dealt));
        Assert.Null(Arrangement.Parse(shuffled[..12], dealt));
        Assert.Null(Arrangement.Parse([.. shuffled, 0], dealt));
        var twice = shuffled.ToArray();
        twice[1] = twice[0];
        Assert.Null(Arrangement.Parse(twice, dealt));
        var foreign = shuffled.ToArray();
        foreign[0] = Enumerable.Range(0, 52).First(c => !Sound.Codes.Contains(c));
        Assert.Null(Arrangement.Parse(foreign, dealt));
        var outOfRange = shuffled.ToArray();
        outOfRange[0] = 52;
        Assert.Null(Arrangement.Parse(outOfRange, dealt));
        outOfRange[0] = -1;
        Assert.Null(Arrangement.Parse(outOfRange, dealt));
    }
}

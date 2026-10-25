using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.LocThu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Lộc Thú slot machine's reels (docs/THIET-KE-BAU-CUA.md §11): two animals a round, the same for the same round on
/// every host, spread over the six animals as the live table's — the two equal about one round in six.
/// </summary>
public sealed class BauCuaLocThuSlotReelsTests
{
    [Fact]
    public void A_rounds_reels_are_the_same_wherever_they_are_drawn()
    {
        Assert.Equal(BauCuaLocThuSlotReels.Of(777_651), BauCuaLocThuSlotReels.Of(777_651));
    }

    [Fact]
    public void The_reels_spread_over_the_six_animals_each_and_match_each_other_about_one_round_in_six()
    {
        const int Rounds = 60_000;
        var first = new int[6];
        var second = new int[6];
        var same = 0;
        for (long gn = 1; gn <= Rounds; gn++)
        {
            var reels = BauCuaLocThuSlotReels.Of(gn);
            first[reels.First]++;
            second[reels.Second]++;
            same += reels.First == reels.Second ? 1 : 0;
        }

        // Each animal 10,000 times expected a reel, and the two equal as often: ±500 is over five standard deviations (~91).
        Assert.All(first, count => Assert.InRange(count, 9_500, 10_500));
        Assert.All(second, count => Assert.InRange(count, 9_500, 10_500));
        Assert.InRange(same, 9_500, 10_500);
    }
}

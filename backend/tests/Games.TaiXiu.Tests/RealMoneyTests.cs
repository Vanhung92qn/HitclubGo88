using Games.TaiXiu;
using Games.TaiXiu.Md5;

namespace Games.TaiXiu.Tests;

/// <summary>
/// <see cref="RealMoney.HouseKeeps"/> beside <see cref="RoundRules.Resolve"/>, which the settlement pays by: over random rounds of real
/// players and others, on both sides, what it says the house keeps is what the settlement leaves of the real players' stakes, to the coin.
/// </summary>
public sealed class RealMoneyTests
{
    [Fact]
    public void What_the_house_keeps_is_what_the_settlement_leaves_of_the_real_stakes()
    {
        var random = new Random(970);
        var balanced = 0;
        for (var round = 0; round < 2_000; round++)
        {
            // Players 1 to 4 are real; each player stays on one side.
            var bets = Enumerable.Range(1, random.Next(1, 40))
                .Select(id => (Id: id, Player: (long)random.Next(1, 13)))
                .Select(b => new PlacedBet(b.Id, b.Player, b.Player % 2 == 0 ? Side.Tai : Side.Xiu, random.Next(1, 60_000)))
                .ToList();
            var tai = bets.Where(b => b.Side == Side.Tai).Sum(b => b.Amount);
            var xiu = bets.Where(b => b.Side == Side.Xiu).Sum(b => b.Amount);
            var standing = bets.Where(b => b.PlayerId <= 4)
                .Select(b => new StandingBet(b.PlayerId, b.Side, b.Amount, bets.Where(o => o.Side == b.Side && o.BetId > b.BetId).Sum(o => o.Amount)))
                .ToList();

            var kept = RealMoney.HouseKeeps(tai, xiu, standing, rakeBasisPoints: 200);

            Assert.Equal((Left(new Dice(6, 6, 5)), Left(new Dice(1, 2, 3))), kept);
            balanced += standing.Any(s => s.Later < Math.Abs(tai - xiu)) ? 1 : 0;

            long Left(Dice dice) => RoundRules.Resolve(bets, dice, 200).Players.Where(p => p.PlayerId <= 4).Sum(p => p.Stake - p.Returned);
        }

        // Seen: balancing reached a real player's bets in many of them.
        Assert.True(balanced > 500, $"{balanced}");
    }

    [Fact]
    public void What_the_house_keeps_of_an_md5_round_is_what_its_settlement_leaves_of_the_real_stakes()
    {
        var random = new Random(971);
        for (var round = 0; round < 500; round++)
        {
            var bets = Enumerable.Range(1, random.Next(1, 40))
                .Select(id => new PlacedBet(id, random.Next(1, 13), random.Next(2) == 0 ? Side.Tai : Side.Xiu, random.Next(1, 60_000)))
                .ToList();
            var standing = bets.Where(b => b.PlayerId <= 4).Select(b => new StandingBet(b.PlayerId, b.Side, b.Amount, 0)).ToList();

            Assert.Equal((Left(new Dice(6, 6, 5)), Left(new Dice(1, 2, 3))), RealMoney.HouseKeepsWhole(standing));

            long Left(Dice dice) => Md5Settlement.Resolve(bets, dice).Players.Where(p => p.PlayerId <= 4).Sum(p => -p.Net);
        }
    }
}

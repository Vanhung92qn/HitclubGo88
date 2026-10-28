namespace Games.RongHo.Tests;

/// <summary>Who wins a coup and how the client is told: ace lowest, king highest, suits never decide; <c>gr</c> 1/2/3; the
/// bet history's winning gates (docs/HOP-DONG-RONG-HO.md §3.3, §5.5, §5.8).</summary>
public sealed class CoupTests
{
    [Theory]
    [InlineData("ks", "qh", Winner.Dragon, 1)]
    [InlineData("2d", "as", Winner.Dragon, 1)]
    [InlineData("as", "2s", Winner.Tiger, 2)]
    [InlineData("tc", "jc", Winner.Tiger, 2)]
    [InlineData("5s", "5h", Winner.Tie, 3)]
    [InlineData("ad", "ad", Winner.Tie, 3)]
    public void The_higher_rank_wins_ace_lowest_and_equal_ranks_tie(string dragon, string tiger, Winner winner, int code)
    {
        var coup = new Coup(Card.FromWire(dragon), Card.FromWire(tiger));
        Assert.Equal(winner, coup.Winner);
        Assert.Equal(code, coup.ResultCode);
    }

    [Theory]
    [InlineData("ks", "2h", "1,4")]
    [InlineData("kc", "2h", "1,4")]
    [InlineData("kd", "2s", "1,6")]
    [InlineData("kh", "2s", "1,6")]
    [InlineData("2h", "ks", "2,5")]
    [InlineData("2s", "kh", "2,7")]
    [InlineData("9s", "9d", "3")]
    public void The_winning_gates_are_the_side_and_the_side_colour_or_the_tie_alone(string dragon, string tiger, string gates)
    {
        var coup = new Coup(Card.FromWire(dragon), Card.FromWire(tiger));
        Assert.Equal(gates, string.Join(',', Gates.Winning(coup)));
    }

    [Fact]
    public void Every_coup_wins_one_side_gate_and_its_colour_or_only_the_tie()
    {
        foreach (var (coup, _) in Deals.AllWeighted())
        {
            var winning = Gates.Winning(coup);
            if (coup.Winner == Winner.Tie)
            {
                Assert.Equal([(int)Gate.Tie], winning);
            }
            else
            {
                Assert.Equal(2, winning.Count);
                Assert.Equal(coup.ResultCode, winning[0]);
                Assert.InRange(winning[1], 4, 7);
            }
        }
    }

    [Fact]
    public void Gate_ids_are_the_clients_eids()
    {
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], Gates.All.Select(gate => (int)gate));
        Assert.False(Gates.IsValid(0));
        Assert.False(Gates.IsValid(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gates.Of(0));
    }
}

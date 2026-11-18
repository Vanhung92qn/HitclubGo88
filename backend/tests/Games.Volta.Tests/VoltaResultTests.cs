namespace Games.Volta.Tests;

/// <summary>
/// The stored result (docs/HOP-DONG-VOLTA.md §13.3): <c>home\taway\thomeGoals\tawayGoals</c>, one golden goal. Every shape that is not one
/// is read as nothing, with what is wrong with it — the round is refunded, never paid on a guess.
/// </summary>
public sealed class VoltaResultTests
{
    [Theory]
    [InlineData("Napoli\tTottenham\t1\t0", VoltaGate.Home)]
    [InlineData("Napoli\tTottenham\t0\t1", VoltaGate.Away)]
    [InlineData("AC Milan\tReal Madrid\t01\t00", VoltaGate.Home)]
    public void A_golden_goal_is_read_with_its_teams_and_its_winner(string raw, VoltaGate winner)
    {
        var result = VoltaResult.Read(raw, out var problem);

        Assert.NotNull(result);
        Assert.Equal(VoltaResultProblem.None, problem);
        Assert.Equal(winner, result.Winner);
        Assert.Equal(raw.Split('\t')[0], result.Home);
        Assert.Equal(raw.Split('\t')[1], result.Away);
    }

    [Theory]
    [InlineData(null, VoltaResultProblem.Empty)]
    [InlineData("", VoltaResultProblem.Empty)]
    [InlineData("Napoli\tTottenham\t1", VoltaResultProblem.NotFourParts)]
    [InlineData("Napoli\tTottenham\t1\t0\t0", VoltaResultProblem.NotFourParts)]
    [InlineData("Napoli Tottenham 1 0", VoltaResultProblem.NotFourParts)]
    [InlineData("\tTottenham\t1\t0", VoltaResultProblem.NoHomeName)]
    [InlineData("   \tTottenham\t1\t0", VoltaResultProblem.NoHomeName)]
    [InlineData("Napoli\t\t1\t0", VoltaResultProblem.NoAwayName)]
    [InlineData("Napoli\t \t0\t1", VoltaResultProblem.NoAwayName)]
    [InlineData("Napoli\tTottenham\tone\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t-1\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t+1\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t 1\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t1.0\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t100\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t99999999999\t0", VoltaResultProblem.NotAScore)]
    [InlineData("Napoli\tTottenham\t0\t0", VoltaResultProblem.Level)]
    [InlineData("Napoli\tTottenham\t1\t1", VoltaResultProblem.Level)]
    [InlineData("Napoli\tTottenham\t2\t1", VoltaResultProblem.NotGoldenGoal)]
    [InlineData("Napoli\tTottenham\t0\t2", VoltaResultProblem.NotGoldenGoal)]
    [InlineData("Napoli\tTottenham\t2\t0", VoltaResultProblem.NotGoldenGoal)]
    public void Anything_but_one_golden_goal_is_no_result_and_says_why(string? raw, VoltaResultProblem expected)
    {
        Assert.Null(VoltaResult.Read(raw, out var problem));
        Assert.Equal(expected, problem);
        Assert.Null(VoltaResult.TryRead(raw));
    }

    [Theory]
    [InlineData(VoltaGate.Home, "Napoli\tTottenham\t1\t0", "1:0", "Napoli 1-0 Tottenham")]
    [InlineData(VoltaGate.Away, "Napoli\tTottenham\t0\t1", "0:1", "Napoli 0-1 Tottenham")]
    public void What_the_feed_writes_reads_back_the_same(VoltaGate winner, string raw, string score, string words)
    {
        var result = VoltaResult.Of("Napoli", "Tottenham", winner);

        Assert.Equal(raw, result.Raw);
        Assert.Equal(score, result.Score);
        Assert.Equal(words, result.Words);
        Assert.Equal(result, VoltaResult.TryRead(result.Raw));
    }

    [Theory]
    [InlineData("", "Tottenham")]
    [InlineData("Napoli", " ")]
    [InlineData("Na\tpoli", "Tottenham")]
    public void A_name_that_would_not_read_back_is_never_written(string home, string away) =>
        Assert.Throws<ArgumentException>(() => VoltaResult.Of(home, away, VoltaGate.Home));
}

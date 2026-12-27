namespace Games.LongTu.Tests;

/// <summary>
/// What the game gives back over many rounds (docs/cong/go88/HOP-DONG-LONG-TU.md §2) — the measurement the ticket asks for. It is not a
/// money simulation: a quote of ×100 lands so rarely that sampling the payouts would only measure the sampler. Every cell's return is
/// worked out EXACTLY from the counts it was priced on, so the only thing sampled is which boards come up.
/// <para>
/// The <c>decimal</c>s here are statistics, not money: no balance or stake is ever held in one (CLAUDE.md rule 8).
/// </para>
/// </summary>
public sealed class ReturnTests
{
    private const int Rounds = 1_200;

    /// <summary>What one coin on <paramref name="side"/> comes back as, on average, at <paramref name="quote"/>: wins pay, draws refund.</summary>
    private static decimal Returned(Chances chances, BetSide side, int quote) =>
        ((chances.WinsOf(side) * (decimal)quote / 100m) + chances.Draws) / chances.All;

    [Fact]
    public void Every_open_cell_is_quoted_at_the_most_a_hundredth_can_give_without_passing_97_percent()
    {
        // Integers only: a cell's quote q is right when wins × q + draws × 100 ≤ 97 × ways AND one hundredth more would pass it. That is
        // the whole pricing rule, and it is what an auditor (and the reconciliation) re-derives.
        var source = new SeededSource(31);
        var checkedCells = 0;
        var closedCells = 0;

        for (var round = 0; round < Rounds; round++)
        {
            var deal = Deal.Draw(source);
            for (var turn = 0; turn < RoundRules.Turns; turn++)
            {
                var (blue, red) = deal.Shown(turn);
                var chances = Odds.ChancesAfter(blue, red);
                var quotes = Odds.Quote(chances);
                var ceiling = (Odds.RtpPercent * chances.All) - (100 * chances.Draws);

                foreach (var side in new[] { BetSide.Blue, BetSide.Red })
                {
                    var wins = chances.WinsOf(side);
                    var quote = quotes.Of(side);
                    if (quote == Odds.Closed)
                    {
                        closedCells++;

                        // Shut for one of the three named reasons, never for any other.
                        Assert.True(
                            wins == 0
                            || ceiling < (Odds.LeastHundredths + 1) * wins
                            || ceiling >= (Odds.MaxHundredths + 1) * wins,
                            $"cell shut with no reason: wins {wins}, ways {chances.All}, draws {chances.Draws}");
                        continue;
                    }

                    checkedCells++;
                    Assert.InRange(quote, Odds.LeastHundredths + 1, Odds.MaxHundredths);
                    Assert.True((wins * quote) + (100 * chances.Draws) <= Odds.RtpPercent * chances.All, $"quote {quote} pays over 97 %");
                    Assert.True(
                        (wins * (quote + 1L)) + (100 * chances.Draws) > Odds.RtpPercent * chances.All,
                        $"quote {quote} is a hundredth short of what 97 % allows");

                    // And the same thing said as a return: at most 97 %, and short of it by less than one hundredth of the stake.
                    var returned = Returned(chances, side, quote);
                    Assert.InRange(returned, 0.96m, 0.97m);
                }
            }
        }

        // The measurement saw real boards, open and shut ones both — a check that passes on an empty sweep proves nothing.
        Assert.True(checkedCells > Rounds * 3, $"only {checkedCells} open cells in {Rounds} rounds");
        Assert.True(closedCells > 0, "no cell was ever shut: the sample never reached a settled board");
    }

    [Fact]
    public void Betting_every_open_cell_of_every_round_comes_back_at_just_under_97_percent()
    {
        var source = new SeededSource(7);
        var staked = 0m;
        var back = 0m;
        var least = 1m;

        for (var round = 0; round < Rounds; round++)
        {
            var deal = Deal.Draw(source);
            for (var turn = 0; turn < RoundRules.Turns; turn++)
            {
                var (blue, red) = deal.Shown(turn);
                var chances = Odds.ChancesAfter(blue, red);
                var quotes = Odds.Quote(chances);
                foreach (var side in new[] { BetSide.Blue, BetSide.Red })
                {
                    if (!quotes.Takes(side))
                    {
                        continue;
                    }

                    var returned = Returned(chances, side, quotes.Of(side));
                    staked += 1m;
                    back += returned;
                    least = Math.Min(least, returned);
                }
            }
        }

        var rtp = back / staked;

        // Measured 96.77 % over 4,000 rounds apart from this (python -B -I), worst single cell 96.08 %. The gap to 97 % is the rounding
        // down, nothing else: no strategy — a side, both sides, one turn or three — can reach 97 %, let alone pass it.
        Assert.InRange(rtp, 0.965m, 0.97m);
        Assert.InRange(least, 0.96m, 0.97m);
    }

    [Fact]
    public void A_draw_gives_every_stake_back_and_a_win_pays_only_its_own_side()
    {
        var source = new SeededSource(13);
        var draws = 0;
        var decided = 0;

        for (var round = 0; round < 400; round++)
        {
            var deal = Deal.Draw(source);
            var quotes = Odds.ForRound(deal);
            var bets = new List<PlacedBet>();
            for (var turn = 0; turn < RoundRules.Turns; turn++)
            {
                foreach (var side in new[] { BetSide.Blue, BetSide.Red })
                {
                    if (quotes[turn].Takes(side))
                    {
                        bets.Add(new PlacedBet(1, turn, side, BetAdmission.LeastStake, quotes[turn].Of(side)));
                    }
                }
            }

            var settled = RoundRules.Settle(deal.Outcome, bets);

            Assert.Equal(bets.Sum(bet => bet.Amount), settled.Staked);
            Assert.Equal(settled.Staked - settled.Paid, settled.HouseNet);
            if (deal.Outcome == RoundOutcome.Draw)
            {
                draws++;
                Assert.Equal(settled.Staked, settled.Paid);
                Assert.Equal(0, settled.HouseNet);
            }
            else
            {
                decided++;
                var winning = deal.Outcome == RoundOutcome.Blue ? BetSide.Blue : BetSide.Red;
                var expected = bets
                    .Where(bet => bet.Side == winning)
                    .Sum(bet => bet.Amount * quotes[bet.Turn].Of(bet.Side) / 100);
                Assert.Equal(expected, settled.Paid);
            }
        }

        Assert.True(draws > 0, "no round drew: the refund path was never walked");
        Assert.True(decided > 0, "no round was decided");
    }
}

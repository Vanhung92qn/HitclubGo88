namespace Games.Sicbo.Tests;

/// <summary>
/// The admin's levers at a close (docs/THIET-KE-SICBO-ADMIN.md §3.2): what a set result may be, the order the levers run in,
/// auto-lose against a brute force written apart from it, and the preview against settling every bet one by one.
/// </summary>
public sealed class LeversTests
{
    private static readonly Dice TwoThreeFive = new(2, 3, 5);
    private static readonly Dice SixSixFive = new(6, 6, 5);

    [Fact]
    public void A_set_result_takes_a_bonus_only_on_a_gate_its_dice_win_of_a_kind_a_bonus_falls_on()
    {
        // 6-6-5 wins Đôi 6 (gate 10), the combination 5-6 (gate 32) and the total 17 (gate 52).
        Assert.Equal(new RoundBonus(10, 88), ResultOrder.Of(SixSixFive, new RoundBonus(10, 88)).Bonus);
        Assert.Equal(new RoundBonus(32, 2), ResultOrder.Of(SixSixFive, new RoundBonus(32, 2)).Bonus);
        Assert.Equal(new RoundBonus(52, 5), ResultOrder.Of(SixSixFive, new RoundBonus(52, 5)).Bonus);
        Assert.Null(ResultOrder.Of(SixSixFive, null).Bonus);

        // A gate the dice lose: Đôi 5, the total 16, the combination 1-2.
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(9, 2)));
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(51, 2)));
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(18, 2)));

        // A gate the dice win, of a kind no bonus falls on: Tài (3), Lẻ (2), one face 6 (38), any triple on 1-1-1 (11).
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(3, 2)));
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(2, 2)));
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(SixSixFive, new RoundBonus(38, 2)));
        Assert.Throws<ArgumentException>(() => ResultOrder.Of(new Dice(1, 1, 1), new RoundBonus(11, 2)));
    }

    [Fact]
    public void A_set_result_lays_its_dice_and_bonus_and_is_steered_only_when_they_differ_from_the_draw()
    {
        var bets = new[] { new PlacedBet(1, 7, 3, 1_000) };
        var random = new BonusTests.ScriptedSource();

        var laid = CloseLevers.Decide(TwoThreeFive, null, ResultOrder.Of(SixSixFive, new RoundBonus(10, 88)), 100, bets, random);
        Assert.Equal(new CloseDecision(Lever.SetResult, SixSixFive, new RoundBonus(10, 88), Steered: true), laid);

        // The very result drawn: nothing to steer, the MD5 still opens.
        Assert.Equal(
            new CloseDecision(Lever.SetResult, TwoThreeFive, null, Steered: false),
            CloseLevers.Decide(TwoThreeFive, null, ResultOrder.Of(TwoThreeFive, null), 100, bets, random));

        // The drawn dice with another bonus — or none — is steered.
        Assert.True(CloseLevers.Decide(SixSixFive, new RoundBonus(10, 2), ResultOrder.Of(SixSixFive, null), 0, bets, random)!.Steered);
        Assert.True(CloseLevers.Decide(SixSixFive, null, ResultOrder.Of(SixSixFive, new RoundBonus(32, 5)), 0, bets, random)!.Steered);

        // The set result wins over a dial at 100 %, and no roll of the dial is drawn for it.
        Assert.Equal(0, random.Remaining);
    }

    [Fact]
    public void Auto_lose_runs_only_with_bets_and_when_its_dial_strikes()
    {
        var bets = new[] { new PlacedBet(1, 7, 3, 1_000) };

        Assert.Null(CloseLevers.Decide(TwoThreeFive, null, null, 100, [], new BonusTests.ScriptedSource()));
        Assert.Null(CloseLevers.Decide(TwoThreeFive, null, null, 0, bets, new BonusTests.ScriptedSource(0)));
        Assert.Null(CloseLevers.Decide(TwoThreeFive, null, null, 30, bets, new BonusTests.ScriptedSource(30)));
        Assert.NotNull(CloseLevers.Decide(TwoThreeFive, null, null, 30, bets, new BonusTests.ScriptedSource(29, 0)));
        Assert.False(AutoLose.Strikes(0, 0));
        Assert.True(AutoLose.Strikes(100, 99));
        Assert.True(AutoLose.Strikes(130, 99));
    }

    [Fact]
    public void A_struck_dial_keeps_a_drawn_result_that_keeps_the_most_bonus_and_all()
    {
        // Everything on Tài: any roll that is not Tài keeps the whole stake.
        var onTai = new[] { new PlacedBet(1, 7, 3, 10_000) };
        Assert.Equal(10_000, AutoLose.MostKept(Preview.StakesByGate(onTai)));
        Assert.Equal(
            new CloseDecision(Lever.AutoLose, TwoThreeFive, null, Steered: false),
            CloseLevers.Decide(TwoThreeFive, null, null, 100, onTai, new BonusTests.ScriptedSource(0)));

        // 1-1-2 is Xỉu, its bonus on Đôi 1 (gate 5) pays nobody: it stands with the bonus, and the MD5 opens.
        var oneOneTwo = new Dice(1, 1, 2);
        Assert.Equal(
            new CloseDecision(Lever.AutoLose, oneOneTwo, new RoundBonus(5, 88), Steered: false),
            CloseLevers.Decide(oneOneTwo, new RoundBonus(5, 88), null, 100, onTai, new BonusTests.ScriptedSource(0)));
    }

    [Fact]
    public void A_struck_dial_drops_only_the_bonus_when_the_drawn_dice_keep_the_most_without_it()
    {
        // One coin on every total (gates 39..52, total t on gate 35 + t) and one on any triple (gate 11, ×31): every roll pays
        // something — 1-1-1 and 6-6-6 (3 and 18: no total gate) the triple — and a roll of 9 to 12 that is no triple the least
        // (7). So the house keeps at most 15 − 7 = 8.
        var onEveryTotal = Enumerable.Range(39, 14).Select(gate => new PlacedBet(gate, 7, gate, 1)).Append(new PlacedBet(60, 7, 11, 1)).ToArray();
        var stakes = Preview.StakesByGate(onEveryTotal);
        Assert.Equal(8, AutoLose.MostKept(stakes));

        // 3-3-4 (10) drawn with the bonus ×2 on its total: the house would keep 15 − 14 = 1. Its dice alone keep 8: they stand,
        // the bonus goes (steered: the bonus differs; the MD5 commits to the dice, which still open it).
        var threeThreeFour = new Dice(3, 3, 4);
        Assert.Equal(1, Preview.HouseNetOf(stakes, threeThreeFour, new RoundBonus(45, 2)));
        Assert.Equal(
            new CloseDecision(Lever.AutoLose, threeThreeFour, null, Steered: true),
            CloseLevers.Decide(threeThreeFour, new RoundBonus(45, 2), null, 100, onEveryTotal, new BonusTests.ScriptedSource(0)));

        // The same dice with the bonus on Đôi 3 (gate 7), which nobody bet: kept as drawn.
        Assert.Equal(
            new CloseDecision(Lever.AutoLose, threeThreeFour, new RoundBonus(7, 88), Steered: false),
            CloseLevers.Decide(threeThreeFour, new RoundBonus(7, 88), null, 100, onEveryTotal, new BonusTests.ScriptedSource(0)));
    }

    [Fact]
    public void A_struck_dial_lays_the_worst_roll_without_a_bonus_when_the_drawn_dice_do_not_keep_the_most()
    {
        // Tài 10,000 and Đôi 1 10: a Xỉu roll without two 1s keeps 10,010; 1-1-2 pays Đôi 1 110 and keeps 9,900.
        var bets = new[] { new PlacedBet(1, 7, 3, 10_000), new PlacedBet(2, 7, 5, 10) };
        var stakes = Preview.StakesByGate(bets);
        Assert.Equal(10_010, AutoLose.MostKept(stakes));
        Assert.Equal(9_900, Preview.HouseNetOf(stakes, new Dice(1, 1, 2), null));

        var laid = CloseLevers.Decide(new Dice(1, 1, 2), new RoundBonus(5, 88), null, 100, bets, new BonusTests.ScriptedSource(0, 0));
        Assert.NotNull(laid);
        Assert.Equal(Lever.AutoLose, laid.Lever);
        Assert.Null(laid.Bonus);
        Assert.True(laid.Steered);
        Assert.Equal(10_010, Preview.HouseNetOf(stakes, laid.Dice, null));

        // A drawn Tài roll, no bonus: laid elsewhere too.
        Assert.True(CloseLevers.Decide(SixSixFive, null, null, 100, bets, new BonusTests.ScriptedSource(0, 0))!.Steered);
    }

    [Fact]
    public void Auto_lose_keeps_what_a_brute_force_over_every_roll_and_every_bet_keeps_and_draws_among_all_its_ties()
    {
        var random = new Random(407);
        for (var round = 0; round < 10_000; round++)
        {
            var bets = new List<PlacedBet>();
            var count = random.Next(1, 12);
            for (var i = 0; i < count; i++)
            {
                bets.Add(new PlacedBet(i + 1, random.Next(1, 4), random.Next(1, Gates.Count + 1), random.Next(1, 6) * 1_000L));
            }

            // The brute force: every ordered roll, every bet settled one by one with the paytable.
            var best = long.MinValue;
            var ties = new List<Dice>();
            for (var a = 1; a <= 6; a++)
            {
                for (var b = 1; b <= 6; b++)
                {
                    for (var c = 1; c <= 6; c++)
                    {
                        var dice = new Dice(a, b, c);
                        var net = bets.Sum(bet => bet.Amount - (bet.Amount * Paytable.ReturnMultiple(Gates.Of(bet.GateId), dice)));
                        if (net > best)
                        {
                            (best, ties) = (net, [dice]);
                        }
                        else if (net == best)
                        {
                            ties.Add(dice);
                        }
                    }
                }
            }

            var stakes = Preview.StakesByGate(bets);
            Assert.Equal(best, AutoLose.MostKept(stakes));
            var pick = random.Next(ties.Count);
            Assert.Equal(ties[pick], AutoLose.Worst(stakes, new BonusTests.ScriptedSource(pick)));
        }
    }

    [Fact]
    public void The_preview_of_a_result_is_the_settlement_of_every_bet_one_by_one()
    {
        var random = new Random(4070);
        for (var round = 0; round < 10_000; round++)
        {
            var bets = new List<PlacedBet>();
            var count = random.Next(0, 20);
            for (var i = 0; i < count; i++)
            {
                bets.Add(new PlacedBet(i + 1, random.Next(1, 5), random.Next(1, Gates.Count + 1), random.Next(1, 1_000_000)));
            }

            var dice = new Dice(random.Next(1, 7), random.Next(1, 7), random.Next(1, 7));
            var eligible = Gates.Winning(dice).Where(id => BonusOdds.Approved.IsEligible(Gates.Of(id).Kind)).ToList();
            RoundBonus? bonus = eligible.Count > 0 && random.Next(2) == 0
                ? new RoundBonus(eligible[random.Next(eligible.Count)], BonusMultipliers.All[random.Next(4)])
                : null;

            var settled = RoundRules.Settle(bets, dice, bonus);
            var previewed = Preview.Of(Preview.StakesByGate(bets), dice, bonus);
            Assert.Equal(settled.TotalStake, previewed.TotalStake);
            Assert.Equal(settled.TotalReturned, previewed.TotalReturned);
            Assert.Equal(settled.HouseNet, previewed.HouseNet);
        }
    }

    [Fact]
    public void The_rolls_are_the_216_ordered_ones_once_each()
    {
        Assert.Equal(216, Preview.AllRolls.Count);
        Assert.Equal(216, Preview.AllRolls.Distinct().Count());
        Assert.Equal(new Dice(1, 1, 1), Preview.AllRolls[0]);
        Assert.Equal(new Dice(6, 6, 6), Preview.AllRolls[^1]);
    }
}

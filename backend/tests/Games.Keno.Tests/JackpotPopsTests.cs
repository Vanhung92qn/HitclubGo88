namespace Games.Keno.Tests;

public sealed class JackpotPopsTests
{
    private static PlacedTicket Ticket(long id, long player, params int[] numbers) => new(id, player, (int)id, numbers, 10_000);

    [Fact]
    public void A_pop_holds_its_target_in_full_and_its_winners_are_every_ticket_of_the_tier_the_balls_hold()
    {
        var six = Ticket(1, 7, 1, 2, 3, 4, 5, 6);
        var other = Ticket(2, 8, 30, 31, 32, 33, 34, 35);
        for (var seed = 0; seed < 200; seed++)
        {
            var plan = JackpotPops.Plan(JackpotTier.Six, [six, other], [], new SeededSource(seed))!;
            Assert.Equal(JackpotTier.Six, plan.Tier);
            Assert.Equal(10, plan.Balls.Order.Distinct().Count());
            Assert.All(plan.Target, number => Assert.True(plan.Balls.Contains(number)));
            var winners = JackpotPops.Winners(JackpotTier.Six, plan.Balls, [six, other]);
            Assert.Contains(winners, ticket => ticket.Numbers.SequenceEqual(plan.Target));
            Assert.All(winners, ticket => Assert.All(ticket.Numbers, number => Assert.True(plan.Balls.Contains(number))));
        }
    }

    [Fact]
    public void A_players_ticket_is_the_target_before_the_crowds_and_the_crowds_when_no_player_holds_one()
    {
        var player = Ticket(1, 7, 1, 2, 3, 4, 5, 6, 7, 8);
        var crowd = Ticket(2, 0, 21, 22, 23, 24, 25, 26, 27, 28);
        for (var seed = 0; seed < 50; seed++)
        {
            Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], JackpotPops.Plan(JackpotTier.Eight, [player], [crowd], new SeededSource(seed))!.Target);
            Assert.Equal([21, 22, 23, 24, 25, 26, 27, 28], JackpotPops.Plan(JackpotTier.Eight, [], [crowd], new SeededSource(seed))!.Target);
        }

        // A player's ticket of the OTHER tier is no target of this one.
        Assert.Equal([21, 22, 23, 24, 25, 26, 27, 28], JackpotPops.Plan(JackpotTier.Eight, [Ticket(3, 7, 1, 2, 3, 4, 5, 6)], [crowd], new SeededSource(1))!.Target);
    }

    [Fact]
    public void No_ticket_of_the_tier_is_no_pop()
    {
        Assert.Null(JackpotPops.Plan(JackpotTier.Six, [Ticket(1, 7, 1, 2, 3, 4, 5, 6, 7, 8), Ticket(2, 7, 1, 2, 3)], [Ticket(3, 0, 1, 2, 3, 4, 5, 6, 7, 8)], new SeededSource(1)));
    }

    [Fact]
    public void A_pop_never_holds_a_players_ticket_of_the_other_tier_in_full_and_passes_over_a_target_that_must()
    {
        // The eight-number ticket holds a player's six-number ticket: every draw around it would hold that ticket in full. The crowd's is laid instead.
        var eight = Ticket(1, 7, 1, 2, 3, 4, 5, 6, 7, 8);
        var inside = Ticket(2, 9, 1, 2, 3, 4, 5, 6);
        var crowd = Ticket(3, 0, 11, 12, 13, 14, 15, 16, 17, 18);
        for (var seed = 0; seed < 50; seed++)
        {
            var plan = JackpotPops.Plan(JackpotTier.Eight, [eight, inside], [crowd], new SeededSource(seed))!;
            Assert.Equal([11, 12, 13, 14, 15, 16, 17, 18], plan.Target);
            Assert.Empty(Jackpots.Hit(plan.Balls, [inside]));
        }

        // Nothing else to lay: no pop.
        Assert.Null(JackpotPops.Plan(JackpotTier.Eight, [eight, inside], [], new SeededSource(1)));

        // A player's eight-number tickets each holding the six-number target and two more balls — the thirty-four others in seventeen pairs: about
        // one fair draw of the four in six takes a whole pair (1 − C(17,4)·2⁴ / C(34,4) ≈ 18 %). The four balls drawn never do.
        var six = Ticket(4, 7, 1, 2, 3, 4, 5, 6);
        PlacedTicket[] near = [.. Enumerable.Range(0, 17).Select(pair => Ticket(10 + pair, 9, [1, 2, 3, 4, 5, 6, 7 + (2 * pair), 8 + (2 * pair)]))];
        for (var seed = 0; seed < 300; seed++)
        {
            var plan = JackpotPops.Plan(JackpotTier.Six, [six, .. near], [], new SeededSource(seed))!;
            Assert.Empty(Jackpots.Hit(plan.Balls, near));
            Assert.Single(Jackpots.Hit(plan.Balls, [six]));
        }
    }

    [Fact]
    public void The_rest_of_the_ten_is_drawn_fairly_and_the_target_falls_anywhere_in_the_order()
    {
        // 6,000 pops of the same six numbers: each of the 34 other balls is drawn ~6000 × 4 / 34 ≈ 706 times; the first ball to fall is a target ball
        // ~6/10 of the time.
        var six = Ticket(1, 7, 3, 9, 17, 22, 31, 40);
        var source = new SeededSource(415);
        var counts = new int[41];
        var targetFirst = 0;
        const int Pops = 6_000;
        for (var k = 0; k < Pops; k++)
        {
            var plan = JackpotPops.Plan(JackpotTier.Six, [six], [], source)!;
            foreach (var ball in plan.Balls.Order.Where(ball => !six.Numbers.Contains(ball)))
            {
                counts[ball]++;
            }

            targetFirst += six.Numbers.Contains(plan.Balls.Order[0]) ? 1 : 0;
        }

        var expected = Pops * 4.0 / 34;
        var chiSquare = Enumerable.Range(1, 40).Where(ball => !six.Numbers.Contains(ball)).Sum(ball => Math.Pow(counts[ball] - expected, 2) / expected);
        // 33 degrees of freedom: 63.9 is the 0.1 % tail.
        Assert.InRange(chiSquare, 0, 63.9);
        Assert.Equal(34, Enumerable.Range(1, 40).Count(ball => counts[ball] > 0));
        Assert.InRange(targetFirst / (double)Pops, 0.55, 0.65);
    }
}

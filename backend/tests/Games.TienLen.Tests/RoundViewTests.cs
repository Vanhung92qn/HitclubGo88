using System.Reflection;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// What ONE seat may see of a round (docs/THIET-KE-P6.md §5.4): its own cards, how many the others hold, who has passed,
/// what is on the table and whose turn it is. Every frame that carries a hand is built from this value and from nothing
/// wider (check V2), and a bot's brain will be handed the same value and nothing else (CLAUDE.md rule 17) — so what the
/// type CAN hold is checked here as much as what it holds.
/// </summary>
public sealed class RoundViewTests
{
    [Fact]
    public void A_seat_sees_its_own_cards_and_of_every_other_seat_a_count_and_a_pass()
    {
        // Seat 0 leads a pair of fives, seat 2 beats it, seat 3 passes: seat 0 is to act on the pair of sevens.
        var state = Started(DealWith(firstSeat: 0, (0, "5s 5c 9d"), (2, "7s 7c"), (3, "3s 4s")))
            .After((0, "5s 5c"), (2, "7c 7s"), (3, Pass));

        var view = Round.ViewOf(state, seat: 2);

        Assert.Equal(2, view.Seat);
        Assert.Equal(state.HandOf(2), view.Hand);
        Assert.Equal(11, view.Hand.Count);
        Assert.False(view.HasPassed);
        Assert.Equal([new OtherSeat(0, CardsLeft: 11, HasPassed: false), new OtherSeat(3, CardsLeft: 13, HasPassed: true)], view.Others);
        Assert.Equal(Combo("7s 7c"), view.OnTable);
        Assert.Equal(0, view.TurnSeat);

        // The seat that passed sees its own pass, and the same table.
        var passed = Round.ViewOf(state, seat: 3);
        Assert.True(passed.HasPassed);
        Assert.Equal(state.HandOf(3), passed.Hand);
        Assert.Equal([new OtherSeat(0, 11, false), new OtherSeat(2, 11, false)], passed.Others);
        Assert.Equal(view.OnTable, passed.OnTable);
        Assert.Equal(view.TurnSeat, passed.TurnSeat);
    }

    [Fact]
    public void A_new_trick_shows_an_empty_table_and_no_pass_and_a_finished_round_nobody_to_act()
    {
        var state = Started(DealOf(firstSeat: 1, "3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As 2h", "3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2s"));

        // Seat 1 leads, seat 0 passes: the trick is over and seat 1 leads again.
        var led = state.After((1, "3c"), (0, Pass));
        var view = Round.ViewOf(led, seat: 0);
        Assert.Null(view.OnTable);
        Assert.False(view.HasPassed);
        Assert.Equal(1, view.TurnSeat);
        Assert.Equal([new OtherSeat(1, CardsLeft: 12, HasPassed: false)], view.Others);

        // Seat 1 goes out with the rest: the round is over.
        var over = led.After((1, "4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac"), (0, Pass), (1, "2s"));
        Assert.True(over.IsFinished);
        var last = Round.ViewOf(over, seat: 0);
        Assert.Null(last.TurnSeat);
        Assert.Equal(13, last.Hand.Count);
        Assert.Equal([new OtherSeat(1, CardsLeft: 0, HasPassed: false)], last.Others);
    }

    [Fact]
    public void There_is_no_view_for_a_seat_that_was_not_dealt_in()
    {
        var state = Started(DealWith(firstSeat: 0, (0, "3s"), (3, "4s")));

        Assert.Throws<ArgumentException>(() => Round.ViewOf(state, seat: 1));
        Assert.Throws<ArgumentException>(() => Round.ViewOf(state, seat: -1));
        Assert.Throws<ArgumentNullException>(() => Round.ViewOf(null!, seat: 0));
    }

    /// <summary>
    /// The shape of the type is the guarantee: ONE hand, and of the other seats nothing that could hold a card. A member
    /// added here — the other hands "for convenience", the whole state — turns this red before any frame is built from it.
    /// </summary>
    [Fact]
    public void A_view_has_room_for_one_hand_and_only_the_rules_can_make_one()
    {
        var members = typeof(RoundView).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => $"{property.Name}: {Name(property.PropertyType)}")
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            ["Hand: CardSet", "HasPassed: Boolean", "OnTable: Combination", "Others: ImmutableArray<OtherSeat>", "Seat: Int32", "TurnSeat: Nullable<Int32>"],
            members);
        Assert.Empty(typeof(RoundView).GetFields(BindingFlags.Public | BindingFlags.Instance));

        // What is known of another seat: two numbers and a flag.
        Assert.Equal(
            ["CardsLeft: Int32", "HasPassed: Boolean", "Seat: Int32"],
            typeof(OtherSeat).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => $"{property.Name}: {Name(property.PropertyType)}").Order(StringComparer.Ordinal));

        // Nobody outside the rules builds a view: Round.ViewOf is the one way to it.
        Assert.Empty(typeof(RoundView).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(RoundView).IsSealed);
    }

    /// <summary>
    /// Random rounds, every state, every seat: the view is the seat's own row of the state and what the whole table knows
    /// - a count and a pass for every other seat, the table, the turn. With the shape of the type (above) that is all a
    /// view is: nothing in it can depend on a card its seat does not hold and that was not played.
    /// </summary>
    [Theory]
    [InlineData(2, 300)]
    [InlineData(3, 200)]
    [InlineData(4, 200)]
    public void At_every_move_of_a_random_round_a_view_is_what_its_seat_holds_and_what_everybody_knows(int players, int rounds)
    {
        var random = new Random(20261010 + players);
        var views = 0;
        var passes = 0;
        for (var round = 0; round < rounds; round++)
        {
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
            var state = Round.Start(Deal.Shuffle(seats, new SeededShuffleSource(random.Next())), TestRounds.NoInstantWins).State;
            var guard = 0;
            while (true)
            {
                foreach (var seat in seats)
                {
                    var view = Round.ViewOf(state, seat);
                    var own = state.Seats.Single(held => held.Seat == seat);
                    Assert.True(view.Seat == seat && view.Hand == own.Hand && view.HasPassed == own.HasPassed, $"round {round}, seat {seat}: its own row");
                    Assert.Equal(state.Seats.Where(held => held.Seat != seat).Select(held => new OtherSeat(held.Seat, held.Hand.Count, held.HasPassed)), view.Others);
                    Assert.True(Equals(view.OnTable, state.OnTable) && view.TurnSeat == state.TurnSeat, $"round {round}, seat {seat}: the table and the turn");
                    views++;
                    passes += view.Others.Count(other => other.HasPassed);
                }

                if (state.IsFinished)
                {
                    break;
                }

                Assert.True(++guard < 400, $"round {round} does not end");
                var result = Round.Apply(state, state.TurnSeat!.Value, RandomRounds.Choose(state, random, out _));
                Assert.True(result.Accepted);
                state = result.State;
            }
        }

        // (At a table of two a pass ends the trick at once: no state ever shows one.)
        Assert.True(views > rounds * players * 20 && (players == 2 ? passes == 0 : passes > rounds), $"{views} views, {passes} passes seen in them");
    }

    private static string Name(Type type) =>
        type.IsGenericType ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>" : type.Name;
}

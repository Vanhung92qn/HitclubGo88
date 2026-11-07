using System.Collections.Immutable;
using System.Reflection;
using Games.Poker.Aof;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests.Aof;

/// <summary>A bot's push/fold (docs/THIET-KE-POKER-AOF.md §10): what it may see, and that the chart plays as a person would.</summary>
public sealed class AofBrainTests
{
    private static readonly AofSkill[] Steady = [AofSkill.Baseline, AofSkill.Expert];

    // Heads-up, the button (the small blind) first to act; or four-handed, the seat after the big blind first.
    private static AofHand HeadsUp() => AofHand.Start(new AofSetup(new Dictionary<int, long> { [1] = 4_000, [2] = 4_000 }, 250, button: 1));

    private static AofHand FourHanded() =>
        AofHand.Start(new AofSetup(new Dictionary<int, long> { [1] = 4_000, [2] = 4_000, [3] = 4_000, [4] = 4_000 }, 250, button: 1));

    private static AofMove Move(AofHand hand, string hole, AofSkill skill, int seed = 1) =>
        AofBrain.Decide(AofBotView.Of(hand, hand.TurnSeat!.Value, Hole(hole)), skill, new SeededShuffleSource(seed));

    [Fact]
    public void The_view_holds_no_card_but_the_seats_own_two()
    {
        // Rule 17: whatever a bot decides on is built from this view — one hole (its own) and nothing else that can carry a card.
        var carriers = CardCarriers(typeof(AofBotView), []);

        Assert.Equal(["AofBotView.Mine"], carriers);
    }

    [Fact]
    public void The_view_is_only_for_the_seat_to_act()
    {
        var hand = HeadsUp();

        Assert.Throws<InvalidOperationException>(() => AofBotView.Of(hand, 2, Hole("A♠ A♥")));
        var view = AofBotView.Of(hand, 1, Hole("A♠ A♥"));
        Assert.Equal([2], view.ToActAfter);
        Assert.Equal(750, view.Pot);
        Assert.Equal(0, view.AllIns);
    }

    [Fact]
    public void Aces_go_all_in_and_call_at_every_steady_skill()
    {
        foreach (var skill in Steady)
        {
            var opened = HeadsUp();
            Assert.Equal(AofMove.AllIn, Move(opened, "A♠ A♥", skill));
            Assert.Equal(AofMove.AllIn, Move(opened.Act(1, AofMove.AllIn), "A♣ A♦", skill));
        }
    }

    [Fact]
    public void Seven_deuce_offsuit_never_calls_an_all_in()
    {
        foreach (var skill in Steady)
        {
            Assert.Equal(AofMove.Fold, Move(HeadsUp().Act(1, AofMove.AllIn), "7♣ 2♦", skill));
        }
    }

    [Fact]
    public void A_middling_hole_opens_heads_up_but_not_with_three_seats_behind()
    {
        // A hole in the top half of the holes, not in the top 30 % (king-nine offsuit: 0.535).
        var middling = Middling.FirstOrDefault(h => HoleStrength.Preflop(Hole(h)) is > 0.46 and < 0.71)
            ?? throw new InvalidOperationException(string.Join(", ", Middling.Select(h => $"{h} {HoleStrength.Preflop(Hole(h)):F3}")));
        Assert.Equal(AofMove.AllIn, Move(HeadsUp(), middling, AofSkill.Baseline));
        var first = FourHanded();
        Assert.Equal(3, AofBotView.Of(first, first.TurnSeat!.Value, Hole(middling)).ToActAfter.Length);
        Assert.Equal(AofMove.Fold, Move(first, middling, AofSkill.Baseline));
    }

    private static readonly string[] Middling = ["K♣ 9♦", "Q♣ 9♦", "A♣ 5♦", "K♣ 8♠", "J♣ 9♦", "Q♣ 8♣", "10♣ 9♦", "K♣ 6♣", "A♣ 2♦", "J♣ 8♦"];

    [Fact]
    public void Each_all_in_already_in_narrows_the_call()
    {
        var first = FourHanded();
        var one = first.Act(first.TurnSeat!.Value, AofMove.AllIn);
        var two = one.Act(one.TurnSeat!.Value, AofMove.AllIn);

        Assert.True(AofBrain.Share(View(one)) > AofBrain.Share(View(two)));
    }

    [Fact]
    public void The_novice_mostly_plays_its_aces_but_not_always_well()
    {
        var moves = Enumerable.Range(1, 400).Select(seed => Move(HeadsUp(), "A♠ A♥", AofSkill.Novice, seed)).ToList();
        var weak = Enumerable.Range(1, 400).Select(seed => Move(HeadsUp(), "8♣ 3♦", AofSkill.Novice, seed)).ToList();

        Assert.InRange(moves.Count(m => m == AofMove.AllIn), 340, 400);
        Assert.Contains(AofMove.AllIn, weak);
        Assert.Contains(AofMove.Fold, weak);
    }

    private static AofBotView View(AofHand hand) => AofBotView.Of(hand, hand.TurnSeat!.Value, Hole("Q♠ J♠"));

    // Every member path (through records, collections and their element types) whose type can hold a card.
    private static List<string> CardCarriers(Type type, HashSet<Type> seen)
    {
        var found = new List<string>();
        if (!seen.Add(type))
        {
            return found;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            foreach (var inner in Within(property.PropertyType))
            {
                if (inner == typeof(Card) || inner == typeof(Hole))
                {
                    found.Add($"{type.Name}.{property.Name}");
                }
                else if (inner.Namespace?.StartsWith("Games.Poker", StringComparison.Ordinal) == true && !inner.IsEnum)
                {
                    found.AddRange(CardCarriers(inner, seen));
                }
            }
        }

        return found;
    }

    private static IEnumerable<Type> Within(Type type)
    {
        yield return type;
        if (type.IsArray)
        {
            yield return type.GetElementType()!;
        }

        foreach (var argument in type.IsGenericType ? type.GetGenericArguments() : [])
        {
            foreach (var inner in Within(argument))
            {
                yield return inner;
            }
        }
    }
}

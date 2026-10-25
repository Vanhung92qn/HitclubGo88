using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.LoadGen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator's seated player, without a server: the move it makes from its own view of the round, and the model
/// of the table it keeps from the frames (TienLenLoad, SeatModel). Against the real tables: LoadGeneratorTests.Tables.
/// </summary>
public sealed class TienLenLoadTests
{
    [Fact]
    public void A_seat_that_leads_plays_its_lowest_card_alone()
    {
        var move = TienLenLoad.Choose(Cards("Kh 3s 9c 2d"), onTable: null);

        Assert.Equal(Cards("3s"), move.Cards);
    }

    [Fact]
    public void On_a_single_a_seat_plays_the_lowest_single_that_beats_it_and_passes_when_none_does()
    {
        Assert.Equal(Cards("10s"), TienLenLoad.Choose(Cards("3s 10s Kh 9c"), Combo("9h")).Cards);
        // Same rank: the suit decides, in the rules' own order (Combination.Beats).
        var onNine = Combo("9c");
        var played = TienLenLoad.Choose(Cards("9s 9h"), onNine);
        Assert.False(played.IsPass);
        Assert.True(Combination.Classify(played.Cards)!.Beats(onNine));
        Assert.True(TienLenLoad.Choose(Cards("3s 4s"), Combo("2h")).IsPass);
    }

    [Fact]
    public void On_anything_but_a_single_a_seat_passes()
    {
        Assert.True(TienLenLoad.Choose(Cards("3s 3h Ks Kh"), Combo("4s 4h")).IsPass);
        Assert.True(TienLenLoad.Choose(Cards("3s 4h 5d 6c Ah"), Combo("7s 8s 9s")).IsPass);
    }

    [Fact]
    public void Whatever_the_hand_and_the_table_a_seat_makes_a_move_the_rules_take()
    {
        // Every single on the table, every hand of three drawn from a deck: the move is a pass only on a table, and a play
        // is always a combination that beats what is there.
        var random = new Random(5);
        for (var trial = 0; trial < 2_000; trial++)
        {
            var hand = CardSet.Empty;
            while (hand.Count < 3)
            {
                hand = hand.Union(CardSet.Of(new Card(random.Next(Card.DeckSize))));
            }

            var onTable = random.Next(4) == 0 ? null : Combination.Classify(CardSet.Of(new Card(random.Next(Card.DeckSize))));
            var move = TienLenLoad.Choose(hand, onTable);
            if (move.IsPass)
            {
                Assert.NotNull(onTable);
                continue;
            }

            Assert.True(hand.ContainsAll(move.Cards));
            var play = Combination.Classify(move.Cards);
            Assert.NotNull(play);
            Assert.True(onTable is null || play.Beats(onTable), $"{move.Cards} does not beat {onTable?.Cards}");
        }
    }

    [Fact]
    public void A_trick_is_over_when_the_turn_comes_back_to_the_seat_that_played_last()
    {
        var model = new SeatModel("7");
        model.Deal(Payload("""{"cmd":250,"cs":[0,4,8,12,16,20,24,28,32,36,40,44,48],"tP":{"uid":"8"},"lpi":["7","8","9"]}"""));
        Assert.True(model.Dealt && model.Playing);
        Assert.Equal("8", model.Turn);

        // 8 plays a single; 9 passes; it is 7's turn with 8's card on the table.
        Assert.False(model.Moved(Payload("""{"cmd":251,"fP":{"uid":"8","pS":1,"dCs":[9]},"tP":{"uid":"9"}}""")));
        model.Moved(Payload("""{"cmd":251,"fP":{"uid":"9","pS":2},"tP":{"uid":"7"}}"""));
        Assert.Equal(CombinationKind.SingleCard, model.OnTable!.Kind);
        Assert.Equal("7", model.Turn);

        // 7 passes: back to 8 — everybody else passed — who leads with nothing on the table.
        Assert.True(model.Moved(Payload("""{"cmd":251,"fP":{"uid":"7","pS":2},"tP":{"uid":"8"}}""")));
        Assert.Null(model.OnTable);

        // 7's own play leaves its hand.
        model.Moved(Payload("""{"cmd":251,"fP":{"uid":"8","pS":1,"dCs":[1]},"tP":{"uid":"7"}}"""));
        Assert.True(model.Moved(Payload("""{"cmd":251,"fP":{"uid":"7","pS":1,"dCs":[4]},"tP":{"uid":"8"}}""")));
        Assert.Equal(12, model.Hand.Count);
        Assert.False(model.Hand.Contains(new Card(4)));
    }

    [Fact]
    public void A_round_is_counted_once_by_the_seat_that_went_out_or_won_it_at_the_deal()
    {
        var winner = new SeatModel("7");
        var other = new SeatModel("8");
        var played = Payload("""{"cmd":252,"fP":{"uid":"7","dCs":[4],"m":1,"mX":1},"ps":[{"uid":"8","m":1,"mX":-1,"cs":[1]}]}""");
        Assert.Equal((true, true), winner.Finished(played));
        Assert.Equal((false, false), other.Finished(played));

        var instant = Payload("""{"cmd":252,"ps":[{"uid":"7","m":1,"mX":-1,"cs":[1]},{"uid":"8","m":1,"mX":1,"cs":[2],"whR":3}]}""");
        Assert.Equal((false, false), new SeatModel("7").Finished(instant));
        Assert.Equal((false, true), new SeatModel("8").Finished(instant));
    }

    [Fact]
    public void An_owner_starts_only_once_every_other_seat_said_ready_since_the_last_deal()
    {
        var owner = new SeatModel("7");
        owner.Snapshot(Payload("""{"cmd":202,"gS":1,"ps":[{"uid":"7","C":true,"r":false},{"uid":"8","C":false,"r":false}]}"""));
        Assert.Equal("7", owner.Owner);
        Assert.False(owner.OthersReady);
        owner.Ready(Payload("""{"cmd":5,"uid":"8"}"""));
        Assert.True(owner.OthersReady);

        // A third seat joins: it must say ready too. The deal takes every mark back.
        owner.SeatChanged(Payload("""{"cmd":200,"t":1,"p":{"uid":"9","C":false,"r":false}}"""));
        Assert.False(owner.OthersReady);
        owner.Ready(Payload("""{"cmd":5,"uid":"9"}"""));
        Assert.True(owner.OthersReady);
        owner.Deal(Payload("""{"cmd":250,"cs":[0,4,8,12,16,20,24,28,32,36,40,44,48],"tP":{"uid":"7"},"lpi":["7","8","9"]}"""));
        Assert.False(owner.OthersReady);

        // One leaves, the other says ready: that is everybody.
        owner.SeatChanged(Payload("""{"cmd":200,"t":2,"p":{"uid":"9"}}"""));
        owner.Ready(Payload("""{"cmd":5,"uid":"8"}"""));
        Assert.True(owner.OthersReady);
        owner.OwnerChanged(Payload("""{"cmd":203,"uid":"8"}"""));
        Assert.Equal("8", owner.Owner);
    }

    private static JsonObject Payload(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static Combination Combo(string text) => Combination.Classify(Cards(text))!;
}

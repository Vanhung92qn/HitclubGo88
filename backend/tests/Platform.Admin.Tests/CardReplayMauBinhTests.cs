using Games.MauBinh;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Mậu Binh round (<see cref="CardReplays"/>) reads it under the version of its own game id
/// (<see cref="MauBinhVariants"/>): a record of the Hitclub and Go88 version, 2004, under its rules, one of Sunwin's, 4, under
/// Sunwin's — and neither as a round of the other, whose server would have laid the same cards out otherwise.
/// </summary>
public sealed class CardReplayMauBinhTests
{
    // Two straight flushes, ace to five and ace-high: Sunwin's server lays the ace-to-five behind, Go88's the ace-high. Nobody
    // says "Xếp Xong": the server lays out every seat, under the rules the round was dealt with.
    private static readonly Deal TwoStraightFlushes = new(
    [
        new SeatHand(0, [.. Cards("As 2s 3s 4s 5s Ah Kh Qh Jh Th 9d 7c 6d")]),
        new SeatHand(1, [.. Cards("2c 3d 4h 6c 7d 8h Tc Jd Qs Ks 3c 5d 8s")]),
    ]);

    [Fact]
    public void A_round_of_each_version_is_read_under_its_own_rules_and_never_under_the_others()
    {
        var go88 = Recorded(ScaledScoopsRules.Rules);
        var sunwin = Recorded(FlatScoopsRules.Rules);

        var read = Assert.IsType<CardReplay>(CardReplays.Of(MauBinhVariants.ScaledScoopsGameId, RoundTranscript.Format, go88, "{}"));
        Assert.True(read.Replayed, read.Problem);
        var laid = read.Layouts.Single(layout => layout.Seat == 0);
        Assert.True(laid.LaidOutByServer);
        Assert.Equal(Codes("Ah Kh Qh Jh Th"), laid.Back.Order());

        var sunwinRead = Assert.IsType<CardReplay>(CardReplays.Of(MauBinhVariants.FlatScoopsGameId, RoundTranscript.Format, sunwin, "{}"));
        Assert.True(sunwinRead.Replayed, sunwinRead.Problem);
        Assert.Equal(Codes("As 2s 3s 4s 5s"), sunwinRead.Layouts.Single(layout => layout.Seat == 0).Back.Order());

        // Each record named a round of the other version: the server there would not have laid those rows out, and the page says so.
        foreach (var (gameId, record) in new[] { (MauBinhVariants.FlatScoopsGameId, go88), (MauBinhVariants.ScaledScoopsGameId, sunwin) })
        {
            var crossed = Assert.IsType<CardReplay>(CardReplays.Of((short)gameId, RoundTranscript.Format, record, "{}"));
            Assert.False(crossed.Replayed);
            Assert.Equal("Bản chép ván Mậu Binh không đọc được.", crossed.Problem);
        }

        // An id no game of the card tables has is no replay at all.
        Assert.Null(CardReplays.Of(1004, RoundTranscript.Format, go88, "{}"));
    }

    private static byte[] Recorded(IMauBinhRules rules)
    {
        var round = Round.Start(TwoStraightFlushes, rules);
        return RoundTranscript.Of(round, round.Close(stake: 100)).Encode();
    }

    private static int[] Codes(string text) => [.. Cards(text).Select(card => card.Code).Order()];

    private static Card[] Cards(string text) =>
    [
        .. text.Split(' ').Select(card => Card.Of(
            card[0] switch { 'A' => 14, 'K' => 13, 'Q' => 12, 'J' => 11, 'T' => 10, var digit => digit - '0' },
            card[1] switch { 's' => Suit.Spades, 'c' => Suit.Clubs, 'd' => Suit.Diamonds, _ => Suit.Hearts })),
    ];
}

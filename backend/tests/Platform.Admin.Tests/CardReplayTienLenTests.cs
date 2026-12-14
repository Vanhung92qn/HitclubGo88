using Games.TienLen;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Tiến Lên round (<see cref="CardReplays"/>) plays it again under the version of its own game id
/// (<see cref="TienLenVariants"/>; docs/cong/go88/THIET-KE-BAN-CHOI.md, B3): the same record is a round of Sunwin's 1 and of the
/// Hitclub and Go88 Đếm Lá 2001, and no round of their Miền Nam 3001, where four pair-straights never lead a free trick.
/// </summary>
public sealed class CardReplayTienLenTests
{
    // Seat 0 leads four pairs in a row on the round's first trick: a lead at 1 and 2001, refused at 3001 ("4 Đôi Thông không vô vòng
    // tự do", StakeMultiplesRules). No hand of the deal wins at the deal under any of the three.
    private static readonly Deal FourPairStraightLead = new(
        [
            new SeatHand(0, Cards("3c 3d 4s 4c 5s 5c 6s 6c 8h 10d Qc Kh Ah")),
            new SeatHand(1, Cards("3s 3h 4d 7d 8c 9s 9c 10h Jh Qs Kd 2c 2h")),
        ],
        firstSeat: 0);

    private static readonly byte[] Record = new RoundTranscript(FourPairStraightLead)
        .With(0, Move.Play(Cards("3c 3d 4s 4c 5s 5c 6s 6c")), byMachine: false)
        .Encode();

    [Fact]
    public void A_round_plays_again_under_the_version_of_its_game_id_and_never_under_another()
    {
        foreach (var gameId in new[] { TienLenVariants.LightBombsGameId, TienLenVariants.HeavyBombsGameId })
        {
            var replay = Assert.IsType<CardReplay>(CardReplays.Of((short)gameId, RoundTranscript.Format, Record, """{"opening":false}"""));
            Assert.True(replay.Replayed, $"{gameId}: {replay.Problem}");
            Assert.Single(replay.Steps);
        }

        var placesPaid = Assert.IsType<CardReplay>(CardReplays.Of(TienLenVariants.StakeMultiplesGameId, RoundTranscript.Format, Record, """{"opening":false}"""));
        Assert.False(placesPaid.Replayed);
        Assert.Contains("refused", placesPaid.Problem, StringComparison.Ordinal);
    }

    private static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ').Select(CardOf)]);

    private static Card CardOf(string text)
    {
        var rank = text[..^1] switch
        {
            "J" => 11,
            "Q" => 12,
            "K" => 13,
            "A" => 14,
            "2" => Card.TwoRank,
            var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture),
        };
        var suit = text[^1] switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            _ => Suit.Hearts,
        };
        return Card.Of(rank, suit);
    }
}

namespace Games.TrenDuoi.Tests;

public sealed class CardTests
{
    [Theory]
    [InlineData(0, 14)] // A♠: the highest, TrenDuoiGameView.ts:319
    [InlineData(3, 14)]
    [InlineData(4, 2)] // 2♠: the lowest
    [InlineData(32, 9)] // 9♠, the rules image's card
    [InlineData(48, 13)] // K♠
    [InlineData(51, 13)]
    public void A_code_has_the_value_the_client_reads(int code, int value) => Assert.Equal(value, new Card(code).Value);

    [Fact]
    public void Every_value_has_four_cards_and_OfValue_finds_them()
    {
        for (var value = Card.LowestValue; value <= Card.AceValue; value++)
        {
            var codes = Enumerable.Range(0, 4).Select(suit => Card.OfValue(value, suit)).ToList();
            Assert.All(codes, card => Assert.Equal(value, card.Value));
            Assert.Equal(4, codes.Select(card => card.Code).Distinct().Count());
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void A_card_outside_the_deck_cannot_exist(int code) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(code));
}

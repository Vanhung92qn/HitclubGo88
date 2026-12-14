using Games.TienLen.HeavyBombs;
using Games.TienLen.LightBombs;
using Games.TienLen.StakeMultiples;

namespace Games.TienLen.Tests;

/// <summary>
/// The versions of Tiến Lên by canonical game id (<see cref="TienLenVariants"/>; docs/cong/go88/THIET-KE-BAN-CHOI.md, B3): Sunwin's 1
/// with its opening round, the Hitclub and Go88 Đếm Lá 2001 and Miền Nam 3001 with one set each — each held, played and raked by its
/// own numbers, and no version assumed for an id none has.
/// </summary>
public sealed class TienLenVariantsTests
{
    [Fact]
    public void Each_version_is_its_own_rules_and_holds_what_they_prove_a_seat_can_owe()
    {
        Assert.Equal([1, 2001, 3001], TienLenVariants.All.Select(variant => variant.GameId));

        var sunwin = TienLenVariants.Of(TienLenVariants.LightBombsGameId);
        Assert.Same(LightBombsRules.OpeningRound, sunwin.RulesOf(opening: true));
        Assert.Same(LightBombsRules.OtherRounds, sunwin.RulesOf(opening: false));

        var countCards = TienLenVariants.Of(TienLenVariants.HeavyBombsGameId);
        Assert.Same(HeavyBombsRules.Rules, countCards.RulesOf(opening: true));
        Assert.Same(HeavyBombsRules.Rules, countCards.RulesOf(opening: false));

        var places = TienLenVariants.Of(TienLenVariants.StakeMultiplesGameId);
        Assert.Same(StakeMultiplesRules.Rules, places.RulesOf(opening: true));
        Assert.Same(StakeMultiplesRules.Rules, places.RulesOf(opening: false));

        // A hundred stakes at Sunwin's, 112 at Đếm Lá's, 16 at Miền Nam's: what each version's proof says a seat owes at most.
        Assert.Equal(
            [100 * 1_000L, 112 * 1_000L, 16 * 1_000L],
            TienLenVariants.All.Select(variant => variant.HoldFor(1_000, 4)));
        Assert.Equal([200, 200, 200], TienLenVariants.All.Select(variant => variant.RakeBasisPoints));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(11)]
    [InlineData(1001)]
    [InlineData(2002)]
    public void An_id_no_version_has_finds_none_and_is_refused_never_taken_for_sunwins(int gameId)
    {
        Assert.Null(TienLenVariants.Find(gameId));
        Assert.Throws<ArgumentOutOfRangeException>(() => TienLenVariants.Of(gameId));
    }

    [Fact]
    public void A_version_whose_two_sets_would_hold_apart_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new TienLenVariant(9001, LightBombsRules.OpeningRound, HeavyBombsRules.Rules, 200));
    }
}

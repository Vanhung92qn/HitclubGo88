using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The games that take names of the crowd and what for (docs/THIET-KE-BOT-CHUNG.md §2.2): read once at startup, the same on
/// every host. Nothing set means nothing split; a setting that cannot hold stops the host rather than show a name in two
/// places, or never show one.
/// </summary>
public sealed class CrowdUsesTests
{
    // The share of the reserve a game may draw from: all but the big names (CrowdSplit.BigNamesPerMille).
    private const double Drawable = 1 - (CrowdSplit.BigNamesPerMille / 1_000.0);

    [Fact]
    public void It_reads_the_uses_in_game_order()
    {
        var uses = CrowdNamesTests.Planned;

        Assert.True(uses.IsOn);
        Assert.Equal(15_000, uses.Reserve);
        Assert.Equal([14L, 16L, 407L], uses.Uses.Select(use => use.GameId));
        Assert.Equal(new CrowdUse(16, new CrowdPlace(14, 14), new CrowdPlace(90, 6.4), 20), uses.Of(16));
        Assert.Equal(new CrowdUse(14, new CrowdPlace(8, 6), new CrowdPlace(105, 2.5), 0), uses.Of(14));
        Assert.Equal(384, uses.Of(16)!.Guests.StaySeconds);
        Assert.Null(uses.Of(100));

        // Bầu Cua holds 14 × 20 ÷ 14 = 20 names for its 14 seats and 90 × 20 ÷ 6.4 = 281.25 for its 90 guests at the peak.
        // Each a share of the names a game may draw: the reserve less the big names (Tài Xỉu's alone, P7d).
        Assert.Equal(20 / (15_000 * Drawable), uses.Share(uses.Of(16)!, CrowdUseKind.Seats), 12);
        Assert.Equal(281.25 / (15_000 * Drawable), uses.Share(uses.Of(16)!, CrowdUseKind.Guests), 12);
        Assert.Equal(20 / (15_000 * Drawable), uses.Share(uses.Of(16)!, CrowdUseKind.Racers), 12);
        Assert.Equal(0, uses.Share(uses.Of(14)!, CrowdUseKind.Racers));

        // The places draw from the names racing in neither top that day: each game's racers drawn on their own.
        var racesNowhere = 1 - (20 / (15_000 * Drawable));
        Assert.Equal(racesNowhere * racesNowhere, uses.Placeable, 12);
        Assert.Equal(1, CrowdUses.None.Placeable);
    }

    [Fact]
    public void A_place_left_without_a_stay_holds_its_names_the_whole_stint()
    {
        var uses = Uses("Crowd:Reserve=1000", "Crowd:Uses:407:Guests:Size=85");

        Assert.Equal(new CrowdUse(407, CrowdPlace.None, new CrowdPlace(85, 20), 0), uses.Of(407));
        Assert.Equal(85 / (1_000 * Drawable), uses.Share(uses.Of(407)!, CrowdUseKind.Guests), 12);
    }

    [Fact]
    public void No_use_is_nothing_split_and_not_an_error()
    {
        Assert.False(Uses().IsOn);
        Assert.False(Uses("Crowd:Reserve=15000").IsOn);
        Assert.Empty(Uses().Uses);
        Assert.Null(Uses().Of(16));
    }

    [Theory]
    [InlineData("Crowd:Uses:16:Guests:Size=90")]                                                                    // no reserve
    [InlineData("Crowd:Reserve=0", "Crowd:Uses:16:Guests:Size=90")]                                                 // an empty reserve
    [InlineData("Crowd:Reserve=lots", "Crowd:Uses:16:Guests:Size=90")]                                              // a reserve that is no number
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:baucua:Guests:Size=90")]                                         // a use not named by a game id
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Guests:StayMinutes=6.4")]                                     // a place without a size
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Seats:Size=many")]                                            // a size that is no number
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Seats:Size=15001")]                                           // a size over the reserve
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Seats:Size=14", "Crowd:Uses:16:Seats:StayMinutes=0.5")]       // a stay under a minute
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=25")]      // a stay past the stint
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=NaN")]     // a stay that is no number
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:100:Guests:Size=90")]                                            // guests of a game with no audience
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:Stay=6.4")]            // a misspelt key
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16:Guest:Size=90")]                                              // a misspelt place
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:16=on")]                                                         // a game that takes nothing
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:407:Racers:Size=15001")]                                         // racers over the reserve
    [InlineData("Crowd:Reserve=15000", "Crowd:Uses:407:Racers:Count=20")]                                           // racers without a size
    public void A_setting_that_cannot_hold_stops_the_host(params string[] settings) =>
        Assert.Throws<InvalidOperationException>(() => Uses(settings));

    [Fact]
    public void Places_that_take_more_than_the_crowd_stop_the_host()
    {
        // Bầu Cua's guests take 30 of 100 names, and its seats 75 more: 1.05 of the crowd — the guests alone would fit.
        var guestsAlone = Uses("Crowd:Reserve=100", "Crowd:Uses:16:Guests:Size=30");
        Assert.Equal(30 / (100 * Drawable), guestsAlone.Share(guestsAlone.Of(16)!, CrowdUseKind.Guests), 12);
        var error = Assert.Throws<InvalidOperationException>(() => Uses("Crowd:Reserve=100", "Crowd:Uses:16:Guests:Size=30", "Crowd:Uses:16:Seats:Size=75"));
        Assert.Contains("add up to 1.061", error.Message, StringComparison.Ordinal);

        // The places draw from the names no top races that day, so racers count against them: half the names racing leaves
        // the guests room, all of them none.
        Assert.True(Uses("Crowd:Reserve=100", "Crowd:Uses:16:Guests:Size=30", "Crowd:Uses:16:Racers:Size=50").IsOn);
        var allRacing = Assert.Throws<InvalidOperationException>(() => Uses("Crowd:Reserve=100", "Crowd:Uses:16:Guests:Size=30", "Crowd:Uses:16:Racers:Size=100"));
        Assert.Contains("more than the 0 of", allRacing.Message, StringComparison.Ordinal);
    }

    internal static CrowdUses Uses(params string[] settings) =>
        CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => setting.Split('=', 2)).ToDictionary(pair => pair[0], pair => (string?)pair[1]))
            .Build());
}

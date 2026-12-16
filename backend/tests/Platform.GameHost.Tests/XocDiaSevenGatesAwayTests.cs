using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>The places the six Xóc Đĩa tables keep for a page that lost its socket at one (owner, 2026-10-17: 60 s).</summary>
public sealed class XocDiaSevenGatesAwayTests
{
    [Fact]
    public void A_place_is_kept_60_s_from_the_sockets_end_then_forgotten()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var away = new XocDiaSevenGatesAway(clock);
        Assert.Null(away.TableOf(7));

        away.Remember(7, table: 3);
        clock.Advance(XocDiaSevenGatesAway.Grace - TimeSpan.FromMilliseconds(1));
        Assert.Equal(3, away.TableOf(7));

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Null(away.TableOf(7));
        Assert.Equal(0, away.Count);
        Assert.False(away.TakeBack(7, 3));
    }

    [Fact]
    public void A_join_back_uses_the_place_up_and_a_join_elsewhere_ends_it()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var away = new XocDiaSevenGatesAway(clock);

        away.Remember(7, table: 3);
        Assert.True(away.TakeBack(7, 3));
        Assert.Null(away.TableOf(7));
        Assert.False(away.TakeBack(7, 3));

        away.Remember(7, table: 3);
        Assert.False(away.TakeBack(7, 4));
        Assert.Null(away.TableOf(7));

        // The latest socket's end is the place: the timer starts again.
        away.Remember(8, table: 1);
        clock.Advance(TimeSpan.FromSeconds(50));
        away.Remember(8, table: 2);
        clock.Advance(TimeSpan.FromSeconds(50));
        Assert.Equal(2, away.TableOf(8));
    }

    [Fact]
    public void Past_a_thousand_places_a_remember_sweeps_those_whose_time_is_up()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var away = new XocDiaSevenGatesAway(clock);
        for (var player = 1; player <= 1_024; player++)
        {
            away.Remember(player, table: 0);
        }

        clock.Advance(XocDiaSevenGatesAway.Grace);
        away.Remember(5_000, table: 1);
        away.Remember(5_001, table: 1);
        Assert.Equal(2, away.Count);
        Assert.Equal(1, away.TableOf(5_000));
    }
}

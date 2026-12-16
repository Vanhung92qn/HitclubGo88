using Games.Aviator.Classic;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>
/// What a pop records of its round's crash (game.jackpot_pop.results, smallint[]): Sun Phung one number as ever, Classic its whole
/// multiplier and its hundredths — every rate its curve reaches written in numbers a smallint holds and read back the same; and a shape
/// the version does not write refused, never guessed at.
/// </summary>
public sealed class AviatorPopResultsTests
{
    [Theory]
    [InlineData(100, 1, 0)] // x1.00
    [InlineData(ClassicRules.OrdinaryCeiling, 900, 0)] // x900, an ordinary round's ceiling
    [InlineData(119_727, 1_197, 27)] // x1,197.27, the jackpot's floor
    [InlineData(RateCurve.Ceiling, 2_000, 0)] // x2,000, the curve's cap
    public void Classic_records_its_whole_multiplier_and_its_hundredths(int crash, int whole, int hundredths)
    {
        var results = AviatorPopResults.Of(ClassicRules.Version, crash);

        Assert.Equal([whole, hundredths], results);
        Assert.Equal(crash, AviatorPopResults.CrashOf(ClassicRules.Version, results));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(5_432)]
    [InlineData(10_000)]
    public void Sun_phung_records_its_crash_as_one_number_as_ever(int crash)
    {
        Assert.Equal([crash], AviatorPopResults.Of(SunPhungRules.Version, crash));
        Assert.Equal(crash, AviatorPopResults.CrashOf(SunPhungRules.Version, [crash]));
    }

    /// <summary>🔴 Every rate each version's curve reaches: written in numbers a smallint holds, read back the same.</summary>
    [Fact]
    public void Every_rate_of_every_version_fits_and_comes_back()
    {
        var seen = 0;
        foreach (var gameId in AviatorVersions.All)
        {
            var version = AviatorVersions.Of(gameId);
            for (var crash = RateCurve.Least; crash <= version.Curve.Cap; crash++)
            {
                var results = AviatorPopResults.Of(version, crash);
                Assert.All(results, result => Assert.InRange(result, short.MinValue, short.MaxValue));
                Assert.Equal(crash, AviatorPopResults.CrashOf(version, results));
                seen++;
            }
        }

        Assert.Equal((10_000 - 100 + 1) + (200_000 - 100 + 1), seen);
    }

    [Fact]
    public void A_crash_the_curve_cannot_reach_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AviatorPopResults.Of(ClassicRules.Version, RateCurve.Ceiling + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AviatorPopResults.Of(ClassicRules.Version, 99));
        Assert.Throws<ArgumentOutOfRangeException>(() => AviatorPopResults.Of(SunPhungRules.Version, 10_001));
    }

    /// <summary>A shape the version does not write — another version's, none, hundredths past 99, past the cap — is refused.</summary>
    [Fact]
    public void Results_the_version_does_not_write_are_refused()
    {
        int[][] classic = [[119_727], [1_197], [1_197, 27, 0], [1_197, 100], [1_197, -1], [0, 99], [2_000, 1], [-11_345], []];
        foreach (var results in classic)
        {
            Assert.Throws<InvalidOperationException>(() => AviatorPopResults.CrashOf(ClassicRules.Version, results));
        }

        int[][] sunPhung = [[100, 0], [99], [10_001], []];
        foreach (var results in sunPhung)
        {
            Assert.Throws<InvalidOperationException>(() => AviatorPopResults.CrashOf(SunPhungRules.Version, results));
        }

        Assert.Throws<InvalidOperationException>(() => AviatorPopResults.CrashOf(ClassicRules.Version, null));
    }
}

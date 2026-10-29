using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual audience count (P7 shared bot layer, for the Sicbo room's player count): pure, a day curve by local hour,
/// gently alive, never jumping — and zero for a game that has not asked for one.
/// </summary>
public sealed class BotAudienceTests
{
    // A fixed UTC+7 so the test does not depend on the host's time-zone database (Windows vs Linux ids).
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("utc+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");

    // Local 21:30 and 05:00 (UTC+7): the evening peak and the small-hours trough.
    private static readonly DateTimeOffset EveningPeak = new(2026, 10, 12, 14, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SmallHours = new(2026, 10, 11, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public void It_is_pure()
    {
        for (var minute = 0; minute < 120; minute++)
        {
            var at = EveningPeak.AddMinutes(minute);
            Assert.Equal(BotAudience.Count(407, at, Zone), BotAudience.Count(407, at, Zone));
        }
    }

    [Fact]
    public void It_is_fullest_in_the_evening_and_thin_in_the_small_hours()
    {
        var peak = BotAudience.Count(407, EveningPeak, Zone);
        var trough = BotAudience.Count(407, SmallHours, Zone);

        Assert.InRange(peak, 950, 1_050);       // ~1,000 at the peak
        Assert.InRange(trough, 250, 310);        // ~28% of the peak in the small hours
        Assert.True(trough < peak);
    }

    [Fact]
    public void It_never_jumps_more_than_a_unit_or_two_a_second()
    {
        var previous = BotAudience.Count(407, EveningPeak, Zone);
        for (var second = 1; second <= 180; second++)
        {
            var current = BotAudience.Count(407, EveningPeak.AddSeconds(second), Zone);
            Assert.True(Math.Abs(current - previous) <= 3, $"jumped {Math.Abs(current - previous)} at second {second}");
            previous = current;
        }
    }

    [Fact]
    public void A_game_without_an_audience_is_zero()
    {
        Assert.Equal(0, BotAudience.Count(100, EveningPeak, Zone));
        Assert.Equal(0, BotAudience.Count(999, SmallHours, Zone));
        Assert.Equal(0, BotAudience.Fullness(100, EveningPeak, Zone));
        Assert.False(BotAudience.HasAudience(100));
        Assert.True(BotAudience.HasAudience(16));
        Assert.True(BotAudience.HasAudience(12));
        Assert.True(BotAudience.HasAudience(9));
        Assert.True(BotAudience.HasAudience(507));
        Assert.True(BotAudience.HasAudience(420));
        Assert.True(BotAudience.HasAudience(303));
    }

    [Fact]
    public void Its_fullness_is_the_day_curve_without_the_shimmer()
    {
        // 21:30: the evening's top; 05:00: the small hours' bottom.
        Assert.Equal(1.0, BotAudience.Fullness(407, EveningPeak, Zone), 9);
        Assert.Equal(0.28, BotAudience.Fullness(407, SmallHours, Zone), 9);

        // The count is the peak at that fullness moved by its shimmer (two sines, ~4% together) and by nothing else; the fullness
        // itself moves smoothly — what the seated games' guests scale by, one name at a time.
        for (var minute = 0; minute < 180; minute++)
        {
            var at = EveningPeak.AddMinutes(minute);
            var fullness = BotAudience.Fullness(407, at, Zone);
            Assert.InRange(BotAudience.Count(407, at, Zone), (1_000 * fullness * 0.959) - 1, (1_000 * fullness * 1.041) + 1);
            Assert.True(Math.Abs(BotAudience.Fullness(407, at.AddSeconds(10), Zone) - fullness) < 0.001);
        }
    }

    /// <summary>
    /// A curve of game 9's (the classic Xóc Đĩa, 2026-10-17) leaves every other game's crowd names where they were while no
    /// <c>Crowd:Uses:9</c> line names it: the places are ordered by the games the uses name, and a curve names none. Pinned
    /// on the code before game 9 had a curve, with production's uses (deploy/compose.yml) and a reserve's worth of names.
    /// </summary>
    [Fact]
    public void A_curve_of_game_9_leaves_the_other_games_names_where_they_were_without_its_crowd_lines()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "15000",
                ["Crowd:Uses:16:Seats:Size"] = "14",
                ["Crowd:Uses:16:Seats:StayMinutes"] = "14",
                ["Crowd:Uses:16:Guests:Size"] = "90",
                ["Crowd:Uses:16:Guests:StayMinutes"] = "6.4",
                ["Crowd:Uses:16:Racers:Size"] = "20",
                ["Crowd:Uses:12:Seats:Size"] = "14",
                ["Crowd:Uses:12:Seats:StayMinutes"] = "14",
                ["Crowd:Uses:12:Guests:Size"] = "90",
                ["Crowd:Uses:12:Guests:StayMinutes"] = "6.4",
                ["Crowd:Uses:14:Seats:Size"] = "74",
                ["Crowd:Uses:14:Seats:StayMinutes"] = "5",
                ["Crowd:Uses:14:Guests:Size"] = "91",
                ["Crowd:Uses:14:Guests:StayMinutes"] = "4",
                ["Crowd:Uses:14:Racers:Size"] = "120",
                ["Crowd:Uses:407:Racers:Size"] = "20",
                ["Crowd:Uses:407:Seats:Size"] = "13",
                ["Crowd:Uses:407:Seats:StayMinutes"] = "5.5",
                ["Crowd:Uses:407:Guests:Size"] = "90",
                ["Crowd:Uses:407:Guests:StayMinutes"] = "5",
            })
            .Build());
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        List<CrowdIdentity> names = [.. Enumerable.Range(1, 15_000).Select(id => new CrowdIdentity(id, SmallHours.AddDays(-3)))];
        Assert.Null(uses.Of(9));

        var text = new StringBuilder();
        for (var step = 0; step < 48; step++)
        {
            var at = SmallHours.AddMinutes(step * 30);
            foreach (var game in new long[] { 12, 14, 16, 407 })
            {
                foreach (var kind in new[] { CrowdUseKind.Seats, CrowdUseKind.Guests, CrowdUseKind.Racers })
                {
                    text.Append(CultureInfo.InvariantCulture, $"{step} {game} {kind} ");
                    text.AppendJoin(',', CrowdNames.InUse(names, game, kind, at, uses, calendar).Select(name => name.Id));
                    text.Append('\n');
                }
            }
        }

        // Names were drawn: every game shows some, whatever the hour.
        Assert.True(text.Length > 100_000, $"only {text.Length} characters drawn");
        var drawn = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        const string Pinned = "adaa380b80963262fe8d0940ba87cb251dc2267ed743fa5fc53b778b85f58ed7";
        Assert.True(drawn == Pinned, $"pinned {Pinned}, drawn {drawn}");
    }
}

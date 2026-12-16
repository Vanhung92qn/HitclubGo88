using System.Globalization;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Configuration;
using Games.BanCa;
using Platform.Core.Time;
using Platform.GameHost.Games.BanCa;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's guests under the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.2: one source): shown or not, the most a desk and the game's own
/// day come from them — the admin's old switch (V349) only without them, as before — never above the configuration's most.
/// </summary>
public sealed class BanCaBotKnobsTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>21:30 in Hà Nội: the evening's peak.</summary>
    private static readonly DateTimeOffset Peak = new(2026, 11, 7, 14, 30, 0, TimeSpan.Zero);

    /// <summary>03:00 in Hà Nội: the shared day at its thinnest.</summary>
    private static readonly DateTimeOffset SmallHours = new(2026, 11, 7, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Without_the_settings_the_configuration_and_the_admins_switch_decide_as_before()
    {
        var crowd = Crowd(null);
        Assert.True(crowd.Enabled);
        Assert.Equal(3, crowd.MostPerDesk);
        Assert.Equal(3, crowd.WantedAt(Peak));
        Assert.Equal(1, crowd.WantedAt(SmallHours));

        crowd.Set(new BanCaBotSettings(true, 2));
        Assert.Equal(2, crowd.MostPerDesk);
        crowd.Set(new BanCaBotSettings(false, 2));
        Assert.False(crowd.Enabled);
    }

    [Fact]
    public void With_the_settings_their_most_a_desk_their_day_and_their_showing_rule_and_the_old_switch_does_not()
    {
        var crowd = Crowd(new FixedKnobs(Row(row => row with { PerDeskMost = 1 })));
        crowd.Set(new BanCaBotSettings(false, 3));
        Assert.True(crowd.Enabled);
        Assert.Equal(1, crowd.MostPerDesk);
        Assert.Equal(1, crowd.WantedAt(Peak));

        // The game's own day: full at 03:00 too.
        var allDay = Crowd(new FixedKnobs(Row(row => row with { Day = BotKnobs.FullAllDay })));
        Assert.Equal(3, allDay.WantedAt(SmallHours));

        // Hidden, or none a desk: no guest comes.
        Assert.False(Crowd(new FixedKnobs(Row(row => row with { Visible = false }))).Enabled);
        Assert.False(Crowd(new FixedKnobs(Row(row => row with { PerDeskMost = 0 }))).Enabled);

        // Never above the configuration's.
        var two = new BanCaCrowd(new BanCaVersion(BanCaThiemThuRules.GameId), new BanCaBotOptions(true, 2), Uses(), Calendar, new FixedKnobs(Row(row => row)));
        Assert.Equal(2, two.MostPerDesk);
    }

    private static BanCaCrowd Crowd(FixedKnobs? knobs) => new(new BanCaVersion(BanCaThiemThuRules.GameId), new BanCaBotOptions(true, 3), Uses(), Calendar, knobs);

    // The seed's row of Bắn Cá (V441): 24 seats of 14 minutes, three a desk at most, no chat, no top.
    private static BotGameSettings Row(Func<BotGameSettings, BotGameSettings> change) => change(new BotGameSettings(
        BanCaThiemThuRules.GameId, true, new CrowdPlace(24, 14), new CrowdPlace(0, 20), CrowdDay.Shared, 0, PerDeskMost: 3));

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "60",
            [$"{CrowdUses.UsesKey}:{BanCaThiemThuRules.GameId}:Seats:Size"] = "36",
            [$"{CrowdUses.UsesKey}:{BanCaThiemThuRules.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());
}

using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// Volta 313's row of the bot settings on PostgreSQL (V458; docs/THIET-KE-VOLTA.md §B.5.9, docs/THIET-KE-QUAN-LY-BOT.md §16): after every
/// migration, the version in force when the newest holds has the game's row with the owner's numbers (Q-V9) — and the version holds every rule,
/// so a host takes it.
/// </summary>
public sealed class VoltaBotSettingsTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_bot_settings_have_volta_313_standing_guests_racers_chat_and_a_top_and_no_tip()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var newest = (await new BotSettingsStore(db.App).ReadAsync(0, Always, Ct)).Versions[^1];

        Assert.Empty(newest.Problems());
        var volta = newest.Games[313];
        Assert.True(volta.Visible);
        Assert.Equal((0L, 200L, 15.0, 20L), (volta.Seats.Size, volta.Guests.Size, volta.Guests.StayMinutes, volta.Racers));
        Assert.Equal((short?)80, volta.BetPercent);
        Assert.Equal((true, 600, true, (short?)50), (volta.ChatOn, volta.ChatPerHour, volta.TalkUnwatched, volta.HistoryLines));
        Assert.Equal(((short?)null, (short?)null), (volta.TipEverySeconds, volta.TipsPerMinute));
        Assert.Equal((true, 200_000_000L, 800_000_000L), (volta.TopOn, volta.LeaderLeast, volta.LeaderMost));
        Assert.True(CrowdDay.HasAudience(313));
        Assert.NotNull(newest.Crowd.Of(313));
    }
}

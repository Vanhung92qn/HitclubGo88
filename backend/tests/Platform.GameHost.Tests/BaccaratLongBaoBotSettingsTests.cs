using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo's bot settings on PostgreSQL (V453; docs/THIET-KE-QUAN-LY-BOT.md §16, docs/THIET-KE-BACCARAT-LONG-BAO.md §7.5): after the
/// migrations the newest version holds game 328 with Baccarat Live 324's knobs of the seed, keeps every game of the seed, and holds every rule
/// (a host would refuse it whole otherwise — game 328 missing from CrowdDay.SeedPeak, for one).
/// </summary>
public sealed class BaccaratLongBaoBotSettingsTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_version_holds_game_328_with_baccarat_lives_knobs_and_every_game_of_the_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var read = await new BotSettingsStore(db.App).ReadAsync(0, Always, Ct);

        var seed = read.Versions[0];
        var newest = read.Versions[^1];
        Assert.True(newest.Version > 1, "a version on the seed");
        Assert.DoesNotContain(328, seed.Games.Keys.Select(key => (int)key));
        Assert.Subset(newest.Games.Keys.ToHashSet(), seed.Games.Keys.ToHashSet());
        Assert.Empty(newest.Problems());

        var baccaratLive = seed.Games[324];
        var longBao = newest.Games[328];
        Assert.Equal(baccaratLive.Day, longBao.Day);
        Assert.Equal(baccaratLive with { GameId = 328, Day = CrowdDay.Shared }, longBao with { Day = CrowdDay.Shared });
        Assert.Equal((200L, 15.0, 20L, (short?)90), (longBao.Guests.Size, longBao.Guests.StayMinutes, longBao.Racers, longBao.BetPercent));
        Assert.True(CrowdDay.HasAudience(328));
    }
}

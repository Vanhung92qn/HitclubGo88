using Platform.Infrastructure.Bots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's bot settings on PostgreSQL (V455; docs/THIET-KE-QUAN-LY-BOT.md §16): the migrations' newest version holds game 435's row
/// with the C5 pages' numbers — as 324's — and still every game of the seed, every rule held (a host would refuse the version whole
/// otherwise).
/// </summary>
public sealed class RouletteLiveBotSettingsTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Always = TimeSpan.FromDays(3650);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_version_holds_roulette_c5s_row_as_the_c5_pages_and_keeps_every_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var read = await new BotSettingsStore(db.App).ReadAsync(0, Always, Ct);

        var newest = read.Versions[^1];
        Assert.Empty(newest.Problems());
        Assert.True(newest.Games.TryGetValue(435, out var roulette), "no row of game 435 in the newest version");
        var baccarat = newest.Games[324];

        // The C5 pages' row (324's): guests 200 staying 15 minutes, 20 racers, its day, 90 % betting, chat, icons, tips, a top of 200–800 M.
        Assert.Equal(baccarat.Day, roulette.Day);
        Assert.Equal(baccarat with { GameId = 435, Day = roulette.Day }, roulette);
        Assert.Equal((200L, 15d, 20L), (roulette.Guests.Size, roulette.Guests.StayMinutes, roulette.Racers));
        Assert.Equal(((short?)90, (int?)1200, (short?)12, (short?)24, (long?)200_000_000, (long?)800_000_000),
            (roulette.BetPercent, roulette.ChatPerHour, roulette.TipEverySeconds, roulette.TipsPerMinute, roulette.LeaderLeast, roulette.LeaderMost));

        // V455's version — the first with 435, whatever other lanes' versions come before or after it — is its base's games and 435's.
        var added = read.Versions.First(version => version.Games.ContainsKey(435));
        var before = read.Versions.Single(version => version.Version == added.BaseVersion);
        Assert.Equal(before.Games.Keys.Append((short)435).Order(), added.Games.Keys.Order());
        Assert.Subset(newest.Games.Keys.ToHashSet(), read.Versions[0].Games.Keys.ToHashSet());
    }
}

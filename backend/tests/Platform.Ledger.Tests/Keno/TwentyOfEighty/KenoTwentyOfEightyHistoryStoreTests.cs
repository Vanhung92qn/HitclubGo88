using Games.Keno.TwentyOfEighty;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// What Keno 2415's REST reads (docs/cong/go88/HOP-DONG-KENO.md §3.4, §4.5–§4.6), on real PostgreSQL through the runtime role: a round's
/// balls leave the store only once it is SETTLED; the results are the settled rounds, newest first, of a Vietnam day when asked; a player's
/// days are Vietnam's, cut at its midnight, each with what was staked.
/// </summary>
public sealed class KenoTwentyOfEightyHistoryStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static readonly int[] OneToTwenty = [.. Enumerable.Range(1, 20)];

    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_rounds_balls_are_read_only_once_it_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var history = new KenoTwentyOfEightyHistoryStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null((await history.ReadTableAsync(Ct)).Latest);

        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Small, 4_000, Ct);
        var open = await history.ReadTableAsync(Ct);
        Assert.Equal((round.Id, KenoTwentyOfEightyRoundStatus.Open, (TwentyOfEightyDraw?)null), (open.Latest!.Id, open.Latest.Status, open.Latest.Balls));
        Assert.Equal(round.OpensAt, open.FirstOpenedAt);

        // Closed, its balls drawn: the table, the round, the results and the player's bets tell none of them.
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, OneToTwenty, Ct);
        var closed = await history.ReadTableAsync(Ct);
        Assert.Equal((KenoTwentyOfEightyRoundStatus.Closed, (TwentyOfEightyDraw?)null), (closed.Latest!.Status, closed.Latest.Balls));
        Assert.Null(await history.ReadPublishedAsync(round.Id, Ct));
        Assert.Equal(0, (await history.ReadPublishedAsync(null, null, 0, 20, Ct)).Total);
        var pending = Assert.Single(await history.ReadBetsAsync(player.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), Ct));
        Assert.Equal((KenoTwentyOfEightyRoundStatus.Closed, (TwentyOfEightyDraw?)null, 0L, false), (pending.RoundStatus, pending.Balls, pending.Net, pending.Won));

        // Settled: published everywhere, the balls in the order they fell.
        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await history.ReadTableAsync(Ct);
        Assert.Equal(OneToTwenty, settled.Latest!.Balls!.Order);
        Assert.Equal(OneToTwenty, (await history.ReadPublishedAsync(round.Id, Ct))!.Balls!.Order);
        var (rounds, total) = await history.ReadPublishedAsync(null, null, 0, 20, Ct);
        Assert.Equal((1L, round.Id), (total, Assert.Single(rounds).Id));
        var won = Assert.Single(await history.ReadBetsAsync(player.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), Ct));
        Assert.Equal((true, 3_680L), (won.Won, won.Net));
    }

    [Fact]
    public async Task The_results_are_newest_first_and_a_day_is_vietnams()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var history = new KenoTwentyOfEightyHistoryStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.CloseAndSettleOnAsync(lease, round.Id, OneToTwenty, Ct);
            // Its end passed, as the next round's open asks.
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(73), Ct);
            ids.Add(round.Id);
        }

        var (page, total) = await history.ReadPublishedAsync(null, null, 1, 1, Ct);
        Assert.Equal((3L, ids[1]), (total, Assert.Single(page).Id));
        var newest = await history.ReadPublishedAsync(null, null, 0, 20, Ct);
        Assert.Equal([ids[2], ids[1], ids[0]], newest.Rounds.Select(round => round.Id));

        var today = Vietnam.BusinessDayOf(DateTimeOffset.UtcNow);
        Assert.Equal(3, (await history.ReadPublishedAsync(Vietnam.StartOf(today), Vietnam.StartOf(today.AddDays(1)), 0, 20, Ct)).Total);
        Assert.Equal(0, (await history.ReadPublishedAsync(Vietnam.StartOf(today.AddDays(-1)), Vietnam.StartOf(today), 0, 20, Ct)).Total);
    }

    /// <summary>
    /// A bet placed the second before Vietnam's midnight is that day's; one placed at midnight the next day's — whatever UTC's day is (17:00
    /// UTC). Each day its first and last bet and what it staked, newest first.
    /// </summary>
    [Fact]
    public async Task A_players_days_are_cut_at_vietnams_midnight_each_with_what_it_staked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var history = new KenoTwentyOfEightyHistoryStore(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var stranger = await world.Players.PlayerAsync(Funds, Ct);
        var late = (await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 1_000, Ct)).Bet!;
        var later = (await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Odd, 2_000, Ct)).Bet!;
        var next = (await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Gold, 4_000, Ct)).Bet!;
        await world.TakeAsync(round.Id, stranger, TwentyOfEightyBetType.Gold, 8_000, Ct);

        var day = new DateOnly(2026, 12, 14);
        var midnight = Vietnam.StartOf(day.AddDays(1));
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero), midnight);
        await world.PlaceAtAsync(late.Id, midnight.AddSeconds(-30), Ct);
        await world.PlaceAtAsync(later.Id, midnight.AddSeconds(-1), Ct);
        await world.PlaceAtAsync(next.Id, midnight, Ct);

        var days = await history.ReadBetDaysAsync(player.Id, BusinessCalendar.DefaultTimeZoneId, 0, 20, Ct);

        Assert.Equal(
            [(day.AddDays(1), midnight, midnight, 4_000L), (day, midnight.AddSeconds(-30), midnight.AddSeconds(-1), 3_000L)],
            days.Select(d => (d.Day, d.First, d.Last, d.Staked)));
        Assert.Equal([late.Id, later.Id], (await history.ReadBetsAsync(player.Id, Vietnam.StartOf(day), midnight, Ct)).Select(bet => bet.Bet.Id));
        Assert.Equal([next.Id], (await history.ReadBetsAsync(player.Id, midnight, Vietnam.StartOf(day.AddDays(2)), Ct)).Select(bet => bet.Bet.Id));
        Assert.Equal(day.AddDays(1), Assert.Single(await history.ReadBetDaysAsync(player.Id, BusinessCalendar.DefaultTimeZoneId, 0, 1, Ct)).Day);
        Assert.Equal(day, Assert.Single(await history.ReadBetDaysAsync(player.Id, BusinessCalendar.DefaultTimeZoneId, 1, 20, Ct)).Day);
    }
}

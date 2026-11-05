using Games.SunRong;
using Platform.GameHost.Games.SunRong;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.SunRong;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.SunRong;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sun Rồng's round driver over the real store (docs/THIET-KE-SUN-RONG.md §7.1, §8), in real time on a short schedule: a round closes on
/// the turn drawn at its close and settles on it; a host killed at each phase leaves no round hanging — closed by the next host when
/// that one held the lease at the close time, refunded when nobody did, settled (never refunded) once it turned; a drain with nobody
/// to take the lease refunds the round still taking bets.
/// </summary>
public sealed class SunRongDriverTests(PostgresFixture fixture)
{
    /// <summary>The wheel's turn, short; a round of about 3.5 s.</summary>
    private static readonly SunRongOptions Short = Options(TimeSpan.FromMilliseconds(1_500));

    /// <summary>Betting longer than a lease's lifetime: a host that takes over a dead one's lease is there before the close.</summary>
    private static readonly SunRongOptions LongBetting = Options(TimeSpan.FromSeconds(8));

    /// <summary>Betting far longer than a drain's wait for a successor.</summary>
    private static readonly SunRongOptions VeryLongBetting = Options(TimeSpan.FromSeconds(30));

    /// <summary>A Red segment (Games.SunRong.Wheel): Red returns 18 x the stake.</summary>
    private const int RedSegment = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_closes_on_the_turn_drawn_at_its_close_settles_on_it_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", Short);

        var round = await WaitAsync(world, r => r.Status == SunRongRoundStatus.Open);
        Assert.Null(round.Turn);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000), (Gem.White, 1_000)), Ct)).Taken);

        var settled = await WaitForEndAsync(world, round.Id, SunRongRoundStatus.Settled);
        Assert.Equal((RedSegment, Gem.Red, SunRongTurnSource.Wheel), (settled.Turn!.Spin.Segment, settled.Turn.Gem, settled.Turn.Source));
        Assert.True(settled.SettledAt >= settled.Times.Settles);
        Assert.Equal(100_000 - 11_000 + 180_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();

        await WaitAsync(world, r => r.Gn == round.Gn + 1);
    }

    [Fact]
    public async Task A_host_killed_while_betting_leaves_its_round_to_the_next_which_closes_and_settles_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", LongBetting);
        var round = await WaitAsync(world, r => r.Status == SunRongRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", LongBetting);

        var settled = await WaitForEndAsync(world, round.Id, SunRongRoundStatus.Settled);
        Assert.Equal(Gem.Red, settled.Turn!.Gem);
        Assert.Equal(100_000 - 10_000 + 180_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_host_killed_before_its_close_with_nobody_there_at_the_close_has_its_round_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", Short);
        var round = await WaitAsync(world, r => r.Status == SunRongRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);

        // The lease outlives the betting: whoever takes it next arrives after the close time.
        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", Short);

        var voided = await WaitForEndAsync(world, round.Id, SunRongRoundStatus.Voided);
        Assert.Null(voided.Turn);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await WaitAsync(world, r => r.Gn == round.Gn + 1);
    }

    /// <summary>🔴 A round that turned is never refunded: its result is in its row and the client saw it; the next host settles it.</summary>
    [Fact]
    public async Task A_host_killed_while_the_wheel_turns_has_its_round_settled_by_the_next_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", Short);
        var round = await WaitAsync(world, r => r.Status == SunRongRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);
        await WaitAsync(world, round.Id, r => r.Status == SunRongRoundStatus.Closed);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", Short);

        await WaitForEndAsync(world, round.Id, SunRongRoundStatus.Settled);
        Assert.Equal(100_000 - 10_000 + 180_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_drain_with_nobody_to_take_the_lease_refunds_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", VeryLongBetting);
        var round = await WaitAsync(world, r => r.Status == SunRongRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Green, 4_000)), Ct)).Taken);

        await driver.DrainAsync(Ct);

        var voided = await WaitForEndAsync(world, round.Id, SunRongRoundStatus.Voided);
        Assert.Null(voided.Turn);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    private static SunRongOptions Options(TimeSpan betting) => new(
        SunRongWorld.GameId,
        new RoundSchedule(betting, TimeSpan.FromMilliseconds(200), spin: TimeSpan.FromMilliseconds(300)),
        SunRongWorld.MinimumStake,
        SunRongWorld.MaximumStake);

    private static async Task KillAsync(SunRongDriver driver) => await driver.DisposeAsync();

    private static async Task<SunRongDriver> StartedAsync(SunRongWorld world, string host, SunRongOptions options)
    {
        var driver = new SunRongDriver(
            world.Store,
            options,
            new WheelOn(RedSegment),
            TimeProvider.System,
            SunRongMetrics.Unread,
            new RoundDriverHarness.DriverLog(host),
            host,
            RoundDriverHarness.Fast,
            new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<SunRongRoundRecord> WaitForEndAsync(SunRongWorld world, long roundId, SunRongRoundStatus status)
    {
        var ended = await WaitAsync(world, roundId, r => r.Status is SunRongRoundStatus.Settled or SunRongRoundStatus.Voided);
        Assert.Equal(status, ended.Status);
        return ended;
    }

    private static Task<SunRongRoundRecord> WaitAsync(SunRongWorld world, long roundId, Func<SunRongRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition);

    private static Task<SunRongRoundRecord> WaitAsync(SunRongWorld world, Func<SunRongRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition);

    private static async Task<SunRongRoundRecord> WaitOnAsync(Func<Task<SunRongRoundRecord?>> read, Func<SunRongRoundRecord, bool> condition)
    {
        SunRongRoundRecord? last = null;
        for (var look = 0; look < 1_600; look++)
        {
            last = await read();
            if (last is not null && condition(last))
            {
                return last;
            }

            await Task.Delay(25, Ct);
        }

        throw new InvalidOperationException($"The round did not get there: {last}.");
    }

    /// <summary>The wheel stops on the segment a test asks for; every other draw (the style, the slot's gems) a real one.</summary>
    internal sealed class WheelOn(int segment) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();

        public int NextBelow(int exclusiveMax) => exclusiveMax == Wheel.Segments ? segment : _others.NextBelow(exclusiveMax);
    }
}

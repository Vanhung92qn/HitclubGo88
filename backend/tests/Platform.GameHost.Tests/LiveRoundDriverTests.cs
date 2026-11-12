using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// A live game's round driver on real PostgreSQL (docs/THIET-KE-LIVE.md §5.7): with its lease it opens our round on the Dealer's,
/// closes it once its close has come, settles it on the Dealer's result — each by itself, turn after turn —, and its drain hands the
/// lease over and voids nothing. And the timing it lays rounds with, from <c>Live:Betting</c>, overridable per game, refused at
/// startup when it cannot be played under.
/// </summary>
public sealed class LiveRoundDriverTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_its_lease_the_driver_opens_closes_and_settles_a_round_by_itself_and_its_drain_hands_the_lease_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = new LiveRoundDriver(
            world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        var loops = driver.Start();

        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var round = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 7, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(alice, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(round!.Id, Ct, request)).Answers[request.RequestId].Fate);

        // Its close has come: closed by the driver. Then the Dealer's result: settled by the driver.
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        await world.DealerResultAsync(7, "A", Ct);
        driver.Wake();
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Settled });
        Assert.Equal(100_000 - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));

        await driver.DrainAsync(Ct);

        Assert.True(await db.ScalarAsync<bool>($"SELECT offered FROM game.lease WHERE game_id = {LiveWorld.GameId}"));
        Assert.All(loops, loop => Assert.True(loop.IsCompleted));
        Assert.Equal("3", await world.RoundAsync(round.Id, "status"));
    }

    /// <summary>
    /// A host that lets the drivers go before its drain runs — the test host's teardown, seen as "Drain participant LiveRoundDrivers
    /// failed" (ObjectDisposedException) after the merge of d1ffaadf: the drain after the disposal throws nothing. The shape of BanCaDesks.
    /// </summary>
    [Fact]
    public async Task Drained_after_they_were_disposed_the_drivers_throw_nothing()
    {
        var drivers = new LiveRoundDrivers([]);
        await drivers.StartAsync(Ct);
        await drivers.DisposeAsync();

        await drivers.DrainAsync(Ct);
        await drivers.DisposeAsync();
    }

    [Fact]
    public async Task A_second_host_drives_nothing_while_the_first_holds_the_lease_and_takes_over_once_it_is_handed_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        await using var first = new LiveRoundDriver(world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        await using var second = new LiveRoundDriver(world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-b", LeaseTiming.Production);
        first.Start();
        await UntilAsync(() => Task.FromResult(first.Lease), lease => lease is not null);
        second.Start();
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Null(second.Lease);

        await first.DrainAsync(Ct);

        var taken = await UntilAsync(() => Task.FromResult(second.Lease), lease => lease is not null);
        Assert.True(taken!.Epoch > 1);
        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        second.Wake();
        await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 7, Ct), r => r is { Status: LiveBetRoundStatus.Open });
    }

    [Fact]
    public void The_round_timing_is_the_owners_by_default_and_a_game_may_have_its_own()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["Live:Betting:Games:321:CloseMargin"] = "00:00:05",
            ["Live:Betting:Games:321:VoidAfter"] = "00:15:00",
        });

        Assert.Equal(new LiveRoundTiming(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(10)), options.TimingOf(305));
        Assert.Equal(new LiveRoundTiming(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15)), options.TimingOf(321));
    }

    [Theory]
    [InlineData("Live:Betting:CloseMargin", "-00:00:01")]
    [InlineData("Live:Betting:LeastWindow", "00:00:00")]
    [InlineData("Live:Betting:Games:324:VoidAfter", "00:00:30")]
    [InlineData("Live:Betting:Games:324:VoidAfter", "00:31:00")]
    [InlineData("Live:Betting:Games:316:CloseMargin", "00:00:03")]
    public void A_timing_that_cannot_be_played_under_stops_the_host_at_startup(string key, string value)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Bind(new Dictionary<string, string?> { [key] = value }));

        Assert.Contains("Live:Betting", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review of C2.6: a round whose settlement fails every time — here a win that would carry its player's main account past what the
    /// client counts exactly — is left where it stands, and holds none of its game's other rounds: the next Dealer round is still opened,
    /// closed and settled by the driver.
    /// </summary>
    [Fact]
    public async Task A_round_whose_settlement_fails_every_time_holds_none_of_its_games_other_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var rich = await world.Players.PlayerAsync(Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount - 9_000, Ct);
        await using var driver = new LiveRoundDriver(
            world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        var loops = driver.Start();

        await world.DealerOpensAsync(1, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var stuck = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 1, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(rich, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(stuck!.Id, Ct, request)).Answers[request.RequestId].Fate);
        await world.ShiftAsync(stuck.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(stuck.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        // 19,500 back would take the account 500 past 2^53 - 1: its settlement fails, every turn.
        await world.DealerResultAsync(1, "A", Ct);

        await world.DealerOpensAsync(2, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var next = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 2, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        await world.ShiftAsync(next!.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(next.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        await world.DealerResultAsync(2, "B", Ct);
        driver.Wake();
        await UntilAsync(() => world.Store.ReadRoundAsync(next.Id, Ct), r => r is { Status: LiveBetRoundStatus.Settled });

        await driver.DrainAsync(Ct);

        Assert.All(loops, loop => Assert.True(loop.IsCompleted));
        Assert.Equal("2", await world.RoundAsync(stuck.Id, "status"));
        Assert.Equal(Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount - 19_000, await world.BalanceAsync(rich.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(stuck.Id, Ct));
    }

    private static LiveBettingOptions Bind(Dictionary<string, string?> values) =>
        LiveBettingOptions.Bind(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    private static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        for (var waited = TimeSpan.Zero; ; waited += TimeSpan.FromMilliseconds(100))
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            Assert.True(waited < Patience, $"Waited {Patience}: still {value}.");
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }
    }
}

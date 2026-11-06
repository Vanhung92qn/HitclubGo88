using Games.Qilin;
using Platform.GameHost.Games.Qilin;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Qilin;

namespace Platform.GameHost.Tests;

/// <summary>
/// Kỳ Lân's round driver over the real store (docs/THIET-KE-QILIN.md §9), in real time on a short schedule: a round closes on the throw
/// drawn at its close and settles on it; a host killed at each phase leaves no round hanging — closed by the next host when that one held
/// the lease at the close time, refunded when nobody did, settled (never refunded) once it threw; a drain with nobody to take the lease
/// refunds the round still taking bets. The game's first round starts on tile 1, and the dice fall 2-3-4: tile 10, Lam and even.
/// </summary>
public sealed class QilinDriverTests(PostgresFixture fixture)
{
    /// <summary>A round of about 2 s.</summary>
    private static readonly QilinOptions Short = Options(TimeSpan.FromMilliseconds(1_500));

    /// <summary>Betting longer than a lease's lifetime: a host that takes over a dead one's lease is there before the close.</summary>
    private static readonly QilinOptions LongBetting = Options(TimeSpan.FromSeconds(8));

    /// <summary>Betting far longer than a drain's wait for a successor.</summary>
    private static readonly QilinOptions VeryLongBetting = Options(TimeSpan.FromSeconds(30));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_closes_on_the_throw_drawn_at_its_close_settles_on_it_and_the_next_opens_where_it_stopped()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", Short);

        var round = await WaitAsync(world, r => r.Status == QilinRoundStatus.Open);
        Assert.Null(round.Throw);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000), (Gate.Yellow, 1_000)), Ct)).Taken);

        var settled = await WaitForEndAsync(world, round.Id, QilinRoundStatus.Settled);
        Assert.Equal((new Dice(2, 3, 4), 10, QilinThrowSource.Dice), (settled.Throw!.Walk.Dice, settled.Throw.Walk.End, settled.Throw.Source));
        Assert.False(settled.Throw.PopsJackpot);
        Assert.True(settled.SettledAt >= settled.Times.Settles);
        Assert.Equal(100_000 - 11_000 + 30_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();

        var next = await WaitAsync(world, r => r.Gn == round.Gn + 1);
        Assert.Equal(10, next.StartPosition);
    }

    [Fact]
    public async Task A_host_killed_while_betting_leaves_its_round_to_the_next_which_closes_and_settles_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", LongBetting);
        var round = await WaitAsync(world, r => r.Status == QilinRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", LongBetting);

        var settled = await WaitForEndAsync(world, round.Id, QilinRoundStatus.Settled);
        Assert.Equal(10, settled.Throw!.Walk.End);
        Assert.Equal(100_000 - 10_000 + 30_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_host_killed_before_its_close_with_nobody_there_at_the_close_has_its_round_refunded_and_the_qilin_does_not_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", Short);
        var round = await WaitAsync(world, r => r.Status == QilinRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);

        // The lease outlives the betting: whoever takes it next arrives after the close time.
        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", Short);

        var voided = await WaitForEndAsync(world, round.Id, QilinRoundStatus.Voided);
        Assert.Null(voided.Throw);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var after = await WaitAsync(world, r => r.Gn == round.Gn + 1);
        Assert.Equal(round.StartPosition, after.StartPosition);
    }

    /// <summary>🔴 A round that threw is never refunded: its result is in its row and the client saw it; the next host settles it.</summary>
    [Fact]
    public async Task A_host_killed_while_the_qilin_walks_has_its_round_settled_by_the_next_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", Short);
        var round = await WaitAsync(world, r => r.Status == QilinRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);
        await WaitAsync(world, round.Id, r => r.Status == QilinRoundStatus.Closed);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", Short);

        await WaitForEndAsync(world, round.Id, QilinRoundStatus.Settled);
        Assert.Equal(100_000 - 10_000 + 30_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_drain_with_nobody_to_take_the_lease_refunds_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", VeryLongBetting);
        var round = await WaitAsync(world, r => r.Status == QilinRoundStatus.Open);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Odd, 4_000)), Ct)).Taken);

        await driver.DrainAsync(Ct);

        var voided = await WaitForEndAsync(world, round.Id, QilinRoundStatus.Voided);
        Assert.Null(voided.Throw);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    private static QilinOptions Options(TimeSpan betting) => new(
        QilinWorld.GameId,
        new RoundSchedule(betting, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(200), TimeSpan.Zero),
        QilinWorld.MinimumStake,
        QilinWorld.MaximumStake);

    private static async Task KillAsync(QilinDriver driver) => await driver.DisposeAsync();

    private static async Task<QilinDriver> StartedAsync(QilinWorld world, string host, QilinOptions options)
    {
        var driver = new QilinDriver(
            world.Store,
            options,
            new DiceFall(new Dice(2, 3, 4)),
            TimeProvider.System,
            QilinMetrics.Unread,
            new RoundDriverHarness.DriverLog(host),
            host,
            RoundDriverHarness.Fast,
            new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<QilinRoundRecord> WaitForEndAsync(QilinWorld world, long roundId, QilinRoundStatus status)
    {
        var ended = await WaitAsync(world, roundId, r => r.Status is QilinRoundStatus.Settled or QilinRoundStatus.Voided);
        Assert.Equal(status, ended.Status);
        return ended;
    }

    private static Task<QilinRoundRecord> WaitAsync(QilinWorld world, long roundId, Func<QilinRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition);

    private static Task<QilinRoundRecord> WaitAsync(QilinWorld world, Func<QilinRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition);

    private static async Task<QilinRoundRecord> WaitOnAsync(Func<Task<QilinRoundRecord?>> read, Func<QilinRoundRecord, bool> condition)
    {
        QilinRoundRecord? last = null;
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

    /// <summary>Every throw the dice a test asks for; the gems, a real ordinary draw.</summary>
    internal sealed class DiceFall(Dice dice) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();
        private int _die;

        public int NextBelow(int exclusiveMax) => exclusiveMax == Dice.Faces
            ? (Interlocked.Increment(ref _die) % 3) switch { 1 => dice.D1 - 1, 2 => dice.D2 - 1, _ => dice.D3 - 1 }
            : _others.NextBelow(exclusiveMax);
    }
}

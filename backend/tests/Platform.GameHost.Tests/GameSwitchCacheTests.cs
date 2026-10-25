using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// The host's view of the games' switches (<c>game.game_switch</c>), refreshed by its own loop OFF every narrator loop so a
/// narrator never awaits a database read to learn a game is closed (the P6 maintenance regression: a switch read on the
/// narrator loop stalled narration under background-lane contention). What a narrator reads here is synchronous, a couple
/// of seconds old at most, and errs toward OPEN until the cache is warm — so a host that just started never tells
/// maintenance on a stale round, and a database that is away never flips a live game closed.
/// </summary>
public sealed class GameSwitchCacheTests
{
    private const int Game = 100;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_game_never_read_is_not_known_and_reads_closed()
    {
        var cache = new GameSwitchCache(new FakeSwitches(), [Game], TimeProvider.System, NullLogger.Instance);

        // IsOpen is fail-CLOSED before the first read — right for a hold, which must not serve an unconfirmed game. A
        // narrator instead gates on Known && !IsOpen, so an unread game is taken as OPEN (never closed on a cold cache).
        Assert.False(cache.Known(Game));
        Assert.False(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_game_read_open_is_known_and_open()
    {
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], TimeProvider.System, NullLogger.Instance);

        await cache.ReadAsync(Ct);

        Assert.True(cache.Known(Game));
        Assert.True(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_game_read_closed_is_known_and_not_open()
    {
        var switches = new FakeSwitches { Open = false };
        var cache = new GameSwitchCache(switches, [Game], TimeProvider.System, NullLogger.Instance);

        await cache.ReadAsync(Ct);

        Assert.True(cache.Known(Game));
        Assert.False(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_failed_read_keeps_the_last_answer_and_never_flips_a_game_to_closed()
    {
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], TimeProvider.System, NullLogger.Instance);
        await cache.ReadAsync(Ct);
        Assert.True(cache.IsOpen(Game));

        // The database goes away: the read must not throw, and the last answer stands — a blip never closes a live game.
        switches.Fault = new TimeoutException("the database did not answer");
        await cache.ReadAsync(Ct);

        Assert.True(cache.Known(Game));
        Assert.True(cache.IsOpen(Game));
        Assert.True(switches.Reads >= 2);
    }

    [Fact]
    public async Task A_game_whose_every_read_failed_stays_unknown_so_a_narrator_takes_it_as_open()
    {
        var switches = new FakeSwitches { Fault = new TimeoutException("away from the start") };
        var cache = new GameSwitchCache(switches, [Game], TimeProvider.System, NullLogger.Instance);

        // Never warmed: the read swallows the fault, and the game stays unknown — the narrator's Known && !IsOpen gate
        // never closes it. Maintenance is told only once the cache has actually confirmed the game off.
        await cache.ReadAsync(Ct);

        Assert.False(cache.Known(Game));
        Assert.False(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_reopen_after_a_close_is_seen_on_the_next_read()
    {
        var switches = new FakeSwitches { Open = false };
        var cache = new GameSwitchCache(switches, [Game], TimeProvider.System, NullLogger.Instance);
        await cache.ReadAsync(Ct);
        Assert.False(cache.IsOpen(Game));

        switches.Open = true;
        await cache.ReadAsync(Ct);

        Assert.True(cache.IsOpen(Game));
    }

    [Fact]
    public void The_staleness_bound_is_two_seconds()
    {
        // Quoted in each narrator's commit message and docs/THIET-KE-BAO-TRI-GAME.md: a close is noticed within ~2 s plus
        // one read. If this period ever changes, that promise — and the docs — change with it.
        Assert.Equal(TimeSpan.FromSeconds(2), GameSwitchCache.Period);
    }

    /// <summary>An <see cref="IGameSwitches"/> the test drives: the switch's answer, or a fault to throw, by hand.</summary>
    private sealed class FakeSwitches : IGameSwitches
    {
        private int _reads;

        /// <summary>The switch's answer: true open, false closed, null for no row at all.</summary>
        public bool? Open { get; set; } = true;

        /// <summary>While set, a read throws it: a database that is away.</summary>
        public Exception? Fault { get; set; }

        public int Reads => Volatile.Read(ref _reads);

        public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            if (Fault is { } fault)
            {
                return Task.FromException<GameSwitchRow?>(fault);
            }

            return Task.FromResult<GameSwitchRow?>(
                Open is { } open ? new GameSwitchRow(gameId, open, DateTimeOffset.UnixEpoch, "test", null) : null);
        }
    }
}

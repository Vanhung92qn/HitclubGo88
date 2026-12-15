using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// The host's view of the games' switches (<c>game.game_switch</c>), refreshed by its own loop OFF every table's and narrator's
/// loop, so none of them awaits a database read to learn a game is closed. It answers twice. <see cref="GameSwitchCache.IsOpen"/>
/// is a GATE: closed until the switch was read open, and closed again once no read has answered for
/// <see cref="GameSwitchCache.StaleAfter"/> (CLAUDE.md rule 16: a brake that cannot be read is shut). <see cref="GameSwitchCache.ReadClosed"/>
/// is what a narrator tells a maintenance on: only a read that answered closed — never a host that just started, never a
/// database that is away.
/// </summary>
public sealed class GameSwitchCacheTests
{
    private const int Game = 100;
    private const int Other = 101;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FakeTimeProvider NewTime() => new(new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_game_never_read_is_closed_to_the_gate_and_no_narrator_tells_its_maintenance()
    {
        var switches = new FakeSwitches { Fault = new TimeoutException("away from the start") };
        var cache = new GameSwitchCache(switches, [Game], NewTime(), NullLogger.Instance);
        Assert.False(cache.IsOpen(Game));
        Assert.False(cache.ReadClosed(Game));

        // Every read fails: the gate stays shut, and still nothing was read closed.
        await cache.ReadAsync(Ct);
        await cache.ReadAsync(Ct);

        Assert.Equal(2, switches.Reads);
        Assert.False(cache.IsOpen(Game));
        Assert.False(cache.ReadClosed(Game));
    }

    [Fact]
    public async Task A_game_read_open_is_open_and_one_read_closed_or_without_a_row_is_closed_and_read_closed()
    {
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], NewTime(), NullLogger.Instance);
        await cache.ReadAsync(Ct);
        Assert.Equal((true, false), (cache.IsOpen(Game), cache.ReadClosed(Game)));

        switches.Open = false;
        await cache.ReadAsync(Ct);
        Assert.Equal((false, true), (cache.IsOpen(Game), cache.ReadClosed(Game)));

        // No row at all: a game that has none opens nothing.
        switches.Open = null;
        await cache.ReadAsync(Ct);
        Assert.Equal((false, true), (cache.IsOpen(Game), cache.ReadClosed(Game)));

        // Opened again: seen on the next read.
        switches.Open = true;
        await cache.ReadAsync(Ct);
        Assert.Equal((true, false), (cache.IsOpen(Game), cache.ReadClosed(Game)));
    }

    [Fact]
    public async Task An_open_game_whose_reads_fail_for_nine_seconds_is_open_for_eleven_is_closed_and_a_read_that_answers_opens_it()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], time, NullLogger.Instance);
        await cache.ReadAsync(Ct);

        // The database goes away: from this read on, every one fails, one a period.
        switches.Fault = new TimeoutException("the database did not answer");
        await cache.ReadAsync(Ct);
        for (var read = 0; read < 4; read++)
        {
            time.Advance(GameSwitchCache.Period);
            await cache.ReadAsync(Ct);
        }

        time.Advance(Second);
        Assert.True(cache.IsOpen(Game), "nine seconds of failed reads: the last answer stands");

        // Eleven: closed, with no read in between — the gate looks at the clock, not at the loop. Not READ closed, though.
        time.Advance(2 * Second);
        Assert.False(cache.IsOpen(Game));
        Assert.False(cache.ReadClosed(Game));

        // The database is back: the first read that answers opens the game at once.
        switches.Fault = null;
        await cache.ReadAsync(Ct);
        Assert.True(cache.IsOpen(Game));
        Assert.False(cache.ReadClosed(Game));
    }

    [Fact]
    public async Task A_read_slow_by_nine_seconds_that_answers_never_closes_the_game()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], time, NullLogger.Instance);
        await cache.ReadAsync(Ct);

        // The loop's pause, then a read that takes nine seconds: the last answer is eleven seconds old when it comes, but no read
        // was unanswered for more than nine — a slow database is no outage.
        time.Advance(GameSwitchCache.Period);
        switches.Hold();
        var pass = cache.ReadAsync(Ct);
        for (var second = 1; second <= 9; second++)
        {
            time.Advance(Second);
            Assert.True(cache.IsOpen(Game), $"{second} s into the read");
        }

        Assert.False(pass.IsCompleted);
        switches.Release();
        await pass;
        Assert.True(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_read_that_hangs_closes_every_game_of_its_pass_after_ten_seconds_and_its_answer_opens_them_again()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game, Other], time, NullLogger.Instance);
        await cache.ReadAsync(Ct);

        // The pass's first read never answers (a pool that hands out no connection): nothing fails, nothing is thrown.
        switches.Hold();
        var pass = cache.ReadAsync(Ct);
        time.Advance(9 * Second);
        Assert.Equal((true, true), (cache.IsOpen(Game), cache.IsOpen(Other)));

        // Both closed: the second game is not even asked yet, but what the host knew of it is in doubt all the same.
        time.Advance(2 * Second);
        Assert.Equal((false, false), (cache.IsOpen(Game), cache.IsOpen(Other)));
        Assert.Equal((false, false), (cache.ReadClosed(Game), cache.ReadClosed(Other)));
        Assert.False(pass.IsCompleted);

        switches.Release();
        await pass;
        Assert.Equal((true, true), (cache.IsOpen(Game), cache.IsOpen(Other)));
    }

    [Fact]
    public async Task Time_alone_closes_nothing_a_clock_that_jumps_while_every_read_answers_is_no_outage()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = true };
        var cache = new GameSwitchCache(switches, [Game], time, NullLogger.Instance);
        await cache.ReadAsync(Ct);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(cache.IsOpen(Game));

        await cache.ReadAsync(Ct);
        Assert.True(cache.IsOpen(Game));
    }

    [Fact]
    public async Task A_closed_game_whose_reads_fail_stays_closed_and_read_closed()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = false };
        var cache = new GameSwitchCache(switches, [Game], time, NullLogger.Instance);
        await cache.ReadAsync(Ct);

        switches.Fault = new TimeoutException("the database did not answer");
        for (var read = 0; read < 10; read++)
        {
            await cache.ReadAsync(Ct);
            time.Advance(GameSwitchCache.Period);
        }

        Assert.False(cache.IsOpen(Game));
        Assert.True(cache.ReadClosed(Game));
    }

    [Fact]
    public async Task An_outage_that_closes_an_open_game_is_warned_once_and_its_end_said_once()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = true };
        var log = new RecordingLogger();
        var cache = new GameSwitchCache(switches, [Game], time, log);
        await cache.ReadAsync(Ct);

        // Forty seconds of failed reads, one a period: ONE line says the game is closed for it.
        switches.Fault = new TimeoutException("the database did not answer");
        for (var read = 0; read < 20; read++)
        {
            await cache.ReadAsync(Ct);
            time.Advance(GameSwitchCache.Period);
        }

        Assert.False(cache.IsOpen(Game));
        Assert.Equal(1, Stale(log));
        Assert.Equal(0, ReadAgain(log));

        // Back: once.
        switches.Fault = null;
        await cache.ReadAsync(Ct);
        await cache.ReadAsync(Ct);
        Assert.Equal((1, 1), (Stale(log), ReadAgain(log)));

        // A second outage is warned again — once.
        switches.Fault = new TimeoutException("the database did not answer");
        for (var read = 0; read < 10; read++)
        {
            await cache.ReadAsync(Ct);
            time.Advance(GameSwitchCache.Period);
        }

        await cache.ReadAsync(Ct);
        Assert.Equal((2, 1), (Stale(log), ReadAgain(log)));
        Assert.All(log.Lines.Where(line => line.Line.Contains("is CLOSED on this host", StringComparison.Ordinal)),
            line => Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, line.Level));
    }

    [Fact]
    public async Task An_outage_of_a_game_read_closed_closes_nothing_and_warns_nothing()
    {
        var time = NewTime();
        var switches = new FakeSwitches { Open = false };
        var log = new RecordingLogger();
        var cache = new GameSwitchCache(switches, [Game], time, log);
        await cache.ReadAsync(Ct);

        switches.Fault = new TimeoutException("the database did not answer");
        for (var read = 0; read < 10; read++)
        {
            await cache.ReadAsync(Ct);
            time.Advance(GameSwitchCache.Period);
        }

        switches.Fault = null;
        await cache.ReadAsync(Ct);
        Assert.Equal((0, 0), (Stale(log), ReadAgain(log)));
        Assert.NotEmpty(log.Lines);
    }

    [Fact]
    public void The_period_is_two_seconds_and_the_bound_of_an_unanswered_read_ten_the_players_restrictions_own()
    {
        // Quoted in each narrator's commit message: a close is noticed within ~2 s plus one read. If this period ever changes,
        // that promise — and the docs — change with it.
        Assert.Equal(TimeSpan.FromSeconds(2), GameSwitchCache.Period);
        Assert.Equal(TimeSpan.FromSeconds(10), GameSwitchCache.StaleAfter);
        Assert.Equal(PlayerRestrictions.StaleAfter, GameSwitchCache.StaleAfter);
    }

    private static int Stale(RecordingLogger log) =>
        log.Lines.Count(line => line.Line.Contains($"switch of game {Game} has not been read", StringComparison.Ordinal));

    private static int ReadAgain(RecordingLogger log) =>
        log.Lines.Count(line => line.Line.Contains($"switch of game {Game} is read again", StringComparison.Ordinal));

    /// <summary>An <see cref="IGameSwitches"/> the test drives: the switch's answer, a fault to throw, or a read held unanswered.</summary>
    private sealed class FakeSwitches : IGameSwitches
    {
        private int _reads;
        private TaskCompletionSource? _held;

        /// <summary>The switch's answer: true open, false closed, null for no row at all.</summary>
        public bool? Open { get; set; } = true;

        /// <summary>While set, a read throws it: a database that is away.</summary>
        public Exception? Fault { get; set; }

        public int Reads => Volatile.Read(ref _reads);

        /// <summary>From now, a read waits — no answer, no fault — until <see cref="Release"/>.</summary>
        public void Hold() => _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release()
        {
            var held = _held;
            _held = null;
            held?.SetResult();
        }

        public async Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            if (_held is { } held)
            {
                await held.Task.WaitAsync(cancellationToken);
            }

            if (Fault is { } fault)
            {
                throw fault;
            }

            return Open is { } open ? new GameSwitchRow(gameId, open, DateTimeOffset.UnixEpoch, "test", null) : null;
        }
    }
}

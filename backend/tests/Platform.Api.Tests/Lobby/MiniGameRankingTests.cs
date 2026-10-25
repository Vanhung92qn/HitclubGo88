using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Api.Lobby;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Api.Tests.Lobby;

/// <summary>
/// The ranking each api process serves (docs/THIET-KE-P5.md §4.11): the whole business day, read at most once a minute
/// and at once when a new day begins, by one read at a time; a failed read serves the last one of the same day only, and
/// is remembered for a few seconds; each read adds the rounds settled since the last one (review P5.6, N-4).
/// </summary>
public sealed class MiniGameRankingTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 12:00 in Vietnam.
    private static readonly DateTimeOffset Noon = new(2026, 10, 9, 5, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<RankedPlayer> Winners = [new RankedPlayer("winner01", 2_940), new RankedPlayer("winner02", 960)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_ranking_is_read_for_the_whole_business_day_and_at_most_once_a_minute()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);

        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        clock.Advance(MiniGameRanking.Freshness - TimeSpan.FromSeconds(1));
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        Assert.Single(store.Reads);
        clock.Advance(TimeSpan.FromSeconds(1));
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);

        Assert.Equal(2, store.Reads.Count);
        // 00:00 to 24:00 in Vietnam, from the day's first round on.
        Assert.Equal(
            (new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 9, 17, 0, 0, TimeSpan.Zero), 0L, MiniGameRanking.RoundsPerRead),
            store.Reads[0]);
    }

    [Fact]
    public async Task A_new_business_day_is_read_at_once()
    {
        var clock = new Clock(new DateTimeOffset(2026, 10, 9, 16, 59, 50, TimeSpan.Zero));
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);

        clock.Advance(TimeSpan.FromSeconds(11));
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);

        Assert.Equal(2, store.Reads.Count);
        Assert.Equal(new DateTimeOffset(2026, 10, 9, 17, 0, 0, TimeSpan.Zero), store.Reads[1].From);
    }

    /// <summary>
    /// Review P5.6 round 2, NR-6: a request joined whatever read was in flight, whatever day that read was started for —
    /// at 00:00 in Vietnam the new day's first callers were answered with yesterday's ranking.
    /// </summary>
    [Fact]
    public async Task A_read_in_flight_at_midnight_is_not_the_answer_of_the_new_days_callers()
    {
        // 23:59:59 in Vietnam; a round settled a second ago, which Winners won.
        var clock = new Clock(new DateTimeOffset(2026, 10, 9, 16, 59, 59, TimeSpan.Zero));
        var store = WithWinners(clock);
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ranking = Ranking(store, clock);
        var yesterday = ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (store.Reads.Count == 0)
            {
                await Task.Delay(10, timeout.Token);
            }
        }

        // 00:00:01, the read of the day before still in flight.
        clock.Advance(TimeSpan.FromSeconds(2));
        var today = ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        store.Gate.SetResult();

        Assert.Equal(Winners, await yesterday);
        // Nobody has won anything today yet — and the new day was read for it, once.
        Assert.Empty(await today);
        Assert.Equal(
            [new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 9, 17, 0, 0, TimeSpan.Zero)],
            store.Reads.Select(read => read.From));
    }

    [Fact]
    public async Task A_failed_read_serves_the_last_ranking_of_the_same_day_and_fails_when_there_is_none()
    {
        // A freshness and a half before midnight in Vietnam (17:00 UTC): the next read is the same day's, the one after it not.
        var clock = new Clock(new DateTimeOffset(2026, 10, 9, 17, 0, 0, TimeSpan.Zero) - (MiniGameRanking.Freshness * 1.5));
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);

        store.Failing = true;
        clock.Advance(MiniGameRanking.Freshness);
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        // A new business day: yesterday's ranking is not today's.
        clock.Advance(MiniGameRanking.Freshness);
        await Assert.ThrowsAsync<TimeoutException>(() => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
    }

    [Fact]
    public async Task Requests_arriving_while_the_ranking_is_read_wait_for_that_one_read()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ranking = Ranking(store, clock);

        var waiting = Enumerable.Range(0, 3).Select(_ => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct)).ToArray();
        store.Gate.SetResult();
        var served = await Task.WhenAll(waiting);

        Assert.Single(store.Reads);
        Assert.All(served, top => Assert.Equal(Winners, top));
    }

    /// <summary>
    /// Review P5.6, N-4: a read that failed left nothing behind, so each request that had waited for it read again, one
    /// after the other — ten players behind a database that answers in 30 s waited up to 5 minutes under an overlay that
    /// has no deadline, and the database ran the query back to back.
    /// </summary>
    [Fact]
    public async Task A_read_that_failed_answers_the_requests_waiting_behind_it_and_those_of_the_next_seconds_without_another_read()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        clock.Advance(MiniGameRanking.Freshness);
        store.Failing = true;
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var waiting = Enumerable.Range(0, 3).Select(_ => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct)).ToArray();
        store.Gate.SetResult();
        var served = await Task.WhenAll(waiting);

        Assert.All(served, top => Assert.Equal(Winners, top));
        Assert.Equal(2, store.Reads.Count);
        clock.Advance(MiniGameRanking.FailureMemory - TimeSpan.FromSeconds(1));
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal(2, store.Reads.Count);
        clock.Advance(TimeSpan.FromSeconds(1));
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        Assert.Equal(3, store.Reads.Count);
    }

    [Fact]
    public async Task A_read_that_failed_with_no_ranking_of_the_day_fails_the_requests_behind_it_and_those_of_the_next_seconds_without_another_read()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        store.Failing = true;
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ranking = Ranking(store, clock);

        var waiting = Enumerable.Range(0, 3).Select(_ => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct)).ToArray();
        store.Gate.SetResult();
        foreach (var request in waiting)
        {
            await Assert.ThrowsAsync<TimeoutException>(() => request);
        }

        Assert.Single(store.Reads);
        clock.Advance(MiniGameRanking.FailureMemory - TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<TimeoutException>(() => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Single(store.Reads);
        store.Failing = false;
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal(2, store.Reads.Count);
    }

    /// <summary>A failure is the failure of its business day: the first request of the next day reads, whatever failed a second before.</summary>
    [Fact]
    public async Task A_failure_of_yesterday_does_not_answer_for_today()
    {
        var clock = new Clock(new DateTimeOffset(2026, 10, 9, 16, 59, 59, TimeSpan.Zero));
        var store = WithWinners(clock);
        store.Failing = true;
        var ranking = Ranking(store, clock);
        await Assert.ThrowsAsync<TimeoutException>(() => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));

        store.Failing = false;
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Empty(await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal(2, store.Reads.Count);
    }

    /// <summary>The read was the first request's: when its client went away, the read ended, and the next request began another.</summary>
    [Fact]
    public async Task A_request_that_gives_up_does_not_end_the_read_the_others_wait_for()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ranking = Ranking(store, clock);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var first = ranking.TopAsync(MiniGameRanking.TaiXiuName, gone.Token);
        var second = ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        store.Gate.SetResult();

        Assert.Equal(Winners, await second);
        Assert.Single(store.Reads);
    }

    /// <summary>The read was bounded by its caller's request alone — the role's statement timeout is 30 s, and the client's overlay has none.</summary>
    [Fact]
    public async Task The_read_has_a_deadline_of_its_own_past_it_the_request_is_served_as_by_a_read_that_failed()
    {
        var time = new FakeTimeProvider(Noon);
        var store = new Ranked();
        store.Settle(1, Noon.AddMinutes(-1), new PlayerNet(1, "winner01", 2_940), new PlayerNet(2, "winner02", 960));
        var ranking = new MiniGameRanking(store, Vietnam, time, NullLogger<MiniGameRanking>.Instance);
        await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        time.Advance(MiniGameRanking.Freshness);
        // A database that does not answer: the read waits on it for as long as it is let.
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var waiting = ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct);
        while (store.Reads.Count < 2)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1), Ct);
        }

        time.Advance(MiniGameRanking.ReadBudget - TimeSpan.FromMilliseconds(1));
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        Assert.False(waiting.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(Winners, await waiting.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        // The failure is remembered from the moment the read gave up.
        time.Advance(MiniGameRanking.FailureMemory - TimeSpan.FromSeconds(1));
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(2, store.Reads.Count);
    }

    /// <summary>
    /// Review P5.6, N-4: every read summed the whole business day's positions again — by the evening some four million
    /// rows a minute for each api process [estimate]. A read adds the rounds settled since the last one.
    /// </summary>
    [Fact]
    public async Task A_read_adds_the_rounds_settled_since_the_last_one_to_the_days_winnings()
    {
        var clock = new Clock(Noon);
        var store = new Ranked();
        store.Settle(41, Noon.AddMinutes(-2), new PlayerNet(1, "winner01", 2_940), new PlayerNet(2, "winner02", 960), new PlayerNet(3, "player03", -4_000));
        var ranking = Ranking(store, clock);
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));

        // The next round: winner02 overtakes, winner01 gives part of it back, and player03 wins back exactly what it lost —
        // level on the day, it does not rank.
        store.Settle(42, Noon.AddSeconds(30), new PlayerNet(2, "winner02", 3_000), new PlayerNet(1, "winner01", -940), new PlayerNet(3, "player03", 4_000));
        clock.Advance(MiniGameRanking.Freshness);

        Assert.Equal(
            [new RankedPlayer("winner02", 3_960), new RankedPlayer("winner01", 2_000)],
            await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal([0L, 41L], store.Reads.Select(read => read.AfterSid));

        // A minute in which no round was settled: asked above the same round, and the ranking stands.
        clock.Advance(MiniGameRanking.Freshness);
        Assert.Equal(
            [new RankedPlayer("winner02", 3_960), new RankedPlayer("winner01", 2_000)],
            await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal([0L, 41L, 42L], store.Reads.Select(read => read.AfterSid));
    }

    [Fact]
    public async Task A_new_business_day_starts_from_nothing_yesterdays_winnings_are_not_todays()
    {
        var clock = new Clock(new DateTimeOffset(2026, 10, 9, 16, 59, 50, TimeSpan.Zero));
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);
        Assert.Equal(Winners, await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));

        clock.Advance(TimeSpan.FromSeconds(11));
        store.Settle(2, clock.GetUtcNow(), new PlayerNet(2, "winner02", 100), new PlayerNet(1, "winner01", -100));

        Assert.Equal([new RankedPlayer("winner02", 100)], await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        Assert.Equal([0L, 0L], store.Reads.Select(read => read.AfterSid));
    }

    [Fact]
    public async Task The_ranking_is_the_ten_who_won_the_most_winners_only_and_level_players_by_the_older_first()
    {
        var clock = new Clock(Noon);
        var store = new Ranked();
        // Eleven winners — players 5 and 6 level at 600 — one who broke even and one who lost; the youngest first, so that
        // the order they are ranked in is not the order they were read in.
        store.Settle(7, Noon.AddMinutes(-1), [
            new PlayerNet(13, "player13", -50),
            new PlayerNet(12, "player12", 0),
            .. Enumerable.Range(1, 11).Reverse().Select(id => new PlayerNet(id, $"player{id:00}", id == 5 ? 600 : 100 * id))]);
        var ranking = Ranking(store, clock);

        Assert.Equal(
            [
                new RankedPlayer("player11", 1_100), new RankedPlayer("player10", 1_000), new RankedPlayer("player09", 900),
                new RankedPlayer("player08", 800), new RankedPlayer("player07", 700), new RankedPlayer("player05", 600),
                new RankedPlayer("player06", 600), new RankedPlayer("player04", 400), new RankedPlayer("player03", 300),
                new RankedPlayer("player02", 200),
            ],
            await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
    }

    /// <summary>
    /// A process that just started is a day behind: the day is read a bounded number of rounds a query, under the read's
    /// one deadline, and a query that fails does not undo those before it — or a day too long to read within the deadline
    /// would never be read at all.
    /// </summary>
    [Fact]
    public async Task A_day_behind_is_read_a_bounded_number_of_rounds_a_query_and_what_was_read_is_kept_when_a_later_query_fails()
    {
        var clock = new Clock(Noon);
        var store = new Ranked { FailingRead = 2 };
        const int Rounds = MiniGameRanking.RoundsPerRead * 2 + 50;
        for (var sid = 1; sid <= Rounds; sid++)
        {
            store.Settle(sid, Noon.AddMinutes(-1), new PlayerNet(1, "winner01", 10));
        }

        var ranking = Ranking(store, clock);
        await Assert.ThrowsAsync<TimeoutException>(() => ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        clock.Advance(MiniGameRanking.FailureMemory);

        Assert.Equal([new RankedPlayer("winner01", 10 * Rounds)], await ranking.TopAsync(MiniGameRanking.TaiXiuName, Ct));
        // The first hundred rounds were read once: the read after the failure went on above them.
        Assert.Equal(
            [0L, MiniGameRanking.RoundsPerRead, MiniGameRanking.RoundsPerRead, MiniGameRanking.RoundsPerRead * 2],
            store.Reads.Select(read => read.AfterSid));
    }

    [Fact]
    public async Task A_minigame_without_a_ranking_yet_is_answered_empty_without_a_read()
    {
        var clock = new Clock(Noon);
        var store = WithWinners(clock);
        var ranking = Ranking(store, clock);

        Assert.Empty(await ranking.TopAsync("Xóc Đĩa", Ct));
        Assert.Empty(store.Reads);
    }

    private static MiniGameRanking Ranking(Ranked store, Clock clock) =>
        new(store, Vietnam, clock, NullLogger<MiniGameRanking>.Instance);

    /// <summary>A store with one round, settled a second before <paramref name="clock"/>'s time, that <see cref="Winners"/> won.</summary>
    private static Ranked WithWinners(Clock clock)
    {
        var store = new Ranked();
        store.Settle(1, clock.GetUtcNow().AddSeconds(-1), new PlayerNet(1, "winner01", 2_940), new PlayerNet(2, "winner02", 960));
        return store;
    }

    /// <summary>Settled rounds, read as the database reads them: those of the window above a session number, the oldest first.</summary>
    private sealed class Ranked : ITaiXiuRanking
    {
        /// <summary>More reads than any test makes: a caller that asks the same thing without end is stopped, not waited for.</summary>
        private const int MaxReads = 50;

        private readonly List<(long Sid, DateTimeOffset SettledAt, PlayerNet[] Players)> _rounds = [];
        private readonly List<(DateTimeOffset From, DateTimeOffset To, long AfterSid, int MaxRounds)> _reads = [];

        public IReadOnlyList<(DateTimeOffset From, DateTimeOffset To, long AfterSid, int MaxRounds)> Reads
        {
            get
            {
                lock (_reads)
                {
                    return [.. _reads];
                }
            }
        }

        public bool Failing { get; set; }

        /// <summary>The read of this number — 1 is the first — fails, whatever <see cref="Failing"/> says.</summary>
        public int? FailingRead { get; init; }

        public TaskCompletionSource? Gate { get; set; }

        public void Settle(long sid, DateTimeOffset settledAt, params PlayerNet[] players)
        {
            lock (_reads)
            {
                _rounds.Add((sid, settledAt, players));
            }
        }

        public async Task<RankingDelta> ReadNetWinningsAsync(
            DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken)
        {
            int read;
            PlayerNet[][] added;
            long lastSid;
            lock (_reads)
            {
                _reads.Add((settledFrom, settledUntil, afterSid, maxRounds));
                read = _reads.Count;
                if (read > MaxReads)
                {
                    throw new InvalidOperationException("The ranking is read without end.");
                }
                var rounds = _rounds
                    .Where(round => round.SettledAt >= settledFrom && round.SettledAt < settledUntil && round.Sid > afterSid)
                    .OrderBy(round => round.Sid)
                    .Take(maxRounds)
                    .ToArray();
                added = [.. rounds.Select(round => round.Players)];
                lastSid = rounds.Length == 0 ? afterSid : rounds[^1].Sid;
            }

            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (Failing || FailingRead == read)
            {
                throw new TimeoutException("The database did not answer.");
            }

            return new RankingDelta(
                [.. added.SelectMany(players => players)
                    .GroupBy(player => player.PlayerId)
                    .Select(player => new PlayerNet(player.Key, player.Last().DisplayName, player.Sum(round => round.Net)))],
                lastSid,
                added.Length);
        }
    }

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}

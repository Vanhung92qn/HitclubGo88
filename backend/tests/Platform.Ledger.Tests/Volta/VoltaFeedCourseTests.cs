using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Volta;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// What a feed connection does with the provider's matches (docs/THIET-KE-VOLTA.md §B.5.4), over the frames it really sent: a match without
/// its result opens the mirror's round once, closing at the match's start; its result settles it once with what the rules read; what the
/// pages show is written when it changes; the feed's last frame at most every 10 s; a display write that fails never stops the mirror.
/// </summary>
public sealed class VoltaFeedCourseTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 3, 12, 11, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<VoltaFeedEvent> Classic(string moment) => VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData(moment));

    private static async Task PlayAsync(VoltaFeedCourse course, FakeTimeProvider time, params string[] moments)
    {
        foreach (var moment in moments)
        {
            await course.FrameAsync("https://player.example", Ct);
            foreach (var match in Classic(moment))
            {
                await course.MatchAsync(match, Ct);
            }

            time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task A_match_opens_once_closing_at_its_start_and_settles_once_with_what_the_rules_read()
    {
        var time = new FakeTimeProvider(Now);
        var rounds = new Rounds();
        var course = new VoltaFeedCourse(313, rounds, new Matches(), time, NullLogger.Instance);

        await PlayAsync(course, time, "pre", "pre", "live", "live", "result", "result");

        var open = Assert.Single(rounds.Opened);
        Assert.Equal((313, VoltaGoldenFrames.ClassicMatch), (open.GameId, open.SessionId));
        Assert.Equal(Now, open.BetOpenAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 3, 12, 45, TimeSpan.Zero), open.BetCloseAt);
        Assert.Null(open.TimeBet);
        Assert.Equal("Portugal – England", open.Dealer);
        var settled = Assert.Single(rounds.Settled);
        Assert.Equal((313, VoltaGoldenFrames.ClassicMatch, "Portugal\tEngland\t0\t1"), (settled.GameId, settled.SessionId, settled.Raw));
    }

    [Fact]
    public async Task What_the_pages_show_is_written_when_it_changes_and_the_last_frame_at_most_every_ten_seconds()
    {
        var time = new FakeTimeProvider(Now);
        var matches = new Matches();
        var course = new VoltaFeedCourse(313, new Rounds(), matches, time, NullLogger.Instance);

        await PlayAsync(course, time, "pre", "pre", "pre", "live", "live", "result", "result");

        // Three different sightings: before the start, with the clip, with the result (finish and result code).
        Assert.Equal(3, matches.Recorded.Count);
        Assert.Null(matches.Recorded[0].VideoLink);
        Assert.NotNull(matches.Recorded[1].VideoLink);
        Assert.NotNull(matches.Recorded[2].FinishesAt);
        Assert.NotNull(matches.Recorded[2].ResultCode);
        Assert.Equal(1, matches.Frames);
        Assert.Equal(1, matches.Sweeps);

        time.Advance(VoltaFeedCourse.FrameEvery);
        await course.FrameAsync(null, Ct);
        Assert.Equal(2, matches.Frames);
        Assert.Equal(1, matches.Sweeps);
    }

    [Fact]
    public async Task A_display_write_that_fails_never_stops_the_mirror()
    {
        var time = new FakeTimeProvider(Now);
        var rounds = new Rounds();
        var course = new VoltaFeedCourse(313, rounds, new Matches { Fails = true }, time, NullLogger.Instance);

        await PlayAsync(course, time, "pre", "live", "result");

        Assert.Single(rounds.Opened);
        Assert.Single(rounds.Settled);
    }

    [Fact]
    public async Task Without_a_sink_the_monitors_feed_still_opens_and_settles()
    {
        var time = new FakeTimeProvider(Now);
        var rounds = new Rounds();
        var course = new VoltaFeedCourse(313, rounds, null, time, NullLogger.Instance);

        await PlayAsync(course, time, "pre", "result");

        Assert.Single(rounds.Opened);
        Assert.Single(rounds.Settled);
    }

    [Fact]
    public async Task A_result_whose_teams_cannot_be_written_is_not_settled()
    {
        var rounds = new Rounds();
        var course = new VoltaFeedCourse(313, rounds, null, new FakeTimeProvider(Now), NullLogger.Instance);

        await course.MatchAsync(new VoltaFeedEvent(7, "Na\tpoli", "Tottenham", Now, Now, 1, null, null, null, null, null, null), Ct);

        Assert.Empty(rounds.Settled);
    }

    [Fact]
    public async Task Volta_S_settles_its_match_and_writes_its_jackpot_when_it_changes()
    {
        var time = new FakeTimeProvider(Now);
        var rounds = new Rounds();
        var matches = new Matches();
        var course = new VoltaFeedCourse(325, rounds, matches, time, NullLogger.Instance);

        foreach (var moment in new[] { "active", "jackpot", "jackpot", "finished", "live", "settled" })
        {
            using var frame = JsonDocument.Parse(VoltaGoldenFrames.Balance(moment));
            if (VoltaFeedFrames.ReadBalanceJackpot(frame.RootElement) is { } jackpot)
            {
                await course.JackpotAsync(jackpot, Ct);
            }

            foreach (var match in VoltaFeedFrames.ReadBalanceSession(frame.RootElement))
            {
                await course.MatchAsync(match, Ct);
            }
        }

        Assert.Equal(new DateTimeOffset(2026, 11, 18, 3, 12, 4, TimeSpan.Zero), Assert.Single(rounds.Opened).BetCloseAt);
        Assert.Equal("Manchester City\tParis Saint Germain\t1\t0", Assert.Single(rounds.Settled).Raw);
        Assert.Equal(1, matches.Jackpots);
    }

    private sealed record Open(int GameId, long SessionId, DateTimeOffset? BetOpenAt, DateTimeOffset? BetCloseAt, int? TimeBet, string? Dealer);

    private sealed record Settle(int GameId, long SessionId, string Raw);

    private sealed class Rounds : ILiveRoundStore
    {
        public List<Open> Opened { get; } = [];

        public List<Settle> Settled { get; } = [];

        public Task OpenAsync(int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet,
            bool isJackpot, string? dealerName, CancellationToken cancellationToken)
        {
            Opened.Add(new Open(gameId, sessionId, betOpenAt, betCloseAt, timeBet, dealerName));
            return Task.CompletedTask;
        }

        public Task<LiveSettleOutcome> SettleAsync(int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult,
            string? jackpotRaw, bool isJackpot, DateTimeOffset resultAt, CancellationToken cancellationToken)
        {
            Settled.Add(new Settle(gameId, sessionId, resultRaw));
            return Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
        }
    }

    private sealed class Matches : IVoltaMatchSink
    {
        public bool Fails { get; init; }

        public List<VoltaMatchSighting> Recorded { get; } = [];

        public int Frames { get; private set; }

        public int Jackpots { get; private set; }

        public int Sweeps { get; private set; }

        public Task RecordMatchAsync(VoltaMatchSighting match, CancellationToken cancellationToken)
        {
            Recorded.Add(match);
            return Fails ? Task.FromException(new InvalidOperationException("display down")) : Task.CompletedTask;
        }

        public Task RecordFrameAsync(short gameId, string? videoBase, CancellationToken cancellationToken)
        {
            Frames++;
            return Fails ? Task.FromException(new InvalidOperationException("display down")) : Task.CompletedTask;
        }

        public Task RecordJackpotAsync(short gameId, long amount, string slots, bool won, CancellationToken cancellationToken)
        {
            Jackpots++;
            return Task.CompletedTask;
        }

        public Task<int> SweepAsync(TimeSpan keep, CancellationToken cancellationToken)
        {
            Sweeps++;
            return Fails ? Task.FromException<int>(new InvalidOperationException("display down")) : Task.FromResult(0);
        }
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// Tài Xỉu's week in memory (<see cref="TaiXiuRankingWeek"/>): an ask reads the rounds above the last one it has, a day gone by is read no
/// more, the week is its days summed, and a database that does not answer shows the last board.
/// </summary>
public sealed class TaiXiuRankingWeekTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>A Wednesday, noon in Vietnam: its week has two days gone by.</summary>
    private static readonly DateTimeOffset Noon = new(2026, 12, 16, 12, 0, 0, TimeSpan.FromHours(7));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ask_reads_the_new_rounds_alone_and_a_day_gone_by_never_again()
    {
        var clock = new Clock(Noon);
        var store = new Rounds();
        store.Settle(1, Noon.AddDays(-2), new PlayerNet(1, "one", 100));
        store.Settle(2, Noon.AddDays(-1), new PlayerNet(1, "one", -30), new PlayerNet(2, "two", 50));
        store.Settle(3, Noon.AddMinutes(-5), new PlayerNet(2, "two", 7));
        store.Settle(4, Noon.AddDays(-3), new PlayerNet(3, "three", 9_999)); // Sunday: the week before.
        var week = Week(store, clock);

        Assert.Equal([(1L, 70L), (2L, 57L)], Nets(await week.NetsAsync(week: true, Ct)));
        Assert.Equal([(2L, 7L)], Nets(await week.NetsAsync(week: false, Ct)));

        store.Reads.Clear();
        store.Settle(5, Noon.AddMinutes(-1), new PlayerNet(1, "one, renamed", 3));
        var today = await week.NetsAsync(week: false, Ct);
        Assert.Equal([(1L, 3L), (2L, 7L)], Nets(today));
        Assert.Equal("one, renamed", today[1].DisplayName);
        Assert.Equal([(1L, 73L), (2L, 57L)], Nets(await week.NetsAsync(week: true, Ct)));

        // Two asks: today above the round last added each time, Monday and Tuesday not once.
        Assert.Equal([(Calendar.StartOf(Calendar.BusinessDayOf(Noon)), 3L), (Calendar.StartOf(Calendar.BusinessDayOf(Noon)), 5L)], store.Reads);
    }

    [Fact]
    public async Task Past_midnight_the_day_begins_anew_and_yesterdays_last_rounds_still_count_until_it_closes()
    {
        var midnight = Calendar.StartOf(Calendar.BusinessDayOf(Noon).AddDays(1));
        var clock = new Clock(midnight.AddSeconds(-30));
        var store = new Rounds();
        store.Settle(1, midnight.AddMinutes(-1), new PlayerNet(1, "one", 100));
        var week = Week(store, clock);
        Assert.Equal([(1L, 100L)], Nets(await week.NetsAsync(week: false, Ct)));

        // The day's last round, committed as the next day began.
        store.Settle(2, midnight.AddSeconds(-1), new PlayerNet(1, "one", 20));
        clock.Now = midnight.AddSeconds(5);
        Assert.Empty(await week.NetsAsync(week: false, Ct));
        Assert.Equal([(1L, 120L)], Nets(await week.NetsAsync(week: true, Ct)));

        // And on Monday the week begins anew.
        clock.Now = Calendar.StartOf(BusinessCalendar.WeekStartOf(Calendar.BusinessDayOf(Noon)).AddDays(7)).AddMinutes(1);
        Assert.Empty(await week.NetsAsync(week: true, Ct));
    }

    [Fact]
    public async Task A_read_that_fails_shows_the_last_board_and_loses_no_round_and_without_a_board_the_ask_fails()
    {
        var clock = new Clock(Noon);
        var store = new Rounds { Failing = true };
        store.Settle(1, Noon.AddMinutes(-5), new PlayerNet(1, "one", 100));
        var week = Week(store, clock);
        await Assert.ThrowsAsync<TimeoutException>(() => week.NetsAsync(week: true, Ct));

        store.Failing = false;
        clock.Now += TaiXiuRankingWeek.FailureMemory;
        Assert.Equal([(1L, 100L)], Nets(await week.NetsAsync(week: true, Ct)));

        // Today's new round is added, then Tuesday's read fails: the board stays as it was, and the next read shows the round.
        clock.Now = Noon.AddDays(1).AddHours(-12).AddMinutes(1);
        Assert.Equal([(1L, 100L)], Nets(await week.NetsAsync(week: true, Ct)));
        store.Settle(2, clock.Now, new PlayerNet(1, "one", 5));
        store.FailAfter = 1;
        Assert.Equal([(1L, 100L)], Nets(await week.NetsAsync(week: true, Ct)));
        clock.Now += TaiXiuRankingWeek.FailureMemory;
        Assert.Equal([(1L, 105L)], Nets(await week.NetsAsync(week: true, Ct)));
    }

    private static TaiXiuRankingWeek Week(Rounds store, Clock clock) => new(store, Calendar, clock, NullLogger<TaiXiuRankingWeek>.Instance);

    private static List<(long, long)> Nets(IReadOnlyDictionary<long, PlayerNet> nets) =>
        [.. nets.Values.OrderBy(player => player.PlayerId).Select(player => (player.PlayerId, player.Net))];

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Settled rounds, read as the database reads them: those of the window above a session number, the oldest first.</summary>
    private sealed class Rounds : ITaiXiuRanking
    {
        private readonly List<(long Sid, DateTimeOffset SettledAt, PlayerNet[] Players)> _rounds = [];

        public List<(DateTimeOffset From, long AfterSid)> Reads { get; } = [];

        public bool Failing { get; set; }

        /// <summary>Reads that still answer before one fails, once.</summary>
        public int? FailAfter { get; set; }

        public void Settle(long sid, DateTimeOffset settledAt, params PlayerNet[] players) => _rounds.Add((sid, settledAt, players));

        public Task<RankingDelta> ReadNetWinningsAsync(
            DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken)
        {
            Reads.Add((settledFrom, afterSid));
            if (Failing || FailAfter == 0)
            {
                FailAfter = null;
                throw new TimeoutException("The database did not answer.");
            }

            FailAfter--;
            var rounds = _rounds.Where(round => round.SettledAt >= settledFrom && round.SettledAt < settledUntil && round.Sid > afterSid)
                .OrderBy(round => round.Sid).Take(maxRounds).ToList();
            return Task.FromResult(new RankingDelta([.. rounds.SelectMany(round => round.Players)], rounds.Count == 0 ? afterSid : rounds[^1].Sid, rounds.Count));
        }
    }
}

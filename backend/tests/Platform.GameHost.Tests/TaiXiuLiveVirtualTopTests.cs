using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's winners board as its virtual top fills it (docs/THIET-KE-TAI-XIU-LIVE.md §15): what each racer has won as the day goes by, the day's
/// leader within the owner's range, and the board the real winners and the racers make together. Pure: no host, no database.
/// </summary>
public sealed class TaiXiuLiveVirtualTopTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DateOnly Day = new(2026, 11, 13);

    private static readonly IReadOnlyList<TaiXiuLiveRacer> Racers =
    [
        new(101, "Tuấn Anh", 640_000_000, 1.0),
        new(102, "Bé Na", 300_000_000, 0.6),
        new(103, "Long Vũ", 150_000_000, 1.6),
    ];

    /// <summary>The owner's range (2026-11-13): the day's leader ends it between 200 and 800 million.</summary>
    [Fact]
    public void The_days_leader_ends_between_two_and_eight_hundred_million()
    {
        Assert.Equal(200_000_000, TaiXiuLiveVirtualTop.LeastLeaderTotal);
        Assert.Equal(800_000_000, TaiXiuLiveVirtualTop.MostLeaderTotal);
        Assert.Equal(20, TaiXiuLiveVirtualTop.Racers);
    }

    /// <summary>
    /// Nobody has won anything as the day opens; as it goes, each racer's amount rises toward its total at its own pace, in whole thousands, a
    /// little off it minute by minute; at its end each stands about at its total. Best first, ties by id.
    /// </summary>
    [Fact]
    public void A_racer_climbs_to_its_total_as_the_day_goes()
    {
        Assert.Empty(TaiXiuLiveVirtualTop.Standings(Day, Racers, 0, 0));

        var noon = TaiXiuLiveVirtualTop.Standings(Day, Racers, 0.4, 720);
        var evening = TaiXiuLiveVirtualTop.Standings(Day, Racers, 0.8, 1_200);
        var end = TaiXiuLiveVirtualTop.Standings(Day, Racers, 1, 1_439);
        foreach (var standings in new[] { noon, evening, end })
        {
            Assert.Equal(standings.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId), standings);
            Assert.All(standings, winner => Assert.Equal(0, winner.Amount % 1_000));
        }

        foreach (var racer in Racers)
        {
            var atEnd = Assert.Single(end, winner => winner.PlayerId == racer.PlayerId).Amount;
            Assert.InRange(atEnd, racer.Total * 0.96, racer.Total * 1.04);
            Assert.True(noon.Single(winner => winner.PlayerId == racer.PlayerId).Amount < atEnd);
        }

        // A late racer (pace 1.6) has less of its total by noon than an early one (pace 0.6).
        double ShareAtNoon(long id) => noon.Single(winner => winner.PlayerId == id).Amount / (double)Racers.Single(racer => racer.PlayerId == id).Total;
        Assert.True(ShareAtNoon(103) < ShareAtNoon(102));
        Assert.Equal(TaiXiuLiveVirtualTop.Standings(Day, Racers, 0.4, 720), noon);
    }

    /// <summary>
    /// The board: the real winners (the core's) and the racers together, by amount, ties by id, its rows at most; a real player keeps its real
    /// amount, and stands above every racer when it won more.
    /// </summary>
    [Fact]
    public void The_board_puts_the_real_winners_among_the_racers_by_amount()
    {
        IReadOnlyList<LiveWinner> real = [new(7, "an", 900_000_000), new(8, "bình", 50_000_000)];
        var racers = TaiXiuLiveVirtualTop.Standings(Day, Racers, 1, 1_439);
        var board = TaiXiuLiveVirtualTop.Ranked(real, racers, 10);

        Assert.Equal(5, board.Count);
        Assert.Equal(real[0], board[0]);
        Assert.Equal(real[1], board[^1]);
        Assert.Equal(board.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId), board);
        Assert.Equal(2, TaiXiuLiveVirtualTop.Ranked(real, racers, 2).Count);
        Assert.Equal(real, TaiXiuLiveVirtualTop.Ranked(real, [], 10));
        Assert.Equal(racers, TaiXiuLiveVirtualTop.Ranked([], racers, 10));
    }

    /// <summary>The share of the business day gone by: 0 at its start, 1 at its end, rising, and faster in the evening than at dawn (the audience's curve).</summary>
    [Fact]
    public void The_day_goes_by_as_its_audience_does()
    {
        var start = Calendar.StartOf(Day);
        var end = Calendar.StartOf(Day.AddDays(1));
        Assert.Equal(0, TaiXiuLiveVirtualTop.DayShare(start, end, start, Calendar.TimeZone));
        Assert.Equal(1, TaiXiuLiveVirtualTop.DayShare(start, end, end, Calendar.TimeZone));

        var shares = Enumerable.Range(0, 25).Select(hour => TaiXiuLiveVirtualTop.DayShare(start, end, start.AddHours(hour), Calendar.TimeZone)).ToList();
        Assert.Equal(shares.Order(), shares);
        var dawn = shares[5] - shares[4];
        var evening = shares[22] - shares[21];
        Assert.True(evening > dawn * 2, $"{dawn} at dawn, {evening} in the evening");
    }
}

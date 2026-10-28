using System.Text.Json;
using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// The draw on now as Lô Đề Nhanh's /time-left tells it (docs/HOP-DONG-LO-DE.md §2.3–2.4; LDSTController.ts:732-753,
/// LDSTLiveResult.ts:185-279): from the stream's draws as the database has them, each case written out WHOLE as the client
/// reads it. Expected texts come from the contract, never from the code under test.
/// </summary>
public sealed class LoDeSieuTocTimeLeftTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly DateOnly Day = new(2026, 10, 28);

    private static readonly LoDeSieuTocStream Minute = LoDeSieuTocOptions.Production.Streams[0];

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    /// <summary>Draw 754 of the one-minute stream: 12:34 at Ho Chi Minh City, its reveal over at 12:34:18.</summary>
    private static readonly DateTimeOffset Close754 = new(2026, 10, 28, 12, 34, 0, TimeSpan.FromHours(7));

    private const string Sheet754 =
        """{"times":"202610280754","special":"74175","prize1":"18190","prize2":["62731","30468"],"prize3":["95839","63573","61608","11741","53427","95088"],"prize4":["4748","4683","0750","5861"],"prize5":["5728","8517","1385","6152","3575","1561"],"prize6":["001","997","249"],"prize7":["58","30","05","41"]}""";

    [Fact]
    public void While_a_draw_takes_tickets_the_client_is_told_status_0_its_key_and_the_seconds_to_its_close_rounded_up()
    {
        var view = new LoDeStreamView(
            Close754 + TimeSpan.FromSeconds(41.2),
            Draw(755, LoDeDrawStatus.Open),
            [Draw(754, LoDeDrawStatus.Settled, LoDeWorld.North28Oct2026)]);

        Assert.Equal(
            $$"""{"status":0,"timeleft":19,"current":"20261028-0754","next":"20261028-0755","last":["20261028-0754"],"result":[{{Sheet754}}]}""",
            Text(view));
    }

    [Fact]
    public void In_the_reveal_window_the_client_is_told_status_1_the_drawn_draw_as_current_and_its_sheet_as_result_0()
    {
        // Half a second after the close: the machine shows draw 754 for the window's 17.5 s left; 755 already takes tickets.
        var view = new LoDeStreamView(
            Close754 + TimeSpan.FromSeconds(0.5),
            Draw(755, LoDeDrawStatus.Open),
            [Draw(754, LoDeDrawStatus.Closed, LoDeWorld.North28Oct2026), Draw(753, LoDeDrawStatus.Settled, LoDeWorld.North28Oct2026)]);

        Assert.Equal(
            $$"""{"status":1,"timeleft":18,"current":"20261028-0754","next":"20261028-0755","last":["20261028-0754","20261028-0753"],"result":[{{Sheet754}},{{Sheet754.Replace("0754", "0753", StringComparison.Ordinal)}}]}""",
            Text(view));
    }

    [Fact]
    public void A_draw_past_its_close_and_not_drawn_yet_is_status_0_with_no_time_left_never_a_reveal_without_a_sheet()
    {
        // The driver is late: 755 is still open a second after its close. The client asks again every half second.
        var view = new LoDeStreamView(
            Close754 + TimeSpan.FromSeconds(61),
            Draw(755, LoDeDrawStatus.Open),
            [Draw(754, LoDeDrawStatus.Settled, LoDeWorld.North28Oct2026)]);

        var told = TimeLeft(view);

        Assert.Equal(0, told.Status);
        Assert.Equal(0, told.TimeLeftSeconds);
        Assert.Equal("20261028-0755", told.Next);
        Assert.Equal("20261028-0754", told.Current);
    }

    [Fact]
    public void A_closed_draw_past_its_reveal_window_is_no_reveal_any_more_even_before_it_is_settled()
    {
        var view = new LoDeStreamView(
            Close754 + TimeSpan.FromSeconds(18),
            Draw(755, LoDeDrawStatus.Open),
            [Draw(754, LoDeDrawStatus.Closed, LoDeWorld.North28Oct2026)]);

        var told = TimeLeft(view);

        Assert.Equal(0, told.Status);
        Assert.Equal(42, told.TimeLeftSeconds);
        Assert.Equal("20261028-0754", told.Current);
    }

    [Fact]
    public void With_no_draw_open_the_next_is_the_one_the_schedule_has_open_now_and_with_none_drawn_current_is_empty()
    {
        // A game closed by its switch, or a driver not there yet: no draw at all, at 12:34:10 — draw 755 closes at 12:35.
        var view = new LoDeStreamView(Close754 + TimeSpan.FromSeconds(10), null, []);

        Assert.Equal(
            """{"status":0,"timeleft":50,"current":"","next":"20261028-0755","last":[],"result":[]}""",
            Text(view));
    }

    [Fact]
    public void The_day_s_last_draw_is_followed_by_the_next_day_s_first()
    {
        // 23:59:30 with nothing open: the 1,440th draw of the 28th closes at midnight.
        var view = new LoDeStreamView(new DateTimeOffset(2026, 10, 28, 23, 59, 30, TimeSpan.FromHours(7)), null, []);

        var told = TimeLeft(view);

        Assert.Equal("20261028-1440", told.Next);
        Assert.Equal(30, told.TimeLeftSeconds);
    }

    private static LoDeSieuTocRest.TimeLeft TimeLeft(LoDeStreamView view) => LoDeSieuTocRest.TimeLeftOf(view, Minute, Calendar);

    private static string Text(LoDeStreamView view) => JsonSerializer.Serialize(TimeLeft(view), Json);

    /// <summary>Draw <paramref name="sequence"/> of the one-minute stream on <see cref="Day"/>, as its row would be in that status.</summary>
    private static LoDeDrawRecord Draw(int sequence, LoDeDrawStatus status, PrizeSheet? sheet = null)
    {
        var closes = Close754 + TimeSpan.FromMinutes(sequence - 754);
        return new LoDeDrawRecord(
            sequence,
            LoDeSieuTocOptions.GameId,
            "60",
            DrawStreamSchedule.KeyOf(Day, sequence),
            Day,
            Region.North,
            status,
            closes - TimeSpan.FromMinutes(1),
            closes,
            closes + TimeSpan.FromSeconds(18),
            status == LoDeDrawStatus.Open ? null : closes,
            status == LoDeDrawStatus.Settled ? closes + TimeSpan.FromSeconds(18) : null,
            null,
            sheet,
            sheet is null ? null : LoDeSheetSource.Drawn,
            sheet is null ? null : closes);
    }
}

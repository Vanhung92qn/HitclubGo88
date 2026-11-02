using System.IO.Compression;
using System.Text;
using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The two live feeds' readers and what the live box makes of them (docs/THIET-KE-LO-DE.md §5.2), on the three draws of
/// 31 October 2026 as they were captured (Pages/2026-10-31-live-*.gz: each message of xskt's feed and each change of Minh Ngọc's
/// script with the time it came, their sha256 beside them, and the sheets kept that day): replayed in order, the box shows only
/// numbers of the sheet, in their own cells, growing, and the whole sheet at the end.
/// </summary>
public sealed class LoDeLiveReaderTests
{
    private static readonly DateOnly Day = new(2026, 10, 31);

    public static TheoryData<Region, string> Regions => new()
    {
        { Region.South, "nam" },
        { Region.Central, "trung" },
        { Region.North, "bac" },
    };

    [Theory]
    [MemberData(nameof(Regions))]
    public void A_captured_draw_replayed_shows_only_its_sheet_s_numbers_growing_to_the_whole_sheet(Region region, string file)
    {
        var sheets = KeptSheets(region);
        Assert.NotEmpty(sheets);
        var drawing = Drawing();
        var messages = Lines($"live-xskt-{file}.log").Select(line => (Line: line, Xskt: true))
            .Concat(Lines($"live-minhngoc-{file}.log").Select(line => (Line: line, Xskt: false)))
            .OrderBy(entry => entry.Line[..6], StringComparer.Ordinal)
            .ToList();
        // The North, one station, is the shortest: 87.
        Assert.True(messages.Count > 80, $"{messages.Count} messages");

        var shown = new Dictionary<string, int>(StringComparer.Ordinal);
        var steps = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (var (line, xskt) in messages)
        {
            var text = line[7..];
            if (xskt)
            {
                drawing.TakeXskt(Day, XsktLiveReader.Read(region, text));
            }
            else
            {
                drawing.TakeMinhNgoc(Day, MinhNgocLiveReader.Read(region, text));
            }

            foreach (var (station, board) in drawing.BoardsOf(Day))
            {
                var sheet = sheets[station];
                foreach (var tier in sheet.Layout.Tiers)
                {
                    var numbers = board.NumbersOf(tier.Prize);
                    Assert.Equal(sheet.NumbersOf(tier.Prize).Take(numbers.Count), numbers);
                }

                Assert.True(board.Count >= shown.GetValueOrDefault(station), $"{station} went back at {line[..6]}");
                shown[station] = board.Count;
                if (!steps.TryGetValue(station, out var seen))
                {
                    steps[station] = seen = [];
                }

                seen.Add(board.Count);
            }
        }

        foreach (var (station, sheet) in sheets)
        {
            Assert.Equal(sheet.Layout.Positions, shown.GetValueOrDefault(station));
            // It really came number by number: every count on the way, give or take what a reading every few seconds skips.
            Assert.True(steps[station].Count >= sheet.Layout.Positions / 2, $"{station}: {steps[station].Count} steps");
        }
    }

    [Fact]
    public void Xskt_cuts_a_station_s_digits_into_its_numbers_in_the_order_they_are_drawn()
    {
        var sheets = XsktLiveReader.Read(Region.South, """{"kqxs":"HCM,LA,BP,HG:3972500791559;9|54414;2||70938592311947662995999404549897656933543;36"}""");

        Assert.Equal(["binhphuoc", "haugiang", "longan", "tphcm"], sheets.Keys.Order(StringComparer.Ordinal));
        var hcm = sheets["tphcm"];
        Assert.Equal<string?>(["39"], hcm.Numbers[Prize.Eighth]);
        Assert.Equal<string?>(["725"], hcm.Numbers[Prize.Seventh]);
        Assert.Equal<string?>(["0079", "1559", null], hcm.Numbers[Prize.Sixth]);
        Assert.Equal<string?>([null], hcm.Numbers[Prize.Special]);
        Assert.All(sheets["binhphuoc"].Numbers.Values, numbers => Assert.All(numbers, Assert.Null));
        Assert.Equal<string?>(["70"], sheets["haugiang"].Numbers[Prize.Eighth]);
        Assert.Equal<string?>(["99404", "54989", "76569", "33543", null, null, null], sheets["haugiang"].Numbers[Prize.Fourth]);
    }

    [Theory]
    [InlineData("""{"kqxs":"HCM,LA,BP,HG:39725;2|54414;2"}""")]
    [InlineData("""{"kqxs":"HCM:39x25;2"}""")]
    [InlineData("""{"kqxs":"3972500"}""")]
    [InlineData("""{"other":"HCM:39725;2"}""")]
    [InlineData("""{"kqxs":"HCM:1234567890123456789012345678901234567890123456789012345678901234567890123456789012345;2"}""")]
    [InlineData("not json")]
    public void An_xskt_message_that_lost_its_shape_gives_nothing(string message) =>
        Assert.ThrowsAny<Exception>(() => XsktLiveReader.Read(Region.South, message));

    [Fact]
    public void Xskt_a_station_it_does_not_know_is_not_shown_and_the_others_still_are()
    {
        var sheets = XsktLiveReader.Read(Region.South, """{"kqxs":"XXX,HCM:39;0|39;0"}""");

        Assert.Equal(["tphcm"], sheets.Keys);
    }

    [Fact]
    public void Xskt_reads_the_north_from_the_first_prize_down_past_its_lot_codes_to_the_special()
    {
        const string AllSeven = "583483736403797576448120458908109240911444428404007706764777086342951683645979355032084663274778533146";

        var drawing = XsktLiveReader.Read(Region.North, """{"kqxs":"5834837364037;15"}""")[LiveStations.North];
        Assert.Equal<string?>(["58348"], drawing.Numbers[Prize.First]);
        Assert.Equal<string?>(["37364", null], drawing.Numbers[Prize.Second]);
        Assert.Equal<string?>([null], drawing.Numbers[Prize.Special]);

        // The day's lot codes follow the seventh prize: they are text, and no number.
        var codes = XsktLiveReader.Read(Region.North, $$"""{"kqxs":"{{AllSeven}}3KP 6KP 8KP;102"}""")[LiveStations.North];
        Assert.Equal<string?>(["78", "53", "31", "46"], codes.Numbers[Prize.Seventh]);
        Assert.Equal<string?>([null], codes.Numbers[Prize.Special]);

        var whole = XsktLiveReader.Read(Region.North, $$"""{"kqxs":"{{AllSeven}}3 6 8 9 10 13 (KP)-28457;123"}""")[LiveStations.North];
        Assert.Equal<string?>(["28457"], whole.Numbers[Prize.Special]);
        Assert.Equal<string?>(["78", "53", "31", "46"], whole.Numbers[Prize.Seventh]);
    }

    [Fact]
    public void Xskt_the_north_s_holiday_shows_nothing()
    {
        Assert.Empty(XsktLiveReader.Read(Region.North, """{"kqxs":"-1"}"""));
    }

    [Theory]
    [InlineData("""{"kqxs":"58348x;5"}""")]
    [InlineData("""{"kqxs":"58348-28457;5"}""")]
    [InlineData("""{"kqxs":"HCM,LA:39;2|54;2"}""")]
    public void An_xskt_north_message_that_lost_its_shape_gives_nothing(string message) =>
        Assert.ThrowsAny<Exception>(() => XsktLiveReader.Read(Region.North, message));

    [Fact]
    public void Minh_ngoc_reads_the_north_under_whatever_number_the_day_gives_it()
    {
        var sheets = MinhNgocLiveReader.Read(
            Region.North,
            """kqxs.mb={run:1,tinh:"50",ntime:1793444471,delay:1000,kq:{50:{lv:"****-****-****-****-****-****",7:["**","**","**","**"],6:["***","***","***"],5:["8634","++++","****","****","****","****"],4:["4040","0770","6764","7770"],3:["57644","81204","58908","10924","09114","44428"],2:["37364","03797"],1:"58348",0:"*****"}},dt:{d6x36:{run:1,kq:["02","07","24","29","30","34"]},d123:{run:1,kq:["4","61","701"]},dtt4:{run:1,kq:["2245"]},d6x55:{run:1,kq:{id:8,g:["*","*","*","*","*","*","*"]}}}};""");

        var north = Assert.Single(sheets);
        Assert.Equal(LiveStations.North, north.Key);
        Assert.Equal<string?>(["58348"], north.Value.Numbers[Prize.First]);
        Assert.Equal<string?>(["8634", null, null, null, null, null], north.Value.Numbers[Prize.Fifth]);
        Assert.Equal<string?>([null], north.Value.Numbers[Prize.Special]);
    }

    [Fact]
    public void Minh_ngoc_shows_a_number_only_when_every_digit_of_it_is_drawn()
    {
        var sheets = MinhNgocLiveReader.Read(
            Region.South,
            """kqxs.mn={run:1,tinh:"1,21,99",ntime:1793437322,delay:1500,kq:{1:{lv:"10E7",8:"39",7:"725",6:["0079","1559","++++"],5:"****",4:["*****","*****","*****","*****","*****","*****","*****"],3:["*****","*****"],2:"*****",1:"*****",0:"******"},21:{lv:"10K5-N26",8:"78",7:"165",6:["6298","1511","9824"],5:"7175",4:["13992","34434","5999+","*****","*****","*****","*****"],3:["*****","*****"],2:"*****",1:"*****",0:"******"},99:{lv:"X",8:"11"}}};""");

        Assert.Equal(["binhphuoc", "tphcm"], sheets.Keys.Order(StringComparer.Ordinal));
        Assert.Equal<string?>(["0079", "1559", null], sheets["tphcm"].Numbers[Prize.Sixth]);
        Assert.Equal<string?>([null], sheets["tphcm"].Numbers[Prize.Fifth]);
        Assert.Equal<string?>(["13992", "34434", null, null, null, null, null], sheets["binhphuoc"].Numbers[Prize.Fourth]);
    }

    [Fact]
    public void Minh_ngoc_gives_no_sheet_while_no_draw_runs_even_with_a_board_in_its_script()
    {
        Assert.Empty(MinhNgocLiveReader.Read(Region.South, """kqxs.mn={run:0,tinh:"1,19,21,20",ntime:1793437322,delay:5001};"""));
        Assert.Empty(MinhNgocLiveReader.Read(Region.South, """kqxs.mn={run:0,tinh:"1",ntime:1,delay:5001,kq:{1:{lv:"10E7",8:"39"}}};"""));
    }

    [Theory]
    [InlineData("""kqxs.mt={run:0,tinh:"1",ntime:1,delay:5001};""")]
    [InlineData("""<html>an error page</html>""")]
    [InlineData("""kqxs.mn={run:1,tinh:"1",kq:{1:{8:39}}""")]
    [InlineData("""kqxs.mn={run:1,tinh:"1",kq:{x:{8:"39"}}};""")]
    public void A_minh_ngoc_script_that_is_not_its_region_s_or_lost_its_shape_gives_nothing(string script) =>
        Assert.ThrowsAny<Exception>(() => MinhNgocLiveReader.Read(Region.South, script));

    [Fact]
    public void The_box_shows_of_a_prize_only_what_both_feeds_have_the_same_from_the_left()
    {
        var one = Sheet(("39"), ["0079", "1559", "2765"], ["87562", "89307", "08723"]);
        var other = Sheet(("39"), ["0079", "1558", "2765"], ["87562", null, "08723"]);

        var board = LiveBoard.Of(one, other)!;

        Assert.Equal(["39"], board.NumbersOf(Prize.Eighth));
        // They differ on the second: nothing after it, though the two agree again on the third.
        Assert.Equal(["0079"], board.NumbersOf(Prize.Sixth));
        // One has not the second yet: no gap, or the third would land in the second's cell.
        Assert.Equal(["87562"], board.NumbersOf(Prize.Fourth));
        Assert.Empty(board.NumbersOf(Prize.Special));
        Assert.Equal(3, board.Count);
    }

    [Fact]
    public void The_box_shows_nothing_of_a_station_until_both_feeds_have_a_number_of_it()
    {
        var drawing = Drawing();
        var none = Sheet(null, [null, null, null], [null, null, null]);
        var some = Sheet("39", [null, null, null], [null, null, null]);

        Assert.Null(LiveBoard.Of(none, some));
        Assert.Null(LiveBoard.Of(some, none));

        drawing.TakeXskt(Day, new Dictionary<string, LiveSheet> { ["tphcm"] = some });
        Assert.Empty(drawing.BoardsOf(Day));
        drawing.TakeMinhNgoc(Day, new Dictionary<string, LiveSheet> { ["longan"] = some });
        Assert.Empty(drawing.BoardsOf(Day));
        drawing.TakeMinhNgoc(Day, new Dictionary<string, LiveSheet> { ["tphcm"] = some });
        Assert.Equal(["tphcm"], drawing.BoardsOf(Day).Keys);
    }

    [Fact]
    public void A_board_shown_stays_when_a_feed_resets_and_is_not_another_day_s()
    {
        var drawing = Drawing();
        var sheet = new Dictionary<string, LiveSheet> { ["tphcm"] = Sheet("39", ["0079", null, null], [null, null, null]) };
        drawing.TakeXskt(Day, sheet);
        drawing.TakeMinhNgoc(Day, sheet);
        Assert.Equal(2, drawing.BoardsOf(Day)["tphcm"].Count);

        // Minh Ngọc's script goes back to run:0 while xskt's stays: what both showed is still shown.
        drawing.TakeMinhNgoc(Day, new Dictionary<string, LiveSheet>());
        Assert.Equal(2, drawing.BoardsOf(Day)["tphcm"].Count);
        Assert.Empty(drawing.BoardsOf(Day.AddDays(1)));

        // A new day starts empty: yesterday's numbers are not today's, whichever feed still shows them.
        drawing.TakeXskt(Day.AddDays(1), sheet);
        Assert.Empty(drawing.BoardsOf(Day.AddDays(1)));
        Assert.Empty(drawing.BoardsOf(Day));
    }

    [Fact]
    public void A_board_shown_does_not_give_way_to_one_with_fewer_numbers_and_does_to_one_with_more()
    {
        var drawing = Drawing();
        var two = new Dictionary<string, LiveSheet> { ["tphcm"] = Sheet("39", ["0079", null, null], [null, null, null]) };
        var one = new Dictionary<string, LiveSheet> { ["tphcm"] = Sheet("39", [null, null, null], [null, null, null]) };
        var three = new Dictionary<string, LiveSheet> { ["tphcm"] = Sheet("39", ["0079", "1559", null], [null, null, null]) };
        drawing.TakeXskt(Day, two);
        drawing.TakeMinhNgoc(Day, two);

        // A feed that comes back behind what was shown (a reconnection, a stale copy) takes no number off the box.
        drawing.TakeMinhNgoc(Day, one);
        Assert.Equal(["0079"], drawing.BoardsOf(Day)["tphcm"].NumbersOf(Prize.Sixth));

        drawing.TakeXskt(Day, three);
        drawing.TakeMinhNgoc(Day, three);
        Assert.Equal(["0079", "1559"], drawing.BoardsOf(Day)["tphcm"].NumbersOf(Prize.Sixth));
    }

    private static LiveSheet Sheet(string? eighth, string?[] sixth, string?[] fourth) =>
        LiveSheet.Of(SheetLayout.CentralAndSouth, (tier, k) => tier.Prize switch
        {
            Prize.Eighth => eighth,
            Prize.Sixth => sixth[k],
            Prize.Fourth => k < fourth.Length ? fourth[k] : null,
            _ => null,
        });

    private static LoDeLiveDrawing Drawing() => new(
        new LoDeLiveDrawingTests.ScriptedFeeds(),
        LoDeClassicOptions.Production,
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System,
        NullLogger<LoDeLiveDrawing>.Instance);

    /// <summary>The day's kept sheets of a region, as game.lode_sheet has them: "code|region|n1,n2,…", from the special down.</summary>
    private static Dictionary<string, PrizeSheet> KeptSheets(Region region)
    {
        var sheets = new Dictionary<string, PrizeSheet>(StringComparer.Ordinal);
        foreach (var line in Lines("sheets.txt"))
        {
            var parts = line.Split('|');
            if (parts[1] == ((int)region).ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                sheets[parts[0]] = new PrizeSheet(SheetLayout.Of(region), parts[2].Split(','));
            }
        }

        return sheets;
    }

    private static string[] Lines(string name)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "LoDe", "Classic", "Pages", "2026-10-31-" + name + ".gz"));
        using var unzipped = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(unzipped, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}

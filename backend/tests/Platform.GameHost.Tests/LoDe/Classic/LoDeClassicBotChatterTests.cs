using System.Globalization;
using System.Text.RegularExpressions;
using Games.LoDe;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The crowd's names in Lô Đề's chat room (LoDeClassicBotChatter; docs/THIET-KE-LO-DE.md §19): only the names the bot layer
/// gives game 302 as its guests at the moment talk, within the room's lines a minute; their calls name the stations on sale,
/// never three digits on a southern one; a kept sheet is read with its station named; nobody talks with the chat off. Ten
/// simulated minutes of a Thursday afternoon, every second a tick.
/// </summary>
public sealed class LoDeClassicBotChatterTests
{
    private const short Game = LoDeClassicOptions.GameId;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<LoDeCrowdName> Crowd =
        [.. Enumerable.Range(0, 3_000).Select(i => new LoDeCrowdName(7_000 + i, "crowd" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static readonly CrowdUses Uses = CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"{CrowdUses.UsesKey}:{Game}:Guests:Size"] = "40",
            [$"{CrowdUses.UsesKey}:{Game}:Guests:StayMinutes"] = "15",
        })
        .Build());

    // 16:30 in Hồ Chí Minh City, Thursday 29 October 2026: the South's sale over, the Central's and the North's on.
    private static readonly DateTimeOffset Afternoon = new(2026, 10, 29, 9, 30, 0, TimeSpan.Zero);

    private static readonly DateOnly Thursday = new(2026, 10, 29);

    // The North daily; Bình Định and Tây Ninh on Thursdays, as V132's calendar has them.
    private static readonly LoDeStation North = Station("mienbac", "Miền Bắc", Region.North, 1, 2, 3, 4, 5, 6, 7);
    private static readonly LoDeStation BinhDinh = Station("binhdinh", "Bình Định", Region.Central, 4);
    private static readonly LoDeStation TayNinh = Station("tayninh", "Tây Ninh", Region.South, 4);

    /// <summary>Tây Ninh's sheet of 29 October 2026 as published (special 375284).</summary>
    private static readonly PrizeSheet TayNinhSheet = new(
        SheetLayout.CentralAndSouth,
        ["375284", "26571", "10417", "49657", "19614", "67466", "13899", "69424", "37310", "02825", "28924", "19895", "1293", "0969", "9301", "9684", "009", "84"]);

    [Fact]
    public void Only_the_names_in_the_room_talk_within_the_rooms_lines_a_minute()
    {
        var told = Run(chat: true, perMinute: 10, TimeSpan.FromMinutes(10), [Sale(BinhDinh, 17, 0), Sale(North, 18, 0)]);

        Assert.True(told.Count >= 30, $"{told.Count} lines in ten minutes");
        Assert.True(told.Count <= (10 * 10) + 5, $"{told.Count} lines in ten minutes");
        for (var from = Afternoon; from < Afternoon.AddMinutes(9); from = from.AddSeconds(30))
        {
            var minute = told.Count(line => line.At >= from && line.At < from.AddMinutes(1));
            Assert.True(minute <= 10 + 5, $"{minute} lines in the minute from {from:HH:mm:ss}");
        }

        // Each line's speaker is one of 302's guests at that moment, by CrowdNames — a name in one place at a time.
        var identities = Crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt)).ToList();
        var names = Crowd.ToDictionary(name => name.PlayerId, name => name.DisplayName);
        Assert.All(told, line =>
        {
            var inRoom = CrowdNames.InUse(identities, Game, CrowdUseKind.Guests, line.At, Uses, Calendar).Select(identity => names[identity.Id]);
            Assert.Contains(line.FromUser, inRoom);
            Assert.InRange(line.Text.Length, 1, LoDeChatComposer.MaxLength);
            // Lô Đề's words: no stream of minutes, as Lô Đề Nhanh's room speaks of.
            Assert.DoesNotMatch(@"\b[135]p\b", line.Text.ToLowerInvariant());
        });
        Assert.Contains(told, line => line.Text.Contains("Bình Định", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Nobody_talks_with_the_chat_off_or_with_no_line_a_minute()
    {
        Assert.Empty(Run(chat: false, perMinute: 10, TimeSpan.FromMinutes(5), [Sale(North, 18, 0)]));
        Assert.Empty(Run(chat: true, perMinute: 0, TimeSpan.FromMinutes(5), [Sale(North, 18, 0)]));
    }

    [Fact]
    public void A_southern_station_is_never_called_three_digits_and_a_station_whose_sale_ended_is_not_called()
    {
        var told = Run(chat: true, perMinute: 60, TimeSpan.FromMinutes(10), [Sale(TayNinh, 17, 0), Sale(BinhDinh, 16, 0)]);

        Assert.Contains(told, line => line.Text.Contains("Tây Ninh", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(told, line => Regex.IsMatch(line.Text.ToLowerInvariant(), "(3|ba) càng"));
        // Bình Định's sale ended at 16:00, before the ten minutes began.
        Assert.DoesNotContain(told, line => line.Text.Contains("Bình Định", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_kept_sheet_is_read_by_the_room_its_station_named_its_numbers_the_sheets()
    {
        var told = Run(chat: true, perMinute: 60, TimeSpan.FromMinutes(10), [Sale(TayNinh, 17, 0)], kept: (TayNinh, TayNinhSheet));

        var special = TayNinhSheet.Special;
        (string Pattern, string Expected)[] readings =
        [
            (@"đề về (\d{2})", special[^2..]),
            (@"đb về (\d{2})", special[^2..]),
            (@"đặc biệt (\d{6})", special),
            (@"đầu (\d) đuôi (\d)", $"{special[^2]}{special[^1]}"),
            (@"3 càng (\d{3})", special[^3..]),
        ];
        var read = 0;
        foreach (var (_, _, text) in told)
        {
            foreach (var (pattern, expected) in readings)
            {
                if (Regex.Match(text.ToLowerInvariant(), pattern) is { Success: true } match)
                {
                    Assert.Equal(expected, string.Concat(match.Groups.Values.Skip(1).Select(group => group.Value)));
                    read++;
                }
            }
        }

        Assert.True(read > 0, "no line read the kept sheet in ten minutes");
    }

    [Fact]
    public void The_stations_on_sale_are_today_s_until_their_cutoff_then_the_next_day_s()
    {
        IReadOnlyList<LoDeStation> stations = [North, BinhDinh, TayNinh, Station("vinhlong", "Vĩnh Long", Region.South, 5)];
        var game = LoDeClassicOptions.Production;

        // 16:30: the South's sale over (16:00), the Central's (17:00) and the North's (18:00) on.
        Assert.Equal(["binhdinh", "mienbac"], LoDeClassicBotChatterLoop.OnSale(game, Calendar, stations, Thursday, Afternoon).Select(sale => sale.Station.Code).Order(StringComparer.Ordinal));
        // 18:30: today's sale over, Friday's on — the North's and Vĩnh Long's.
        var friday = LoDeClassicBotChatterLoop.OnSale(game, Calendar, stations, Thursday, Afternoon.AddHours(2));
        Assert.Equal(["mienbac", "vinhlong"], friday.Select(sale => sale.Station.Code).Order(StringComparer.Ordinal));
        Assert.All(friday, sale => Assert.Equal(Thursday.AddDays(1), sale.Day));
    }

    // The chatter over `length` from 16:30: a tick every second with `onSale`; the `kept` sheet (if any) told kept every half
    // minute from the first minute on — each telling a reading's chance, so that the test sees the room read it.
    private static List<(DateTimeOffset At, string FromUser, string Text)> Run(
        bool chat, int perMinute, TimeSpan length, IReadOnlyList<SaleStation> onSale, (LoDeStation Station, PrizeSheet Sheet)? kept = null)
    {
        var options = LoDeClassicBotOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [LoDeClassicBotOptions.ChatEnabledKey] = chat ? "true" : "false",
                [LoDeClassicBotOptions.ChatPerMinuteKey] = perMinute.ToString(CultureInfo.InvariantCulture),
            })
            .Build());
        var told = new List<(DateTimeOffset At, string FromUser, string Text)>();
        var now = Afternoon;
        var chatter = new LoDeClassicBotChatter((fromUser, text) => told.Add((now, fromUser, text)), options, Calendar, Uses, new Random(302));
        chatter.Know(Crowd);
        for (; now < Afternoon + length; now = now.AddSeconds(1))
        {
            if (kept is { } sheet && now >= Afternoon.AddMinutes(1) && (now - Afternoon).TotalSeconds % 30 == 0)
            {
                chatter.Kept(sheet.Station, Thursday, sheet.Sheet, now);
            }

            chatter.Tick(now, onSale);
        }

        return told;
    }

    // A station's draw of Thursday on sale until hh:mm, Hồ Chí Minh City's time.
    private static SaleStation Sale(LoDeStation station, int hour, int minute) =>
        new(station, Thursday, Calendar.StartOf(Thursday) + new TimeSpan(hour, minute, 0));

    private static LoDeStation Station(string code, string name, Region region, params int[] weekdays) =>
        new(code, name, region, weekdays.ToHashSet(), 0, name, name);
}

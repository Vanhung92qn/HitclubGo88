using System.Text.Json.Nodes;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Xì Hoàng Gia's guests under the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3, §7): their chat switched and paced by them (only at a table
/// with a player, whatever TalkUnwatched), their bet share and their showing at all read at each opening, the top's leader by the day's
/// settings; each table's chat kept across a deploy and given back to a client that joins.
/// </summary>
public sealed class XiDachBotKnobsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 13, 0, 0, TimeSpan.Zero);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_settings_switch_and_pace_the_guests_chat_and_without_them_the_options_do()
    {
        Assert.Equal(3, Said(null));
        Assert.Equal(0, Said(null, chat: false));
        Assert.Equal(3, Said(Knobs(row => row), chat: false));
        Assert.Equal(3, Said(Knobs(row => row)));
        Assert.Equal(0, Said(Knobs(row => row with { ChatOn = false })));
        Assert.Equal(0, Said(Knobs(row => row with { Visible = false })));
        Assert.Equal(0, Said(Knobs(row => row with { ChatPerHour = 0 })));
        Assert.Equal(1, Said(Knobs(row => row with { ChatPerHour = 30 })));
    }

    [Fact]
    public void A_guest_bets_in_the_settings_share_of_rounds_and_without_them_in_85_percent()
    {
        var sight = new XiDachGuestSight(
            new XiDachTableRow(7, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 0),
            1,
            [new XiDachGuestRow(1, T0, 10_000_000), new XiDachGuestRow(2, T0, 10_000_000)],
            new HashSet<long>(),
            T0);
        var held = new HashSet<long> { 1, 2 };
        var random = new SeededSource(9);
        Assert.Empty(XiDachGuestPlanner.Plan(sight, held, 1, random, betsPercent: 0).Bets);
        Assert.Equal(2, XiDachGuestPlanner.Plan(sight, held, 1, random, betsPercent: 100).Bets.Count);
        var bets = Enumerable.Range(0, 400).Sum(_ => XiDachGuestPlanner.Plan(sight, held, 1, random).Bets.Count);
        Assert.InRange(bets, 600, 760);
    }

    [Fact]
    public void While_the_settings_hide_the_bots_no_guest_is_planned()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "100",
            [$"{CrowdUses.UsesKey}:{XiDachVariants.HoangGiaGameId}:Seats:Size"] = "12",
            [$"{CrowdUses.UsesKey}:{XiDachVariants.HoangGiaGameId}:Seats:StayMinutes"] = "10",
        }).Build());
        var options = XiDachBotOptions.FromConfiguration(On(XiDachBotOptions.EnabledKey));
        var sight = new XiDachGuestSight(
            new XiDachTableRow(7, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 0), 1, [], new HashSet<long>(), T0);

        var shown = new XiDachGuests(null!, XiDachVariants.HoangGiaGameId, options, uses, Calendar, new SeededSource(1), Knobs(row => row));
        var hidden = new XiDachGuests(null!, XiDachVariants.HoangGiaGameId, options, uses, Calendar, new SeededSource(1), Knobs(row => row with { Visible = false }));
        Assert.True(shown.Enabled);
        Assert.NotNull(shown.Plan(sight));
        Assert.False(hidden.Enabled);
        Assert.Null(hidden.Plan(sight));
        Assert.True(new XiDachGuests(null!, XiDachVariants.HoangGiaGameId, options, uses, Calendar, new SeededSource(1)).Enabled);
    }

    [Fact]
    public void A_versions_guests_chat_and_top_go_by_its_own_crowd_line_and_settings_never_by_another_versions()
    {
        // The family's second version (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3.1): the crowd's split and the bot settings here are 422's alone.
        const short another = 2422;
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "100",
            [$"{CrowdUses.UsesKey}:{XiDachVariants.HoangGiaGameId}:Seats:Size"] = "12",
            [$"{CrowdUses.UsesKey}:{XiDachVariants.HoangGiaGameId}:Seats:StayMinutes"] = "10",
        }).Build());
        var options = XiDachBotOptions.FromConfiguration(On(XiDachBotOptions.EnabledKey));
        Assert.True(new XiDachGuests(null!, XiDachVariants.HoangGiaGameId, options, uses, Calendar, new SeededSource(1)).Enabled);
        var elsewhere = new XiDachGuests(null!, another, options, uses, Calendar, new SeededSource(1), Knobs(row => row));
        Assert.False(elsewhere.Enabled);
        Assert.True(elsewhere.Nameless);

        // 422's settings silence 422's guests; another version's go by their options.
        Assert.Equal(0, Said(Knobs(row => row with { ChatOn = false })));
        Assert.Equal(3, Said(Knobs(row => row with { ChatOn = false }), gameId: another));

        var topped = XiDachBotOptions.FromConfiguration(On(XiDachBotOptions.EnabledKey, XiDachBotOptions.VirtualTopEnabledKey));
        Assert.False(new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, Knobs(row => row with { TopOn = false }), topped).Shows());
        Assert.True(new XiDachVirtualTop(null!, another, null!, Calendar, CrowdUses.None, Knobs(row => row with { TopOn = false }), topped).Shows());
    }

    [Fact]
    public async Task The_top_shows_no_racer_while_hidden_or_off_and_its_leader_and_day_go_by_the_days_settings()
    {
        Assert.Empty(await new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, Knobs(row => row with { Visible = false })).StandingsAsync(T0, Ct));
        Assert.Empty(await new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, Knobs(row => row with { TopOn = false })).StandingsAsync(T0, Ct));

        // Its switch: the settings' even with the compose line gone (the option off); without them, the option.
        var topless = XiDachBotOptions.FromConfiguration(On(XiDachBotOptions.EnabledKey));
        var topped = XiDachBotOptions.FromConfiguration(On(XiDachBotOptions.EnabledKey, XiDachBotOptions.VirtualTopEnabledKey));
        Assert.True(new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, Knobs(row => row), topless).Shows());
        Assert.False(new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, Knobs(row => row with { TopOn = false }), topped).Shows());
        Assert.False(new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, null, topless).Shows());
        Assert.True(new XiDachVirtualTop(null!, XiDachVariants.HoangGiaGameId, null!, Calendar, CrowdUses.None, null, topped).Shows());

        var day = Calendar.BusinessDayOf(T0);
        XiDachCrowdName[] leader = [new(42, "leader", T0)];
        var onDay = Row(row => row with { LeaderLeast = 7_000_000_000, LeaderMost = 7_000_000_000 });
        Assert.Equal(7_000_000_000, XiDachVirtualTop.RacersOf(day, leader, 1, XiDachVirtualTop.RaceOn(onDay))[0].Total);
        Assert.Equal(
            XiDachVirtualTop.RacersOf(day, leader, 1)[0].Total, XiDachVirtualTop.RacersOf(day, leader, 1, XiDachVirtualTop.RaceOn(Row(row => row)))[0].Total);

        // The day's own shape: as full all day, half the day gone is half the share; hidden as the day began counts as shown.
        var start = Calendar.StartOf(day);
        var end = Calendar.StartOf(day.AddDays(1));
        var flat = Row(row => row with { Day = BotKnobs.FullAllDay, Visible = false });
        Assert.Equal(0.5, XiDachVirtualTop.DayShare(start, end, start.AddHours(12), Calendar.TimeZone, flat), 6);
        Assert.Equal(XiDachVirtualTop.DayShare(start, end, start.AddHours(12), Calendar.TimeZone), XiDachVirtualTop.DayShare(start, end, start.AddHours(12), Calendar.TimeZone, Row(row => row)));
    }

    [Fact]
    public async Task A_tables_lines_come_back_after_a_deploy_by_their_time_and_a_client_that_joins_gets_them()
    {
        var clock = new FakeTimeProvider(T0);
        var store = new KeptTails();
        store.Put(XiDachVariants.HoangGiaGameId, "7", Kept("blue:1:1", T0.AddMinutes(-3), "before the deploy"));
        store.Put(XiDachVariants.HoangGiaGameId, "8", Kept("blue:1:2", T0.AddMinutes(-3), "another table"));
        var tails = store.Tails(clock, "green");
        var narrator = new XiDachHoangGiaNarrator(
            null!, new XiDachBotChatter(XiDachBotOptions.Off, XiDachVariants.HoangGiaGameId, clock, NullLogger.Instance, new Random(1)), null!, null!, new Cc30Clock(clock), clock,
            NullLogger<XiDachHoangGiaNarrator>.Instance, tails, Knobs(row => row with { HistoryLines = 3 }));

        // Two lines said before the table's read came back; a client joining then gets the line from before the deploy first.
        narrator.Chat(7, 1, "player", "first");
        clock.Advance(TimeSpan.FromSeconds(1));
        narrator.Chat(7, 1, "player", "second");
        Assert.Equal(["before the deploy", "first", "second"], [.. (await narrator.ChatHistoryAsync(7, Ct)).Select(TextOf)]);

        // The settings show a joining client the last three; the table keeps its forty, each line once, by its time — another table's apart.
        clock.Advance(TimeSpan.FromSeconds(1));
        narrator.Chat(7, 1, "player", "third");
        Assert.Equal(["first", "second", "third"], [.. narrator.ChatHistory(7).Select(TextOf)]);
        await tails.WriteAsync(Ct);
        Assert.Equal(["before the deploy", "first", "second", "third"], [.. store.Of(XiDachVariants.HoangGiaGameId, "7").Select(line => TextOf(line.Body))]);
        Assert.Equal([T0.AddMinutes(-3), T0, T0.AddSeconds(1), T0.AddSeconds(2)], [.. store.Of(XiDachVariants.HoangGiaGameId, "7").Select(line => line.At)]);
        Assert.Equal(["another table"], [.. store.Of(XiDachVariants.HoangGiaGameId, "8").Select(line => TextOf(line.Body))]);
    }

    // A minute of one public table with three seated guests and a player of this host, under `knobs`: the lines its guests said — the guests
    // of version `gameId`.
    private static int Said(FixedKnobs? knobs, bool chat = true, short gameId = XiDachVariants.HoangGiaGameId)
    {
        var options = XiDachBotOptions.FromConfiguration(chat ? On(XiDachBotOptions.EnabledKey, XiDachBotOptions.ChatEnabledKey) : On(XiDachBotOptions.EnabledKey));
        var chatter = new XiDachBotChatter(options, gameId, TimeProvider.System, NullLogger.Instance, new Random(5), knobs);
        var betting = T0 + XiDachTimings.HoangGia.Start(solo: false);
        var round = new XiDachRoundRow(
            1, 7, 1, XiDachRoundStatus.Betting, false, 1_000, 200_000, 1_000, 20_000,
            T0, betting, betting + XiDachTimings.HoangGia.Betting, null, null, null, null, null, null, null, null, null, null, [], false, [], [], []);
        long[] guests = [101, 102, 103];
        var read = new XiDachTableRead(
            T0,
            new XiDachTableRow(7, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 1),
            [new XiDachSeatRow(1, T0, T0, 0)],
            round,
            guests.ToDictionary(guest => guest, guest => $"khach{guest}"))
        {
            Guests = [.. guests.Select(guest => new XiDachGuestRow(guest, T0, 10_000_000))],
        };
        chatter.Saw(read, T0);
        var said = 0;
        for (var second = 0; second < 60; second++)
        {
            said += chatter.Due(7, T0.AddSeconds(second)).Count;
        }

        return said;
    }

    private static BotGameSettings Row(Func<BotGameSettings, BotGameSettings> change) => change(BotKnobs.Cc30(XiDachVariants.HoangGiaGameId) with
    {
        Seats = new CrowdPlace(12, 10),
        Guests = new CrowdPlace(0, 20),
        BetPercent = 85,
        AudiencePeak = null,
    });

    private static FixedKnobs Knobs(Func<BotGameSettings, BotGameSettings> change) => new(Row(change));

    private static IConfiguration On(params string[] keys) =>
        new ConfigurationBuilder().AddInMemoryCollection(keys.Select(key => new KeyValuePair<string, string?>(key, "true"))).Build();

    private static ChatTailLine Kept(string origin, DateTimeOffset at, string text) => new(origin, at, new JsonObject
    {
        ["senderName"] = "someone",
        ["content"] = $"77:::{text}",
        ["groupId"] = "table",
        ["av"] = "avatar_01",
    });

    private static string TextOf(JsonNode? line)
    {
        var content = line!["content"]!.GetValue<string>();
        return content[(content.IndexOf(Cc30Wire.ChatIdSeparator, StringComparison.Ordinal) + Cc30Wire.ChatIdSeparator.Length)..];
    }

    private sealed class SeededSource(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Cluster;
using Platform.Core.Time;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Games.Qilin;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Games.SunRong;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.RongHo;
using RongHoCard = Games.RongHo.Card;
using RongHoCoup = Games.RongHo.Coup;
using RongHoSchedule = Games.RongHo.RoundSchedule;
using RongHoSlotGems = Games.RongHo.SlotGems;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings' knobs as the seated and room games of lane B read them (docs/THIET-KE-QUAN-LY-BOT.md §3.3, §7.2): a knob given is
/// used, read where it is used; without settings (every other test) each game keeps its own options. The chat talks with nobody watching
/// when the settings say so, a joiner is given the room's last lines, and a room's lines read back keep their own time.
/// </summary>
public sealed class BotKnobsChatTests
{
    private static readonly DateTimeOffset Evening = new(2026, 11, 18, 14, 0, 0, TimeSpan.Zero);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>A game's settings, its other knobs those of no game (null).</summary>
    internal static BotGameSettings Settings(short gameId, bool visible = true) =>
        new(gameId, visible, new CrowdPlace(0, 5), new CrowdPlace(0, 5), CrowdDay.Shared, 0);

    // ---- Xóc Đĩa (9, 14) ----

    [Fact]
    public void Xoc_dia_guests_talk_with_nobody_watching_only_when_the_settings_say_so()
    {
        Assert.NotEmpty(XocDiaLines(talkUnwatched: true, watched: false, plays: true));
        Assert.Empty(XocDiaLines(talkUnwatched: null, watched: false, plays: true));
        Assert.Empty(XocDiaLines(talkUnwatched: false, watched: false, plays: true));
        // A table where no round plays is heard by nobody, whatever the settings.
        Assert.Empty(XocDiaLines(talkUnwatched: true, watched: false, plays: false));
        Assert.NotEmpty(XocDiaLines(talkUnwatched: null, watched: true, plays: true));
    }

    [Fact]
    public void Xoc_dia_guests_chat_by_the_settings_switch_and_rate_and_icon_share()
    {
        var game = XocDiaClassicHosting.Options.GameId;
        Assert.True(Classic(Settings(game) with { ChatOn = true }, chatOn: false).Enabled);
        Assert.False(Classic(Settings(game) with { ChatOn = false }, chatOn: true).Enabled);
        Assert.False(Classic(Settings(game, visible: false), chatOn: true).Enabled);
        Assert.True(Classic(null, chatOn: true).Enabled);

        // An icon share of the whole: every line is an emotion; none: no line is.
        var all = XocDiaLines(talkUnwatched: null, watched: true, plays: true, settings: Settings(game) with { IconPermille = 1_000 });
        Assert.NotEmpty(all);
        Assert.All(all, text => Assert.StartsWith("emo_", text, StringComparison.Ordinal));
        Assert.DoesNotContain(XocDiaLines(talkUnwatched: null, watched: true, plays: true, settings: Settings(game) with { IconPermille = 0 }),
            text => text.StartsWith("emo_", StringComparison.Ordinal));

        // 60 lines an hour: one a minute, a burst of one — where the configured 600 a minute would say hundreds.
        var slow = XocDiaLines(talkUnwatched: null, watched: true, plays: true, settings: Settings(game) with { ChatPerHour = 60 }, minutes: 10);
        Assert.InRange(slow.Count, 1, 11);
        Assert.True(XocDiaLines(talkUnwatched: null, watched: true, plays: true, minutes: 10).Count > 100);
    }

    [Fact]
    public void Xoc_dia_tables_audience_and_seated_guests_follow_the_settings()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            ["Crowd:Uses:9:Seats:Size"] = "120",
            ["Crowd:Uses:9:Guests:Size"] = "63",
        }).Build());
        var game = XocDiaClassicHosting.Options.GameId;
        var seed = new XocDiaSevenGatesVirtualTable(XocDiaClassicHosting.Options, true, uses, Calendar);
        Assert.Equal(BotAudience.Count(game, Evening, Calendar.TimeZone), seed.Audience(Evening));

        var peak = Settings(game) with { AudiencePeak = 1_000 };
        var tenfold = new XocDiaSevenGatesVirtualTable(XocDiaClassicHosting.Options, true, uses, Calendar, new TestKnobs(peak));
        Assert.Equal(BotAudience.Count(game, Evening, Calendar.TimeZone, peak), tenfold.Audience(Evening));
        Assert.True(tenfold.Audience(Evening) > 5 * seed.Audience(Evening));
        Assert.Equal(0, new XocDiaSevenGatesVirtualTable(XocDiaClassicHosting.Options, true, uses, Calendar, new TestKnobs(Settings(game, visible: false))).Audience(Evening));

        // Tứ Linh's leader range: the normal rooms by the settings, Hoàng Kim Long its own.
        var range = Settings(XocDiaTuLinhOptions.GameId) with { LeaderLeast = 1_000_000, LeaderMost = 2_000_000 };
        Assert.Equal((1_000_000L, 2_000_000L), XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.HoaChuTuoc, range));
        Assert.Equal(XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.HoangKimLong), XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.HoangKimLong, range));
        Assert.Equal((200_000_000L, 500_000_000L), XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.HoaChuTuoc));
    }

    // ---- Bầu Cua (12, 16) ----

    [Fact]
    public void Bau_cua_guests_talk_with_nobody_watching_only_when_the_settings_say_so()
    {
        Assert.NotEmpty(BauCuaLines(Settings(BauCuaLocThuOptions.GameId) with { TalkUnwatched = true }, anyViewer: false));
        Assert.Empty(BauCuaLines(null, anyViewer: false));
        Assert.NotEmpty(BauCuaLines(null, anyViewer: true));
    }

    [Fact]
    public void Bau_cua_guests_chat_by_the_settings_rate_and_icon_share()
    {
        var game = BauCuaLocThuOptions.GameId;

        // Every chance taken: the code's share makes every line an emotion; the settings' none, no line.
        Assert.All(BauCuaLines(null, anyViewer: true), text => Assert.StartsWith("emo_", text, StringComparison.Ordinal));
        Assert.DoesNotContain(BauCuaLines(Settings(game) with { IconPermille = 0 }, anyViewer: true), text => text.StartsWith("emo_", StringComparison.Ordinal));

        // The configured 15 lines an hour against the settings' 3,600.
        var sparse = BauCuaLines(null, anyViewer: true).Count;
        var lively = BauCuaLines(Settings(game) with { ChatPerHour = 3_600 }, anyViewer: true).Count;
        Assert.InRange(sparse, 1, 2 + 15);
        Assert.True(lively > 10 * sparse, $"{lively} lines against {sparse}");
        Assert.Empty(BauCuaLines(Settings(game) with { ChatOn = false }, anyViewer: true));
        Assert.Empty(BauCuaLines(Settings(game, visible: false), anyViewer: true));
    }

    // ---- Rồng Hổ (507) ----

    [Fact]
    public void Rong_ho_guests_talk_with_nobody_watching_only_when_the_settings_say_so_and_bet_by_their_share()
    {
        var game = RongHoGame.GameId;
        Assert.NotEmpty(RongHoLines(Settings(game) with { TalkUnwatched = true }, anyViewer: false));
        Assert.Empty(RongHoLines(null, anyViewer: false));
        Assert.All(RongHoLines(Settings(game) with { IconPermille = 1_000 }, anyViewer: true), text => Assert.StartsWith("emo_", text, StringComparison.Ordinal));

        // The share of guests that bet: none at 0 %, as the live table's 57 % without settings.
        Assert.Empty(RongHoBets(Settings(game) with { BetPercent = 0 }));
        var asTheLiveTable = RongHoBets(null);
        Assert.NotEmpty(asTheLiveTable);
        Assert.Equal(asTheLiveTable, RongHoBets(Settings(game) with { BetPercent = 57 }));
        Assert.True(RongHoBets(Settings(game) with { BetPercent = 100 }).Select(bet => bet.PlayerId).Distinct().Count()
            > asTheLiveTable.Select(bet => bet.PlayerId).Distinct().Count());
    }

    [Fact]
    public void A_virtual_top_shows_by_the_settings_switch_and_races_to_their_leader_range_weighted_by_their_day()
    {
        var game = RongHoGame.GameId;
        var off = RongHoBotOptions.FromConfiguration(Configuration((RongHoBotOptions.EnabledKey, "true")));
        var on = RongHoBotOptions.FromConfiguration(Configuration((RongHoBotOptions.EnabledKey, "true"), (RongHoBotOptions.VirtualTopEnabledKey, "true")));
        Assert.True(Top(Settings(game) with { TopOn = true }).Shows(off));
        Assert.False(Top(Settings(game) with { TopOn = false }).Shows(on));
        Assert.False(Top(Settings(game, visible: false) with { TopOn = true }).Shows(on));
        Assert.True(Top(Settings(game)).Shows(on));
        Assert.False(Top(null).Shows(off));
        Assert.True(Top(null).Shows(on));

        // The day's leader ends within the settings' range.
        var day = Calendar.BusinessDayOf(Evening);
        IReadOnlyList<RongHoBot> names = [.. Enumerable.Range(1, 40).Select(id => new RongHoBot(70_000 + id, $"racer{id}"))];
        Assert.InRange(RongHoVirtualTop.RacersOf(day, names, 20, 1_000_000_000, 2_000_000_000).Max(racer => racer.Total), 1_000_000_000, 2_000_000_000);
        Assert.Equal(RongHoVirtualTop.RacersOf(day, names, 20), RongHoVirtualTop.RacersOf(day, names, 20, RongHoVirtualTop.LeastLeaderTotal, RongHoVirtualTop.MostLeaderTotal));

        // A flat day: the share gone by is the time gone by.
        var start = Calendar.StartOf(day);
        var flat = Settings(game) with { Day = [.. Enumerable.Repeat((short)1_000, 24)] };
        Assert.Equal(0.5, RongHoVirtualTop.DayShare(start, start.AddDays(1), start.AddHours(12), Calendar.TimeZone, flat), 3);
        Assert.NotEqual(0.5, RongHoVirtualTop.DayShare(start, start.AddDays(1), start.AddHours(12), Calendar.TimeZone), 3);
    }

    // ---- Aviator (506), Sun Rồng (501), Kỳ Lân (508) ----

    [Fact]
    public void Aviator_and_qilin_guests_talk_with_nobody_watching_only_when_the_settings_say_so_and_sun_rong_falls_silent_when_they_say_not()
    {
        Assert.NotEmpty(AviatorLines(Settings(AviatorSunPhungGame.GameId) with { TalkUnwatched = true }, anyViewer: false));
        Assert.Empty(AviatorLines(null, anyViewer: false));
        Assert.NotEmpty(QilinLines(Settings(QilinGame.GameId) with { TalkUnwatched = true }, anyViewer: false));
        Assert.Empty(QilinLines(null, anyViewer: false));

        // Sun Rồng talks to a room nobody watches as it always did — unless the settings say its guests do not.
        Assert.NotEmpty(SunRongLines(null, anyViewer: false));
        Assert.Empty(SunRongLines(Settings(SunRongGame.GameId) with { TalkUnwatched = false }, anyViewer: false));
        Assert.NotEmpty(SunRongLines(Settings(SunRongGame.GameId) with { TalkUnwatched = false }, anyViewer: true));
        Assert.Empty(SunRongLines(Settings(SunRongGame.GameId) with { ChatOn = false }, anyViewer: true));

        // Their guests bet by the settings' share: none at 0 %, all of them at 100 %.
        IReadOnlyList<AviatorBot> guests = [.. Enumerable.Range(1, 50).Select(id => new AviatorBot(id, $"guest{id}"))];
        Assert.Empty(AviatorSunPhungVirtualPlan.ForRound(7, TimeSpan.FromSeconds(10), guests, 0));
        Assert.Equal(AviatorSunPhungVirtualPlan.ForRound(7, TimeSpan.FromSeconds(10), guests), AviatorSunPhungVirtualPlan.ForRound(7, TimeSpan.FromSeconds(10), guests, AviatorSunPhungVirtualPlan.BetChance));
        Assert.Equal(guests.Count, AviatorSunPhungVirtualPlan.ForRound(7, TimeSpan.FromSeconds(10), guests, 100).Select(bet => bet.PlayerId).Distinct().Count());
    }

    // ---- Lô Đề (302, 303) ----

    [Fact]
    public void Lo_de_chat_and_top_go_on_and_off_by_the_settings_and_a_fetch_chat_box_gives_their_lines()
    {
        var game = LoDeSieuTocOptions.GameId;
        var off = LoDeSieuTocBotOptions.FromConfiguration(Configuration());
        Assert.False(LoDeChatter(off, null).On);
        Assert.True(LoDeChatter(off, Settings(game) with { ChatOn = true }).On);
        Assert.False(LoDeChatter(LoDeSieuTocBotOptions.FromConfiguration(Configuration((LoDeSieuTocBotOptions.ChatEnabledKey, "true"))), Settings(game, visible: false)).On);

        Assert.True(new LoDeVirtualTop(null!, null!, game, Calendar, CrowdUses.None, topOn: false, new TestKnobs(Settings(game) with { TopOn = true })).Shows);
        Assert.False(new LoDeVirtualTop(null!, null!, game, Calendar, CrowdUses.None, topOn: true, new TestKnobs(Settings(game) with { TopOn = false })).Shows);
        Assert.False(new LoDeVirtualTop(null!, null!, game, Calendar, CrowdUses.None, topOn: false).Shows);
        Assert.Equal((5L, 9L), LoDeVirtualTop.LeaderOf(Settings(game) with { LeaderLeast = 5, LeaderMost = 9 }));

        // A fetchChatBox: the room's last 30, or as many as the settings give.
        Assert.Equal(LoDeChatRoom.Kept, Messages(ChatRoom(null, lines: 40)).Count);
        var three = Messages(ChatRoom(Settings(game) with { HistoryLines = 3 }, lines: 40));
        Assert.Equal(["line 37", "line 38", "line 39"], three.Select(line => JsonNode.Parse((string)line!["message"]!)!["chatContent"]!.GetValue<string>()));
    }

    // ---- The rooms' kept lines ----

    [Fact]
    public async Task A_rooms_lines_read_back_keep_their_own_time_and_place_once_each()
    {
        var clock = new FakeTimeProvider(Evening);
        var store = new Tails();
        var tails = new BotChatTails(store, clock, NullLogger<BotChatTails>.Instance, "green");
        var room = new KeptChat<string>(tails, clock, 9, "1", 5, line => JsonValue.Create(line)!, ReadText);

        // A line said before the read-back came: the kept lines go before it by their own time.
        room.Say("said now");
        store.Kept =
        [
            new ChatTailLine("blue:1:1", Evening.AddMinutes(-20), JsonValue.Create("first")!),
            new ChatTailLine("blue:1:2", Evening.AddMinutes(-10), JsonValue.Create("second")!),
            new ChatTailLine("blue:1:3", Evening.AddMinutes(-5), new JsonObject { ["not"] = "a line" }),
        ];
        Assert.Equal(2, await room.ReadBackAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["first", "second", "said now"], room.Last(10));
        Assert.Equal([Evening.AddMinutes(-20), Evening.AddMinutes(-10), Evening], room.Tail().Select(line => line.At));
        Assert.Equal(["second", "said now"], room.Last(2));

        // Read back again (another host's write of the same lines): each kept once; the newest five kept.
        Assert.Equal(0, await room.ReadBackAsync(TestContext.Current.CancellationToken));
        for (var i = 0; i < 4; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            room.Say($"more {i}");
        }

        Assert.Equal(["said now", "more 0", "more 1", "more 2", "more 3"], room.Last(10));
        Assert.Empty(room.Last(0));
    }

    [Fact]
    public async Task A_line_told_twice_under_one_origin_reads_back_without_a_throw()
    {
        var clock = new FakeTimeProvider(Evening);
        var store = new Tails();
        var tails = new BotChatTails(store, clock, NullLogger<BotChatTails>.Instance, "green");
        var room = new KeptChat<string>(tails, clock, 9, "1", 5, line => JsonValue.Create(line)!, ReadText);

        // A player's line, named by its row, told twice (a read of the room's lines that came round again): one line, and the narrator's
        // read-back that follows never throws — it would stop the room's narration.
        room.Say("db:7", "hello");
        room.Say("db:7", "hello");
        store.Kept = [new ChatTailLine("blue:1:1", Evening.AddMinutes(-5), JsonValue.Create("before")!)];
        Assert.Equal(1, await room.ReadBackAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["before", "hello"], room.Last(10));
    }

    // ---- Helpers ----

    private static List<string> XocDiaLines(bool? talkUnwatched, bool watched, bool plays, BotGameSettings? settings = null, int minutes = 2)
    {
        var clock = new FakeTimeProvider(Evening);
        settings ??= talkUnwatched is null ? null : Settings(XocDiaClassicHosting.Options.GameId) with { TalkUnwatched = talkUnwatched };
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaClassicHosting.Options.GameId, true, 600, clock, NullLogger.Instance, new Random(3), settings is null ? null : new TestKnobs(settings));
        List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + i)];
        var said = new List<string>();
        for (var round = 1L; round <= minutes * 6; round++)
        {
            List<PlacedBet> clicks = [.. listed.Select((guest, i) => new PlacedBet(i + 1, guest, (int)((round + i) % 6), 100))];
            chatter.Betting(0, round, clicks);
            List<PlayerOutcome> outcomes = [.. clicks.Select((click, i) => new PlayerOutcome(click.PlayerId, click.Amount, i % 2 == 0 ? 0 : 198))];
            var stakes = clicks.ToDictionary(click => click.PlayerId, click => (IReadOnlyDictionary<int, long>)new Dictionary<int, long> { [click.GateId] = click.Amount });
            chatter.Finished(0, round, new Coins(CoinFace.Red, CoinFace.Red, CoinFace.White, CoinFace.Red), outcomes, stakes);
            for (var tick = 0; tick < 10; tick++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                said.AddRange(chatter.Tick(0, round, listed, watched, plays).Select(line => line.Text));
            }
        }

        return said;
    }

    private static XocDiaSevenGatesBotChatter Classic(BotGameSettings? settings, bool chatOn) =>
        new(XocDiaClassicHosting.Options.GameId, () => true, chatOn, 600, new FakeTimeProvider(Evening), NullLogger<XocDiaSevenGatesBotChatter>.Instance, new TestKnobs(settings));

    private static List<string> BauCuaLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var options = BauCuaBotOptions.FromConfiguration(Configuration((BauCuaBotOptions.EnabledKey, "true"), (BauCuaBotOptions.ChatEnabledKey, "true")));
        var chatter = new BauCuaBotChatter(
            options, BauCuaLocThuOptions.ChatVoice, clock, NullLogger.Instance, new EveryChance(), settings is null ? null : new TestKnobs(settings), BauCuaLocThuOptions.GameId);
        IReadOnlyList<BauCuaBot> present = [.. Enumerable.Range(1, 100).Select(id => new BauCuaBot(16_000 + id, $"guest{id}"))];
        var said = new List<string>();
        for (var gn = 1L; gn <= 60; gn++)
        {
            // The tick before the bets: whether anybody watches is known by then, as the narrator ticks every step.
            said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            chatter.Betting(gn, [.. present.Select(guest => new BauCuaGuestBets(guest.PlayerId, new Dictionary<int, long> { [(int)(gn % 6)] = 1_000 }))]);
            chatter.Paid(gn, [.. present.Select(guest => new BauCuaGuestResult(guest.PlayerId, guest.PlayerId % 2 == 0 ? 1_000 : -1_000))]);
            for (var tick = 0; tick < 128; tick++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(250));
                said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            }
        }

        return said;
    }

    private static List<string> RongHoLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var options = RongHoBotOptions.FromConfiguration(Configuration((RongHoBotOptions.EnabledKey, "true"), (RongHoBotOptions.ChatEnabledKey, "true")));
        var chatter = new RongHoBotChatter(options, RongHoGame.ChatVoice, clock, NullLogger.Instance, new Random(5), settings is null ? null : new TestKnobs(settings), RongHoGame.GameId);
        IReadOnlyList<RongHoBot> present = [.. Enumerable.Range(1, 30).Select(id => new RongHoBot(50_700 + id, $"guest{id}"))];
        var said = new List<string>();
        for (var gn = 1L; gn <= 20; gn++)
        {
            said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            chatter.Betting(gn, [.. present.Select(guest => new RongHoGuestBets(guest.PlayerId, new Dictionary<int, long> { [1 + (int)(gn % 7)] = 1_000 }))]);
            chatter.Paid(gn, [.. present.Select(guest => new RongHoGuestResult(guest.PlayerId, guest.PlayerId % 2 == 0 ? 1_000 : -1_000))]);
            for (var tick = 0; tick < 40; tick++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(250));
                said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            }
        }

        return said;
    }

    private static List<RongHoVirtualBet> RongHoBets(BotGameSettings? settings)
    {
        var crowd = new RongHoCrowd(
            RongHoGame.Production, RongHoBotOptions.FromConfiguration(Configuration((RongHoBotOptions.EnabledKey, "true"))), CrowdUses.None, Calendar);
        var table = new RongHoVirtualTable(crowd, settings is null ? null : new TestKnobs(settings));
        IReadOnlyList<RongHoBot> eligible = [.. Enumerable.Range(1, 200).Select(id => new RongHoBot(20_000 + id, $"guest{id}"))];
        var bets = new List<RongHoVirtualBet>();
        for (long gn = 1; gn <= 5; gn++)
        {
            var round = new RongHoRoundRecord(
                gn, gn, RongHoRoundStatus.Settled, 1_000, RongHoSchedule.Default.TimesFrom(Evening.AddSeconds(32 * gn)), null, null, null,
                new RongHoCoup(RongHoCard.FromWire("ks"), RongHoCard.FromWire("2h")), new RongHoSlotGems(1, 2, 3, 4, 5));
            table.Begin(round, round.Times.Betting, RongHoNarrator.BetsTold, new RongHoTableGuests([], eligible), []);
            bets.AddRange(table.Close(round.Id));
        }

        return bets;
    }

    private static RongHoVirtualTop Top(BotGameSettings? settings) => new(null!, null!, CrowdUses.None, Calendar, new TestKnobs(settings));

    private static List<string> AviatorLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new AviatorSunPhungBotChatter(new AviatorSunPhungBotOptions(true, true, 20, false), clock, NullLogger.Instance, new EveryChance(), settings is null ? null : new TestKnobs(settings));
        IReadOnlyList<AviatorSunPhungGuest> present = [.. Enumerable.Range(1, 20).Select(id => new AviatorSunPhungGuest(id, $"guest{id}", 1_000_000))];
        var said = new List<string>();
        for (var gn = 1L; gn <= 5; gn++)
        {
            said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            chatter.Placed(gn, [.. present.Select(guest => new AviatorSunPhungGuestBet(guest.PlayerId, 200))]);
            for (var tick = 0; tick < 40; tick++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(250));
                said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            }
        }

        return said;
    }

    private static List<string> QilinLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new QilinBotChatter(new QilinBotOptions(true, true, 20, false), clock, NullLogger.Instance, new EveryChance(), settings is null ? null : new TestKnobs(settings));
        IReadOnlyList<QilinGuest> present = [.. Enumerable.Range(1, 20).Select(id => new QilinGuest(id, $"guest{id}", 1_000_000))];
        var said = new List<string>();
        for (var gn = 1L; gn <= 5; gn++)
        {
            said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            for (var tick = 0; tick < 40; tick++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(250));
                said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            }
        }

        return said;
    }

    private static List<string> SunRongLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new SunRongBotChatter(new SunRongBotOptions(true, true, 20, false), clock, NullLogger.Instance, new EveryChance(), settings is null ? null : new TestKnobs(settings));
        IReadOnlyList<SunRongGuest> present = [.. Enumerable.Range(1, 20).Select(id => new SunRongGuest(id, $"guest{id}", 1_000_000))];
        var said = new List<string>();
        for (var gn = 1L; gn <= 5; gn++)
        {
            for (var tick = 0; tick < 40; tick++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(250));
                said.AddRange(chatter.Tick(gn, present, anyViewer).Select(line => line.Text));
            }
        }

        return said;
    }

    private static LoDeSieuTocBotChatter LoDeChatter(LoDeSieuTocBotOptions options, BotGameSettings? settings) =>
        new((_, _) => { }, options, LoDeSieuTocOptions.Production, Calendar, CrowdUses.None, new Random(1), settings is null ? null : new TestKnobs(settings));

    private static LoDeChatRoom ChatRoom(BotGameSettings? settings, int lines)
    {
        var clock = new FakeTimeProvider(Evening);
        var room = new LoDeChatRoom(
            "lodesieutoc_new", LoDeSieuTocHosting.WarningName, clock, new NoBus(), NullLogger<LoDeChatRoom>.Instance, LoDeSieuTocOptions.GameId,
            new BotChatTails(null, clock, NullLogger<BotChatTails>.Instance, "test"), new TestKnobs(settings));
        for (var i = 0; i < lines; i++)
        {
            room.Tell($"user{i}", $"line {i}");
        }

        return room;
    }

    private static JsonArray Messages(LoDeChatRoom room) => JsonNode.Parse(room.HistoryFrame())!["messages"]!.AsArray();

    private static bool ReadText(JsonNode body, out string line)
    {
        if (body is JsonValue value && value.TryGetValue<string>(out var text))
        {
            line = text;
            return true;
        }

        line = "";
        return false;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value))).Build();

    /// <summary>Every chance a line has is taken: a draw of 0.</summary>
    private sealed class EveryChance : Random
    {
        protected override double Sample() => 0;
    }

    private sealed class Tails : IChatTailStore
    {
        public IReadOnlyList<ChatTailLine> Kept { get; set; } = [];

        public Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken) => Task.FromResult(Kept);

        public Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoBus : IClusterBus
    {
        public void Publish(ClusterEvent clusterEvent)
        {
        }

        public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken) => Task.CompletedTask;

        public IDisposable Subscribe(IClusterSubscriber subscriber) => throw new NotSupportedException();
    }
}

/// <summary>Bot settings in force, as a test gives them: one game's (or every game's) knobs, the same now and on any day.</summary>
internal sealed class TestKnobs(params BotGameSettings?[] games) : IBotKnobs
{
    public BotGameSettings? Now(short gameId) => games.FirstOrDefault(game => game?.GameId == gameId);

    public BotGameSettings? OnDay(short gameId, DateOnly day, BusinessCalendar calendar) => Now(gameId);
}

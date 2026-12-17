using System.Globalization;
using System.Text.Json.Nodes;
using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Cluster;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;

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

    // ---- Xóc Đĩa (2009) ----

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
        var game = XocDiaSevenGatesHosting.Version.GameId;
        Assert.True(SevenGates(Settings(game) with { ChatOn = true }, chatOn: false).Enabled);
        Assert.False(SevenGates(Settings(game) with { ChatOn = false }, chatOn: true).Enabled);
        Assert.False(SevenGates(Settings(game, visible: false), chatOn: true).Enabled);
        Assert.True(SevenGates(null, chatOn: true).Enabled);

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
        // Gid 321 only for an audience: CrowdDay.SeedPeak of 2009 is 0 today. Once the owner turns 2009's crowd on (in SeedPeak),
        // this test moves to 2009.
        const short game = 321;
        var options = XocDiaSevenGatesOptions.For(XocDiaSevenGatesHosting.Version with { Variant = XocDiaVariants.SevenGates with { GameId = game } });
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"Crowd:Uses:{game}:Seats:Size"] = "120",
            [$"Crowd:Uses:{game}:Guests:Size"] = "63",
        }).Build());
        var seed = new XocDiaSevenGatesVirtualTable(options, true, uses, Calendar);
        Assert.Equal(BotAudience.Count(game, Evening, Calendar.TimeZone), seed.Audience(Evening));

        var peak = Settings(game) with { AudiencePeak = 1_000 };
        var tenfold = new XocDiaSevenGatesVirtualTable(options, true, uses, Calendar, new TestKnobs(peak));
        Assert.Equal(BotAudience.Count(game, Evening, Calendar.TimeZone, peak), tenfold.Audience(Evening));
        Assert.True(tenfold.Audience(Evening) > 5 * seed.Audience(Evening));
        Assert.Equal(0, new XocDiaSevenGatesVirtualTable(options, true, uses, Calendar, new TestKnobs(Settings(game, visible: false))).Audience(Evening));
    }

    // ---- Bầu Cua (2012) ----

    [Fact]
    public void Bau_cua_guests_talk_with_nobody_watching_only_when_the_settings_say_so()
    {
        Assert.NotEmpty(BauCuaLines(Settings(BauCuaFourReelsOptions.GameId) with { TalkUnwatched = true }, anyViewer: false));
        Assert.Empty(BauCuaLines(null, anyViewer: false));
        Assert.NotEmpty(BauCuaLines(null, anyViewer: true));
    }

    [Fact]
    public void Bau_cua_guests_chat_by_the_settings_rate_and_icon_share()
    {
        var game = BauCuaFourReelsOptions.GameId;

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

    // ---- Lô Đề (302) ----

    [Fact]
    public void Lo_de_chat_and_top_go_on_and_off_by_the_settings_and_a_fetch_chat_box_gives_their_lines()
    {
        var game = LoDeClassicOptions.GameId;
        var off = LoDeClassicBotOptions.FromConfiguration(Configuration());
        Assert.False(LoDeChatter(off, null).On);
        Assert.True(LoDeChatter(off, Settings(game) with { ChatOn = true }).On);
        Assert.False(LoDeChatter(LoDeClassicBotOptions.FromConfiguration(Configuration((LoDeClassicBotOptions.ChatEnabledKey, "true"))), Settings(game, visible: false)).On);

        Assert.True(LoDeTop(topOn: false, Settings(game) with { TopOn = true }).Shows);
        Assert.False(LoDeTop(topOn: true, Settings(game) with { TopOn = false }).Shows);
        Assert.False(LoDeTop(topOn: false, null).Shows);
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
        settings ??= talkUnwatched is null ? null : Settings(XocDiaSevenGatesHosting.Version.GameId) with { TalkUnwatched = talkUnwatched };
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaSevenGatesHosting.Version.GameId, true, 600, clock, NullLogger.Instance, new Random(3), settings is null ? null : new TestKnobs(settings));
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

    private static XocDiaSevenGatesBotChatter SevenGates(BotGameSettings? settings, bool chatOn) =>
        new(XocDiaSevenGatesHosting.Version.GameId, () => true, chatOn, 600, new FakeTimeProvider(Evening), NullLogger<XocDiaSevenGatesBotChatter>.Instance, new TestKnobs(settings));

    private static List<string> BauCuaLines(BotGameSettings? settings, bool anyViewer)
    {
        var clock = new FakeTimeProvider(Evening);
        var options = BauCuaBotOptions.FromConfiguration(
            Configuration((BauCuaFourReelsOptions.BotsSection + ":Enabled", "true"), (BauCuaFourReelsOptions.BotsSection + ":ChatEnabled", "true")), BauCuaFourReelsOptions.BotsSection);
        var chatter = new BauCuaBotChatter(
            options, BauCuaFourReelsOptions.ChatVoice, clock, NullLogger.Instance, new EveryChance(), settings is null ? null : new TestKnobs(settings), BauCuaFourReelsOptions.GameId);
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

    private static LoDeClassicBotChatter LoDeChatter(LoDeClassicBotOptions options, BotGameSettings? settings) =>
        new((_, _) => { }, options, Calendar, CrowdUses.None, new Random(1), settings is null ? null : new TestKnobs(settings));

    private static LoDeClassicVirtualTop LoDeTop(bool topOn, BotGameSettings? settings) =>
        new(null!, null!, null!, Calendar, CrowdUses.None, topOn, settings is null ? null : new TestKnobs(settings));

    private static LoDeChatRoom ChatRoom(BotGameSettings? settings, int lines)
    {
        var clock = new FakeTimeProvider(Evening);
        var room = new LoDeChatRoom(
            LoDeClassicHosting.ChatRoom, LoDeClassicHosting.WarningName, clock, new NoBus(), NullLogger<LoDeChatRoom>.Instance, LoDeClassicOptions.GameId,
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

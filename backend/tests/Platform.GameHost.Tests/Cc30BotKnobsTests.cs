using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Keno;
using Platform.GameHost.Games.Roulette;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.Xeng;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Games.Xeng;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The five cc30 tables with a virtual table — Sicbo 407, Baccarat Kim Tài 420, Roulette 427, Xèng 404, Keno 415 — follow the bot
/// settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3, §7): read where they are used, so a change applies at once (a top's, from the next day);
/// without them (every other test) each table does as before. Their chat is kept across a deploy (§7.2): read back with its own time,
/// and served to a joining client.
/// </summary>
public sealed class Cc30BotKnobsTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam: the tables near their fullest.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero);

    /// <summary>03:00 in Vietnam: the shared day at its thinnest.</summary>
    private static readonly DateTimeOffset SmallHours = new(2026, 11, 18, 20, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Games => ["Sicbo", "Baccarat", "Roulette", "Xeng", "Keno"];

    [Theory]
    [MemberData(nameof(Games))]
    public void With_nobody_at_the_table_the_guests_keep_quiet_unless_the_settings_have_them_talk_unwatched(string game)
    {
        // Without the settings, or with them saying so: as before, nothing is said to nobody.
        Assert.Empty(Talk(Table.Of(game, null)));
        Assert.Empty(Talk(Table.Of(game, Knobs(game, settings => settings with { TalkUnwatched = false }))));

        // The seed's: they talk with nobody here, and the table's history keeps it for whoever comes.
        var lines = Talk(Table.Of(game, Knobs(game, settings => settings)));
        Assert.Equal(7, lines.Count);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void The_settings_switch_the_chat_set_its_rate_and_its_icons_and_without_them_the_options_do(string game)
    {
        // A player at the table: as before without the settings, the seven seated guests each say a line in a minute.
        Assert.Equal(7, Talk(Table.Of(game, null), player: true).Count);
        Assert.Equal(7, Talk(Table.Of(game, Knobs(game, settings => settings)), player: true).Count);

        // The compose line gone (the option off): the settings' switch rules; without them, silent as before.
        Assert.Equal(7, Talk(Table.Of(game, Knobs(game, settings => settings), chat: false), player: true).Count);
        Assert.Empty(Talk(Table.Of(game, null, chat: false), player: true));

        // Off, hidden, or no line an hour: silent.
        Assert.Empty(Talk(Table.Of(game, Knobs(game, settings => settings with { ChatOn = false })), player: true));
        Assert.Empty(Talk(Table.Of(game, Knobs(game, settings => settings with { Visible = false })), player: true));
        Assert.Empty(Talk(Table.Of(game, Knobs(game, settings => settings with { ChatPerHour = 0 })), player: true));

        // One line a minute: a burst of one and the minute's line at most.
        Assert.InRange(Talk(Table.Of(game, Knobs(game, settings => settings with { ChatPerHour = 60 })), player: true).Count, 1, 2);

        // Every line an icon at 1000 per mille, none at 0.
        var icons = Talk(Table.Of(game, Knobs(game, settings => settings with { IconPermille = 1_000 })), player: true);
        Assert.Equal(7, icons.Count);
        Assert.All(icons, text => Assert.StartsWith(Cc30Wire.EmotionPrefix, text, StringComparison.Ordinal));
        var words = Talk(Table.Of(game, Knobs(game, settings => settings with { IconPermille = 0 })), player: true);
        Assert.Equal(7, words.Count);
        Assert.DoesNotContain(words, text => text.StartsWith(Cc30Wire.EmotionPrefix, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public async Task The_rooms_lines_come_back_after_a_deploy_in_order_with_their_time_and_a_joining_client_gets_them(string game)
    {
        var clock = new FakeTimeProvider(Evening);
        var store = new KeptTails();
        var gameId = Table.GameIdOf(game);
        store.Put(
            gameId,
            string.Empty,
            Kept("blue:9:1", Evening.AddHours(-2), "too old"),
            Kept("blue:9:2", Evening.AddMinutes(-10), "ten minutes ago"),
            Kept("blue:9:3", Evening.AddMinutes(-5), "five minutes ago"));
        var tails = store.Tails(clock, "green");
        var table = Table.Of(game, null, clock, tails);

        // A player's line before the read came back; then the read: the old lines before it, by their time, the one past an hour gone.
        table.Tell(PlayerId, "player", "hello");
        await table.Restore(Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        table.Tell(PlayerId, "player", "again");
        Assert.Equal(["ten minutes ago", "five minutes ago", "hello", "again"], [.. table.History().Select(TextOf)]);

        // Merged back with their origins and their own time — each line once —: the next deploy reads the same.
        await tails.WriteAsync(Ct);
        var written = store.Of(gameId, string.Empty);
        Assert.Equal(["blue:9:1", "blue:9:2", "blue:9:3"], [.. written.Take(3).Select(line => line.Origin)]);
        Assert.Equal(
            [Evening.AddHours(-2), Evening.AddMinutes(-10), Evening.AddMinutes(-5), Evening, Evening.AddSeconds(1)], [.. written.Select(line => line.At)]);
        Assert.All(written.Skip(3), line => Assert.StartsWith("green:", line.Origin, StringComparison.Ordinal));
        Assert.Equal(["hello", "again"], [.. written.Skip(3).Select(line => TextOf(line.Body))]);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void A_joining_client_gets_the_settings_history_lines_and_the_table_keeps_at_least_its_own(string game)
    {
        var clock = new FakeTimeProvider(Evening);
        var few = Table.Of(game, Knobs(game, settings => settings with { HistoryLines = 2 }), clock);
        var many = Table.Of(game, Knobs(game, settings => settings with { HistoryLines = 60 }), clock);
        var none = Table.Of(game, null, clock);
        for (var i = 0; i < 70; i++)
        {
            few.Tell(PlayerId, "player", $"line {i}");
            many.Tell(PlayerId, "player", $"line {i}");
            none.Tell(PlayerId, "player", $"line {i}");
        }

        Assert.Equal(["line 68", "line 69"], [.. few.History().Select(TextOf)]);
        Assert.Equal(60, many.History().Count);
        Assert.Equal("line 10", TextOf(many.History()[0]));
        Assert.Equal(40, none.History().Count);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void The_audience_its_peak_and_the_guests_bet_share_follow_the_settings_and_without_them_the_seed(string game)
    {
        var none = Table.Of(game, null);
        var seed = Table.Of(game, Knobs(game, settings => settings));
        Assert.Equal(none.Audience(Evening), seed.Audience(Evening));
        Assert.Equal(none.FullnessAt(Evening), seed.FullnessAt(Evening));
        Assert.Equal(none.BetPercent(), seed.BetPercent());
        Assert.InRange(none.Audience(Evening), 950, 1_050);

        // Twice the peak: twice the audience, as full a table.
        var doubled = Table.Of(game, Knobs(game, settings => settings with { AudiencePeak = 2_000 }));
        Assert.InRange(doubled.Audience(Evening), 1_900, 2_100);
        Assert.Equal(seed.FullnessAt(Evening), doubled.FullnessAt(Evening), 2);

        // The game's own day: full at 03:00 too.
        var allDay = Table.Of(game, Knobs(game, settings => settings with { Day = BotKnobs.FullAllDay }));
        Assert.InRange(allDay.Audience(SmallHours), 950, 1_050);
        Assert.InRange(none.Audience(SmallHours), 250, 350);

        // No peak: no audience, the least fullness. Hidden: nobody shown, no audience.
        var noPeak = Table.Of(game, Knobs(game, settings => settings with { AudiencePeak = 0 }));
        Assert.Equal(0, noPeak.Audience(Evening));
        Assert.Equal(0.05, noPeak.FullnessAt(Evening));
        var hidden = Table.Of(game, Knobs(game, settings => settings with { Visible = false }));
        Assert.Equal(0, hidden.Audience(Evening));
        Assert.False(hidden.Shows());
        Assert.True(seed.Shows());

        Assert.Equal(30, Table.Of(game, Knobs(game, settings => settings with { BetPercent = 30 })).BetPercent());
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void A_round_planned_with_no_bet_share_seats_guests_that_never_bet_and_with_all_of_it_they_do(string game)
    {
        Assert.Equal(0, Table.SeatedBets(game, 0));
        Assert.True(Table.SeatedBets(game, 100) >= 7);
    }

    [Theory]
    [MemberData(nameof(Games))]
    public async Task The_top_shows_no_racer_while_the_settings_hide_the_bots_or_its_top_and_its_leader_goes_by_the_days_settings(string game)
    {
        // Hidden, or its top off, now: no racer — before any read (the top has no store here).
        Assert.Empty(await Table.TopAsync(game, Knobs(game, settings => settings with { Visible = false }), Evening));
        Assert.Empty(await Table.TopAsync(game, Knobs(game, settings => settings with { TopOn = false }), Evening));

        // The day's leader: between the settings' least and most as they stood when the day began; the seed's without them.
        var day = Calendar.BusinessDayOf(Evening);
        var onDay = Knobs(game, settings => settings with { LeaderLeast = 7_000_000_000, LeaderMost = 7_000_000_000 }).Now(Table.GameIdOf(game));
        Assert.Equal(7_000_000_000, Table.Leader(game, day, onDay));
        Assert.InRange(Table.Leader(game, day, null), 300_000_000, 1_000_000_000);
        Assert.Equal(Table.Leader(game, day, null), Table.Leader(game, day, BotKnobs.Cc30(Table.GameIdOf(game))));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void The_top_is_switched_by_the_settings_even_with_its_compose_line_gone_and_without_them_by_the_option(string game)
    {
        // The compose line gone (the option off): the admin's switch rules.
        Assert.True(Table.TopShows(game, Knobs(game, settings => settings), virtualTop: false));
        Assert.False(Table.TopShows(game, Knobs(game, settings => settings with { TopOn = false }), virtualTop: true));
        Assert.True(Table.TopShows(game, Knobs(game, settings => settings with { TopOn = null }), virtualTop: true));
        Assert.False(Table.TopShows(game, Knobs(game, settings => settings with { Visible = false }), virtualTop: true));

        // Without the settings: the option, as before.
        Assert.True(Table.TopShows(game, null, virtualTop: true));
        Assert.False(Table.TopShows(game, null, virtualTop: false));
    }

    // Seven guests seated, ticked as the narrator ticks them for a minute of round 1: the texts the table kept.
    private static List<string> Talk(Table table, bool player = false)
    {
        if (player)
        {
            table.PlayerJoins();
        }

        table.SeatGuests(7);
        for (var i = 0; i < 240; i++)
        {
            table.Tick(1);
            table.Clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        return [.. table.History().Select(TextOf)];
    }

    private static FixedKnobs Knobs(string game, Func<BotGameSettings, BotGameSettings> change) => new(change(BotKnobs.Cc30(Table.GameIdOf(game))));

    private static ChatTailLine Kept(string origin, DateTimeOffset at, string text) => new(origin, at, new JsonObject
    {
        ["senderName"] = "someone",
        ["content"] = $"77:::{text}",
        ["groupId"] = "table",
        ["av"] = "avatar_01",
    });

    // A history line's text: what follows the writer's id.
    private static string TextOf(JsonNode? line)
    {
        var content = line!["content"]!.GetValue<string>();
        return content[(content.IndexOf(Cc30Wire.ChatIdSeparator, StringComparison.Ordinal) + Cc30Wire.ChatIdSeparator.Length)..];
    }

    /// <summary>One host's table of a game, as its parts are wired in production, behind one face for the five games.</summary>
    private sealed class Table
    {
        public required FakeTimeProvider Clock { get; init; }

        public required Action<int> SeatGuests { get; init; }

        public required Action<long> Tick { get; init; }

        public required Action PlayerJoins { get; init; }

        public required Func<JsonArray> History { get; init; }

        public required Action<long, string, string> Tell { get; init; }

        public required Func<CancellationToken, Task> Restore { get; init; }

        public required Func<DateTimeOffset, int> Audience { get; init; }

        public required Func<DateTimeOffset, double> FullnessAt { get; init; }

        public required Func<int> BetPercent { get; init; }

        public required Func<bool> Shows { get; init; }

        public static short GameIdOf(string game) => game switch
        {
            "Sicbo" => SicboRoundStore.GameId,
            "Baccarat" => BaccaratOptions.KimTai.GameId,
            "Roulette" => RouletteOptions.ThreeD.GameId,
            "Xeng" => XengOptions.TaiXiu.GameId,
            "Keno" => KenoOptions.Approved.GameId,
            _ => throw new ArgumentOutOfRangeException(nameof(game)),
        };

        public static Table Of(string game, IBotKnobs? knobs, FakeTimeProvider? clock = null, BotChatTails? tails = null, bool chat = true)
        {
            clock ??= new FakeTimeProvider(Evening);
            var cc30 = new Cc30Clock(clock);
            var balances = new PlayerBalances(PlayerId, 500_000_000, 1, 0, 1);
            const double Least = 0.05;
            switch (game)
            {
                case "Sicbo":
                {
                    var options = SicboBotOptions.FromConfiguration(chat ? On(SicboBotOptions.EnabledKey, SicboBotOptions.ChatEnabledKey) : On(SicboBotOptions.EnabledKey));
                    var room = new SicboRoom(cc30, tails, knobs);
                    var chatter = new SicboBotChatter(room, options, clock, NullLogger.Instance, new Random(7), knobs);
                    var crowd = new SicboCrowd(options, Calendar, CrowdUses.None, knobs);
                    return new Table
                    {
                        Clock = clock,
                        SeatGuests = n => room.Seat([.. Enumerable.Range(1, n).Select(id => new SicboGuest(id, $"guest{id}", 50_000_000 + id))]),
                        Tick = chatter.Tick,
                        PlayerJoins = () => room.Join(PlayerId, "player", balances),
                        History = room.ChatHistory,
                        Tell = room.Tell,
                        Restore = room.RestoreChatAsync,
                        Audience = crowd.Audience,
                        FullnessAt = at => crowd.FullnessAt(at, Least),
                        BetPercent = () => crowd.BetPercent,
                        Shows = () => crowd.Shows,
                    };
                }

                case "Baccarat":
                {
                    var options = BaccaratBotOptions.FromConfiguration(chat ? On(BaccaratBotOptions.EnabledKey, BaccaratBotOptions.ChatEnabledKey) : On(BaccaratBotOptions.EnabledKey));
                    var room = new BaccaratRoom(cc30, BaccaratOptions.KimTai.GameId, tails, knobs);
                    var chatter = new BaccaratBotChatter(room, options, clock, NullLogger.Instance, new Random(7), knobs);
                    var crowd = new BaccaratCrowd(BaccaratOptions.KimTai, options, Calendar, CrowdUses.None, knobs);
                    return new Table
                    {
                        Clock = clock,
                        SeatGuests = n => room.Seat([.. Enumerable.Range(1, n).Select(id => new BaccaratGuest(id, $"guest{id}", 50_000_000 + id))]),
                        Tick = chatter.Tick,
                        PlayerJoins = () => room.Join(PlayerId, "player", balances),
                        History = room.ChatHistory,
                        Tell = room.Tell,
                        Restore = room.RestoreChatAsync,
                        Audience = crowd.Audience,
                        FullnessAt = at => crowd.FullnessAt(at, Least),
                        BetPercent = () => crowd.BetPercent,
                        Shows = () => crowd.Shows,
                    };
                }

                case "Roulette":
                {
                    var options = RouletteBotOptions.FromConfiguration(chat ? On(RouletteBotOptions.EnabledKey, RouletteBotOptions.ChatEnabledKey) : On(RouletteBotOptions.EnabledKey));
                    var room = new RouletteRoom(cc30, RouletteOptions.ThreeD.GameId, tails, knobs);
                    var chatter = new RouletteBotChatter(room, options, clock, NullLogger.Instance, new Random(7), knobs);
                    var crowd = new RouletteCrowd(RouletteOptions.ThreeD, options, Calendar, CrowdUses.None, knobs);
                    return new Table
                    {
                        Clock = clock,
                        SeatGuests = n => room.Seat([.. Enumerable.Range(1, n).Select(id => new RouletteGuest(id, $"guest{id}", 50_000_000 + id))]),
                        Tick = chatter.Tick,
                        PlayerJoins = () => room.Join(PlayerId, "player", balances),
                        History = room.ChatHistory,
                        Tell = room.Tell,
                        Restore = room.RestoreChatAsync,
                        Audience = crowd.Audience,
                        FullnessAt = at => crowd.FullnessAt(at, Least),
                        BetPercent = () => crowd.BetPercent,
                        Shows = () => crowd.Shows,
                    };
                }

                case "Xeng":
                {
                    var options = XengBotOptions.FromConfiguration(chat ? On(XengBotOptions.EnabledKey, XengBotOptions.ChatEnabledKey) : On(XengBotOptions.EnabledKey));
                    var room = new XengRoom(cc30, XengOptions.TaiXiu.GameId, tails, knobs);
                    var chatter = new XengBotChatter(room, options, clock, NullLogger.Instance, new Random(7), knobs);
                    var crowd = new XengCrowd(XengOptions.TaiXiu, options, Calendar, CrowdUses.None, knobs);
                    return new Table
                    {
                        Clock = clock,
                        SeatGuests = n => room.Seat([.. Enumerable.Range(1, n).Select(id => new XengGuest(id, $"guest{id}", 50_000_000 + id))]),
                        Tick = chatter.Tick,
                        PlayerJoins = () => room.Join(PlayerId, "player", balances),
                        History = room.ChatHistory,
                        Tell = room.Tell,
                        Restore = room.RestoreChatAsync,
                        Audience = crowd.Audience,
                        FullnessAt = at => crowd.FullnessAt(at, Least),
                        BetPercent = () => crowd.BetPercent,
                        Shows = () => crowd.Shows,
                    };
                }

                case "Keno":
                {
                    var options = KenoBotOptions.FromConfiguration(chat ? On(KenoBotOptions.EnabledKey, KenoBotOptions.ChatEnabledKey) : On(KenoBotOptions.EnabledKey));
                    var room = new KenoRoom(cc30, KenoOptions.Approved.GameId, tails, knobs);
                    var chatter = new KenoBotChatter(room, options, clock, NullLogger.Instance, new Random(7), knobs);
                    var crowd = new KenoCrowd(KenoOptions.Approved, options, Calendar, CrowdUses.None, knobs);
                    return new Table
                    {
                        Clock = clock,
                        SeatGuests = n => room.Seat([.. Enumerable.Range(1, n).Select(id => new KenoGuest(id, $"guest{id}", 50_000_000 + id))]),
                        Tick = chatter.Tick,
                        PlayerJoins = () => room.Join(PlayerId, "player", balances),
                        History = room.ChatHistory,
                        Tell = room.Tell,
                        Restore = room.RestoreChatAsync,
                        Audience = crowd.Audience,
                        FullnessAt = at => crowd.FullnessAt(at, Least),
                        BetPercent = () => crowd.BetPercent,
                        Shows = () => crowd.Shows,
                    };
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(game));
            }
        }

        /// <summary>How many bets the seated guests of a full table's round make, planned with <paramref name="betPercent"/>.</summary>
        public static int SeatedBets(string game, int betPercent)
        {
            var window = TimeSpan.FromSeconds(25);
            static long Money(long id) => id * 50_000_000;
            var at = Evening;
            return game switch
            {
                "Sicbo" => SicboVirtualPlan.ForRound(
                        1, window, SicboNarrator.BettingFrame, [.. Ids().Select(id => new SicboBot(id, $"guest{id}"))], 1.0, 7, 0, Money, betPercent)
                    .Frames.Sum(frame => frame.Guests.Count),
                "Baccarat" => BaccaratVirtualPlan.ForRound(
                        1, window, BaccaratNarrator.BettingFrame, [.. Ids().Select(id => new BaccaratCrowdName(id, $"guest{id}", at))], 1.0, 7, 0,
                        BaccaratOptions.KimTai.Limits, Money, betPercent)
                    .Frames.Sum(frame => frame.Guests.Count),
                "Roulette" => RouletteVirtualPlan.ForRound(
                        1, window, RouletteNarrator.BettingFrame, [.. Ids().Select(id => new RouletteCrowdName(id, $"guest{id}", at))], 1.0, 7, 0,
                        RouletteOptions.ThreeD.Limits, [7, 17, 27], Money, betPercent)
                    .Frames.Sum(frame => frame.Guests.Count),
                "Xeng" => XengVirtualPlan.ForRound(
                        1, window, XengNarrator.BettingFrame, [.. Ids().Select(id => new XengCrowdName(id, $"guest{id}", at))], 1.0, 7, 0,
                        XengOptions.TaiXiu.Limits, Money, betPercent)
                    .Frames.Sum(frame => frame.Guests.Count),
                "Keno" => KenoVirtualPlan.ForRound(
                        1, window, KenoNarrator.BettingEvery, [.. Ids().Select(id => new KenoCrowdName(id, $"guest{id}", at))], 1.0, 7, 0,
                        KenoOptions.Approved.Limits, [7, 17, 27], Money, betPercent)
                    .Frames.Sum(frame => frame.Guests.Count),
                _ => throw new ArgumentOutOfRangeException(nameof(game)),
            };

            static IEnumerable<long> Ids() => Enumerable.Range(1, 20).Select(id => (long)id);
        }

        /// <summary>The top's racers' amounts at <paramref name="now"/> with <paramref name="knobs"/>: a top without a store, so only before any read.</summary>
        public static async Task<IReadOnlyList<long>> TopAsync(string game, IBotKnobs knobs, DateTimeOffset now) => game switch
        {
            "Sicbo" => [.. (await new SicboVirtualTop(null!, null!, Calendar, CrowdUses.None, knobs).StandingsAsync(now, Ct)).Select(winner => winner.Net)],
            "Baccarat" => [.. (await new BaccaratVirtualTop(null!, null!, BaccaratOptions.KimTai, Calendar, CrowdUses.None, knobs).StandingsAsync(now, Ct)).Select(winner => winner.Net)],
            "Roulette" => [.. (await new RouletteVirtualTop(null!, null!, RouletteOptions.ThreeD, Calendar, CrowdUses.None, knobs).StandingsAsync(now, Ct)).Select(winner => winner.Net)],
            "Xeng" => [.. (await new XengVirtualTop(null!, null!, XengOptions.TaiXiu, Calendar, CrowdUses.None, knobs).StandingsAsync(now, Ct)).Select(winner => winner.Net)],
            "Keno" => [.. (await new KenoVirtualTop(null!, null!, KenoOptions.Approved, Calendar, CrowdUses.None, knobs).StandingsAsync(now, Ct)).Select(winner => winner.Net)],
            _ => throw new ArgumentOutOfRangeException(nameof(game)),
        };

        /// <summary>Whether the game's top shows its racers now, its option <c>VirtualTopEnabled</c> as <paramref name="virtualTop"/> says.</summary>
        public static bool TopShows(string game, IBotKnobs? knobs, bool virtualTop)
        {
            string[] keys = virtualTop ? ["Enabled", "VirtualTopEnabled"] : ["Enabled"];
            IConfiguration Bots(string prefix) => On([.. keys.Select(key => $"{prefix}:Bots:{key}")]);
            return game switch
            {
                "Sicbo" => new SicboVirtualTop(null!, null!, Calendar, CrowdUses.None, knobs, SicboBotOptions.FromConfiguration(Bots("Sicbo"))).Shows(),
                "Baccarat" => new BaccaratVirtualTop(null!, null!, BaccaratOptions.KimTai, Calendar, CrowdUses.None, knobs, BaccaratBotOptions.FromConfiguration(Bots("Baccarat"))).Shows(),
                "Roulette" => new RouletteVirtualTop(null!, null!, RouletteOptions.ThreeD, Calendar, CrowdUses.None, knobs, RouletteBotOptions.FromConfiguration(Bots("Roulette"))).Shows(),
                "Xeng" => new XengVirtualTop(null!, null!, XengOptions.TaiXiu, Calendar, CrowdUses.None, knobs, XengBotOptions.FromConfiguration(Bots("Xeng"))).Shows(),
                "Keno" => new KenoVirtualTop(null!, null!, KenoOptions.Approved, Calendar, CrowdUses.None, knobs, KenoBotOptions.FromConfiguration(Bots("Keno"))).Shows(),
                _ => throw new ArgumentOutOfRangeException(nameof(game)),
            };
        }

        /// <summary>The total the day's leader ends <paramref name="day"/> with, under the settings as they stood when it began.</summary>
        public static long Leader(string game, DateOnly day, BotGameSettings? onDay)
        {
            var at = Evening;
            return game switch
            {
                "Sicbo" => SicboVirtualTop.RacersOf(day, [new SicboBot(42, "leader")], 1, SicboVirtualTop.RaceOn(onDay))[0].Total,
                "Baccarat" => BaccaratVirtualTop.RacersOf(day, [new BaccaratCrowdName(42, "leader", at)], 1, BaccaratVirtualTop.RaceOn(onDay))[0].Total,
                "Roulette" => RouletteVirtualTop.RacersOf(day, [new RouletteCrowdName(42, "leader", at)], 1, RouletteVirtualTop.RaceOn(onDay))[0].Total,
                "Xeng" => XengVirtualTop.RacersOf(day, [new XengCrowdName(42, "leader", at)], 1, XengVirtualTop.RaceOn(onDay))[0].Total,
                "Keno" => KenoVirtualTop.RacersOf(day, [new KenoCrowdName(42, "leader", at)], 1, KenoVirtualTop.RaceOn(onDay))[0].Total,
                _ => throw new ArgumentOutOfRangeException(nameof(game)),
            };
        }

        private static IConfiguration On(params string[] keys) =>
            new ConfigurationBuilder().AddInMemoryCollection(keys.Select(key => new KeyValuePair<string, string?>(key, "true"))).Build();
    }
}

using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The crowd's names chat in the face bots' place (P7d; owner, 2026-10-16: "Tên đám đông chat"): with the face bots off and
/// their chat on, idle lines come from crowd names in the room now — made before now, present now as the round's crowd draws
/// its names, held by no other game — at the face bots' cadence and within the same room budget, and a big name calls its big
/// entry's side now and then. Their chat off, or the face bots on, the crowd says nothing.
/// </summary>
public sealed class TaiXiuCrowdChatterTests
{
    private const long RoundId = 77;

    private const double Presence = 0.3;

    // 20:00 in Vietnam: a busy hour, far from a business day's edge.
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 13, 0, 0, TimeSpan.Zero);

    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 2,000 names made the day before, and 50 made half an hour into the tests: those speak only once made.
    private static readonly IReadOnlyList<CrowdIdentity> Identities =
    [
        .. Enumerable.Range(1, 2_000).Select(i => new CrowdIdentity(700_000 + i, Start.AddDays(-1))),
        .. Enumerable.Range(1, 50).Select(i => new CrowdIdentity(800_000 + i, Start.AddMinutes(30))),
    ];

    private static readonly Dictionary<long, CrowdIdentity> ById = Identities.ToDictionary(identity => identity.Id);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void With_the_face_bots_off_idle_lines_come_from_crowd_names_in_the_room_now_at_the_face_bots_cadence()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: true);
        crowd.SetRoom(RoundId, Identities, Presence);

        RunFor(crowd, clock, TimeSpan.FromHours(1));

        var lines = chat.Lines;
        Assert.True(crowd.On);
        // A line every 3 to 6 s: some 800 in the hour — within the budget of 20 a minute, so the cadence alone sets the pace.
        Assert.InRange(lines.Count, 600, 1_000);
        Assert.All(lines, line =>
        {
            Assert.True(ById.TryGetValue(line.PlayerId, out var identity), $"{line.PlayerId} is no crowd name of the room");
            Assert.True(identity.CreatedAt < line.At, $"{line.PlayerId} spoke at {line.At}, before it was made");
            Assert.True(CrowdSplit.Present(line.PlayerId, line.At, Presence), $"{line.PlayerId} spoke at {line.At}, out of the room");
        });
        // Never two idle lines closer than the face bots' least gap.
        Assert.All(lines.Zip(lines.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At >= TaiXiuClassicBotDirector.IdleChatEvery));
        // Many voices — the room changes as names come and go — those made half-way among them once made.
        Assert.True(lines.Select(line => line.PlayerId).Distinct().Count() >= 200);
        Assert.Contains(lines, line => line.PlayerId > 800_000);
    }

    [Fact]
    public void A_name_another_game_holds_now_never_speaks_here()
    {
        // Bầu Cua seats 200 and holds up to 500 guests, Sicbo races 400 a day: about a third of the names are elsewhere.
        var uses = CrowdUses.From(Configuration(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "2050",
            ["Crowd:Uses:16:Seats:Size"] = "200",
            ["Crowd:Uses:16:Guests:Size"] = "500",
            ["Crowd:Uses:407:Racers:Size"] = "400",
        }));
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: true, uses: uses);
        crowd.SetRoom(RoundId, Identities, Presence);

        RunFor(crowd, clock, TimeSpan.FromHours(1));

        Assert.True(Identities.Count(identity => !CrowdNames.IsFree(identity.Id, Start, uses, Vietnam)) >= 500);
        Assert.InRange(chat.Lines.Count, 600, 1_000);
        Assert.All(chat.Lines, line => Assert.True(CrowdNames.IsFree(line.PlayerId, line.At, uses, Vietnam), $"{line.PlayerId} is held elsewhere at {line.At}"));
    }

    [Fact]
    public void With_their_chat_off_the_crowd_says_nothing()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: false);
        crowd.SetRoom(RoundId, Identities, Presence);

        RunFor(crowd, clock, TimeSpan.FromMinutes(10));
        BigEntries(crowd, clock, 100);

        Assert.False(crowd.On);
        Assert.Empty(chat.Lines);
    }

    [Fact]
    public void With_the_face_bots_on_the_crowd_says_nothing_they_chat_as_before()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: true, chatEnabled: true);
        crowd.SetRoom(RoundId, Identities, Presence);

        RunFor(crowd, clock, TimeSpan.FromMinutes(10));
        BigEntries(crowd, clock, 100);

        Assert.False(crowd.On);
        Assert.Empty(chat.Lines);
    }

    [Fact]
    public void Without_a_round_of_the_crowd_in_progress_nobody_speaks()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: true);

        // No round drawn yet; then one drawn, but the round read is the next one (its crowd off) or none; then an empty room.
        RunFor(crowd, clock, TimeSpan.FromMinutes(1));
        crowd.SetRoom(RoundId, Identities, Presence);
        RunFor(crowd, clock, TimeSpan.FromMinutes(1), RoundId + 1);
        RunFor(crowd, clock, TimeSpan.FromMinutes(1), null);
        crowd.SetRoom(RoundId + 1, Identities, 0);
        RunFor(crowd, clock, TimeSpan.FromMinutes(1), RoundId + 1);
        Assert.Empty(chat.Lines);

        // Its own round, its room full enough: it speaks.
        crowd.SetRoom(RoundId + 2, Identities, Presence);
        RunFor(crowd, clock, TimeSpan.FromMinutes(1), RoundId + 2);
        Assert.NotEmpty(chat.Lines);
    }

    [Fact]
    public void A_big_entry_has_its_big_name_call_its_side_now_and_then_as_a_face_bot_calls_its_bet()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: true);
        var big = Identities.First(identity => CrowdSplit.IsBigName(identity.Id)).Id;

        // One entry every 3 s: the budget never stops a call, the chance does.
        BigEntries(crowd, clock, 400, big);

        // 30 in a hundred: 120 of 400, give or take four times its spread.
        Assert.InRange(chat.Lines.Count, 80, 160);
        Assert.All(chat.Lines, line => Assert.Equal(big, line.PlayerId));
    }

    [Fact]
    public void The_crowds_lines_keep_to_the_room_budget()
    {
        var (crowd, chat, clock) = Chatter(botsEnabled: false, chatEnabled: true, perMinute: 6);
        crowd.SetRoom(RoundId, Identities, Presence);
        var big = Identities.First(identity => CrowdSplit.IsBigName(identity.Id)).Id;

        // Ten minutes of idle banter and a big entry every quarter of a second: far more than the budget allows.
        for (var end = clock.GetUtcNow().AddMinutes(10); clock.GetUtcNow() < end; clock.Advance(TimeSpan.FromMilliseconds(250)))
        {
            crowd.Idle(RoundId, clock.GetUtcNow(), Ct);
            crowd.OnBigEntry(big, Side.Xiu, Ct);
        }

        // 6 a minute after a first burst of 5 at the most.
        Assert.InRange(chat.Lines.Count, 55, 65);
    }

    [Fact]
    public void A_big_name_brags_as_a_whale_and_any_other_name_as_a_regular()
    {
        var big = Identities.Where(identity => CrowdSplit.IsBigName(identity.Id)).Select(identity => identity.Id).ToList();

        Assert.InRange(big.Count, 5, 50);
        Assert.All(big, identity => Assert.Equal(BotPersona.Whale, TaiXiuClassicCrowdChatter.PersonaOf(identity)));
        Assert.All(
            Identities.Where(identity => !CrowdSplit.IsBigName(identity.Id)),
            identity => Assert.Equal(BotPersona.Regular, TaiXiuClassicCrowdChatter.PersonaOf(identity.Id)));
        Assert.True(BotPersonas.SlangChance(BotPersona.Whale) > BotPersonas.SlangChance(BotPersona.Regular));
    }

    // The director's reads, every quarter of a second, with the round it read.
    private static void RunFor(TaiXiuClassicCrowdChatter crowd, FakeTimeProvider clock, TimeSpan span, long? round = RoundId)
    {
        for (var end = clock.GetUtcNow() + span; clock.GetUtcNow() < end; clock.Advance(TimeSpan.FromMilliseconds(250)))
        {
            crowd.Idle(round, clock.GetUtcNow(), Ct);
        }
    }

    // Big entries, one every 3 s, on either side.
    private static void BigEntries(TaiXiuClassicCrowdChatter crowd, FakeTimeProvider clock, int count, long identity = 700_001)
    {
        for (var i = 0; i < count; i++)
        {
            crowd.OnBigEntry(identity, i % 2 == 0 ? Side.Tai : Side.Xiu, Ct);
            clock.Advance(TimeSpan.FromSeconds(3));
        }
    }

    private static (TaiXiuClassicCrowdChatter Crowd, RecordingChat Chat, FakeTimeProvider Clock) Chatter(
        bool botsEnabled, bool chatEnabled, int perMinute = TaiXiuBotOptions.DefaultChatPerMinute, CrowdUses? uses = null)
    {
        var clock = new FakeTimeProvider(Start);
        var chat = new RecordingChat(clock);
        var options = TaiXiuBotOptions.FromConfiguration(Configuration(new Dictionary<string, string?>
        {
            [TaiXiuBotOptions.EnabledKey] = botsEnabled ? "true" : "false",
            [TaiXiuBotOptions.ChatEnabledKey] = chatEnabled ? "true" : "false",
            [TaiXiuBotOptions.ChatPerMinuteKey] = perMinute.ToString(CultureInfo.InvariantCulture),
        }));
        var chatter = new TaiXiuBotChatter(chat, options, clock, NullLogger<TaiXiuBotChatter>.Instance);
        return (new TaiXiuClassicCrowdChatter(chatter, options, uses ?? CrowdUses.None, Vietnam), chat, clock);
    }

    private static IConfiguration Configuration(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    private readonly record struct Line(long PlayerId, string Body, DateTimeOffset At);

    /// <summary>The chat's lines as written, each with the clock's time: written at once, as the chatter asks.</summary>
    private sealed class RecordingChat(TimeProvider time) : ITaiXiuChat
    {
        private readonly List<Line> _lines = [];

        public IReadOnlyList<Line> Lines
        {
            get
            {
                lock (_lines)
                {
                    return [.. _lines];
                }
            }
        }

        public Task PostAsync(long playerId, string body, CancellationToken cancellationToken)
        {
            lock (_lines)
            {
                _lines.Add(new Line(playerId, body, time.GetUtcNow()));
            }

            return Task.CompletedTask;
        }

        public Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

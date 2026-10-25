using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bot personas (P7a, owner 2026-10-12): a stable tier per bot from its id — a few whales, a middle, most regulars — and a
/// stake clamped to the tier, so the bettor crowd and the leaderboard look like a real room.
/// </summary>
public sealed class BotPersonaTests
{
    [Fact]
    public void The_tier_is_stable_and_spread_roughly_five_twentyfive_seventy()
    {
        var count = new Dictionary<BotPersona, int>();
        for (long id = 1; id <= 10_000; id++)
        {
            var tier = BotPersonas.Of(id);
            Assert.Equal(tier, BotPersonas.Of(id)); // stable
            count[tier] = count.GetValueOrDefault(tier) + 1;
        }

        // ~5% whale, ~25% mid, ~70% regular — within a loose band (the hash is well spread, not exact).
        Assert.InRange(count[BotPersona.Whale], 300, 800);
        Assert.InRange(count[BotPersona.Mid], 2_000, 3_000);
        Assert.InRange(count[BotPersona.Regular], 6_500, 7_500);
    }

    [Fact]
    public void A_stake_is_clamped_to_the_tier_and_never_below_the_minimum()
    {
        const long minimum = 10_000;
        // A huge base (as the plan's multiplier can produce) is capped per tier; a whale may bet big, a regular stays small.
        Assert.Equal(1_500_000, BotPersonas.Stake(BotPersona.Regular, 50_000_000, minimum));
        Assert.Equal(6_000_000, BotPersonas.Stake(BotPersona.Mid, 50_000_000, minimum));
        Assert.Equal(20_000_000, BotPersonas.Stake(BotPersona.Whale, 50_000_000, minimum));
        // A small base is left alone (not forced up), but never below the minimum.
        Assert.Equal(200_000, BotPersonas.Stake(BotPersona.Regular, 200_000, minimum));
        Assert.Equal(minimum, BotPersonas.Stake(BotPersona.Whale, 1, minimum));
    }
}

/// <summary>
/// The bot chatter's budget (P7a.3): a room-wide token bucket, so bot chat is bounded near TaiXiu:Bots:ChatPerMinute no
/// matter how many bots call it, and nothing is said when chat is off.
/// </summary>
public sealed class TaiXiuBotChatterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TaiXiuBotOptions Options(bool chatEnabled, int perMinute) =>
        TaiXiuBotOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [TaiXiuBotOptions.ChatEnabledKey] = chatEnabled ? "true" : "false",
                [TaiXiuBotOptions.ChatPerMinuteKey] = perMinute.ToString(System.Globalization.CultureInfo.InvariantCulture),
            })
            .Build());

    [Fact]
    public async Task Off_says_nothing()
    {
        var chat = new CountingChat();
        var chatter = new TaiXiuBotChatter(chat, Options(chatEnabled: false, 20), new FakeTimeProvider(), NullLogger<TaiXiuBotChatter>.Instance);

        for (var i = 0; i < 50; i++)
        {
            Assert.False(await chatter.TrySayAsync(1, TaiXiuChatEvent.Idle, allowSlang: false, Ct));
        }

        Assert.Equal(0, chat.Posts);
    }

    [Fact]
    public async Task A_burst_is_bounded_then_it_refills_on_the_clock()
    {
        var chat = new CountingChat();
        var clock = new FakeTimeProvider();
        var chatter = new TaiXiuBotChatter(chat, Options(chatEnabled: true, 20), clock, NullLogger<TaiXiuBotChatter>.Instance);

        // A flood at one instant is capped at the small burst, not 50.
        var burst = 0;
        for (var i = 0; i < 50; i++)
        {
            if (await chatter.TrySayAsync(1, TaiXiuChatEvent.Idle, allowSlang: true, Ct))
            {
                burst++;
            }
        }

        Assert.InRange(burst, 1, 5);

        // A second of the clock refills about a third of a token (20/min); three seconds buys at least one more line.
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.True(await chatter.TrySayAsync(1, TaiXiuChatEvent.Idle, allowSlang: true, Ct));
    }

    [Fact]
    public async Task Over_a_minute_of_steady_demand_the_rate_stays_near_the_budget()
    {
        var chat = new CountingChat();
        var clock = new FakeTimeProvider();
        var chatter = new TaiXiuBotChatter(chat, Options(chatEnabled: true, 20), clock, NullLogger<TaiXiuBotChatter>.Instance);

        // Ask once a second for a minute: a budget of 20/min keeps it well under the 60 asks, and not starved.
        for (var second = 0; second < 60; second++)
        {
            await chatter.TrySayAsync(1, TaiXiuChatEvent.Idle, allowSlang: true, Ct);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.InRange(chat.Posts, 12, 30);
    }

    private sealed class CountingChat : ITaiXiuChat
    {
        private int _posts;

        public int Posts => Volatile.Read(ref _posts);

        public Task PostAsync(long playerId, string body, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _posts);
            return Task.CompletedTask;
        }

        public Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

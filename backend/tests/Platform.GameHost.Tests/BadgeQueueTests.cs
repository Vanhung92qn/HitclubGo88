using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The asks of lobby LogIns for their bell and news mark (<see cref="BadgeQueue"/>; docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4):
/// bounded — a full queue drops the ask, counts it and says so a line a minute at most, never waiting; taken in the order they
/// came, a batch at a time; each carrying the badge events that had reached its lobby.
/// </summary>
public sealed class BadgeQueueTests
{
    private static string Dropped(int heldBack) =>
        $"A lobby's badges were not asked for: 32768 asks already wait ({heldBack} more dropped since the last line); each comes with its player's next mail event, inbox read or LogIn";

    [Fact]
    public void A_full_queue_drops_an_ask_counts_it_and_says_so_a_line_a_minute_at_most()
    {
        using var metrics = new RealtimeMetrics(TestMeterFactory.Shared);
        using var numbers = new MeterRecorder(metrics.Meter);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var logs = new Lines();
        var queue = new BadgeQueue(metrics, clock, logs);
        var member = new LobbyDirectory().Join(1, new Listener());
        for (var ask = 0; ask < 32_768; ask++)
        {
            queue.Ask(member);
        }

        queue.Ask(member);
        queue.Ask(member);
        clock.Advance(TimeSpan.FromMinutes(1));
        queue.Ask(member);

        Assert.Equal((32_768.0, 3.0), (numbers.Sum("realtime.badge.asks", "queued"), numbers.Sum("realtime.badge.asks", "dropped")));
        Assert.Equal([Dropped(0), Dropped(1)], logs.All);
        Assert.All(logs.Levels, level => Assert.Equal(LogLevel.Warning, level));
    }

    [Fact]
    public void Asks_are_taken_in_the_order_they_came_a_batch_at_a_time_each_with_the_events_its_lobby_had()
    {
        var queue = new BadgeQueue(RealtimeMetrics.Unread, TimeProvider.System, new Lines());
        var directory = new LobbyDirectory();
        var first = directory.Join(1, new Listener());
        var second = directory.Join(2, new Listener());
        Assert.False(queue.TryTake(1_000, out _));

        queue.Ask(first);
        second.OfferNewNews();
        second.OfferInbox(new(2, NewNews: true));
        queue.Ask(second);
        queue.Ask(first);

        Assert.True(queue.TryTake(2, out var batch));
        Assert.Equal([new BadgeAsk(first, 0), new BadgeAsk(second, 2)], batch);
        Assert.True(queue.TryTake(2, out var rest));
        Assert.Equal([new BadgeAsk(first, 0)], rest);
        Assert.False(queue.TryTake(2, out _));
    }

    private sealed class Listener : ILobbyListener
    {
        public bool BalanceOffered(LobbyMember member) => true;

        public void TickerChanged()
        {
        }

        public void NewsPublished()
        {
        }
    }

    private sealed class Lines : ILogger<BadgeQueue>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Text)> _lines = new();

        public IReadOnlyList<string> All => [.. _lines.Select(line => line.Text)];

        public IReadOnlyList<LogLevel> Levels => [.. _lines.Select(line => line.Level)];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue((logLevel, formatter(state, exception)));
    }
}

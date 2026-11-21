using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The tokens a cc30 socket answers to (owner 2026-10-13, "Gia hạn như live"): its newest and the one before it, no other;
/// a renewal at most once every four minutes — about a dozen tokens an hour a socket at most.
/// </summary>
public sealed class Cc30TokensTests
{
    [Fact]
    public void A_socket_answers_to_its_newest_token_and_the_one_before_it_only()
    {
        var tokens = new Cc30Tokens("a", new FakeTimeProvider());
        Assert.True(tokens.Accepts("a"));
        Assert.False(tokens.Accepts("b"));
        Assert.False(tokens.Accepts(null));

        tokens.Renewed("b");
        Assert.Equal("b", tokens.Current);
        Assert.True(tokens.Accepts("a"));
        Assert.True(tokens.Accepts("b"));

        tokens.Renewed("c");
        Assert.False(tokens.Accepts("a"));
        Assert.True(tokens.Accepts("b"));
        Assert.True(tokens.Accepts("c"));
    }

    [Fact]
    public void Tokens_the_login_owns_from_before_the_socket_are_kept_for_its_life_four_at_most_and_a_refused_one_remembered()
    {
        var tokens = new Cc30Tokens("b", new FakeTimeProvider());
        Assert.False(tokens.Accepts("a"));
        Assert.True(tokens.Keep("a"));
        Assert.True(tokens.Keep("a"));
        tokens.Renewed("c");
        tokens.Renewed("d");
        Assert.True(tokens.Accepts("a"));
        Assert.False(tokens.Accepts("b"));

        Assert.True(tokens.Keep("e"));
        Assert.True(tokens.Keep("f"));
        Assert.True(tokens.Keep("g"));
        Assert.False(tokens.Keep("h"));
        Assert.False(tokens.Accepts("h"));
        Assert.Equal(4, Cc30Tokens.MostKept);

        Assert.False(tokens.WasRefused("x"));
        tokens.Refused("x");
        Assert.True(tokens.WasRefused("x"));
        Assert.False(tokens.Accepts("x"));
    }

    [Fact]
    public void A_renewal_starts_at_most_once_every_four_minutes_whether_it_issued_or_not()
    {
        var time = new FakeTimeProvider();
        var tokens = new Cc30Tokens("a", time);

        Assert.True(tokens.TryStartRenewal());
        Assert.False(tokens.TryStartRenewal());
        time.Advance(Cc30Tokens.RenewEvery - TimeSpan.FromSeconds(1));
        Assert.False(tokens.TryStartRenewal());
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(tokens.TryStartRenewal());
        Assert.Equal(TimeSpan.FromMinutes(4), Cc30Tokens.RenewEvery);
    }

    [Fact]
    public async Task A_socket_at_the_table_whose_player_acts_is_renewed_every_ten_minutes()
    {
        await using var schedule = new Schedule();
        schedule.Tokens.Acted();
        await schedule.RenewsAsync();
        await schedule.RenewsAsync();

        Assert.Equal(["tick", "renew", "tick", "renew"], await schedule.EndAsync());
        Assert.Equal(TimeSpan.FromMinutes(10), Cc30Tokens.RenewalPeriod);
    }

    [Fact]
    public async Task A_socket_whose_player_did_nothing_for_thirty_minutes_is_not_renewed_until_it_acts_again()
    {
        // Acted at 0: renewed at 10, 20 and 30 minutes, not at 40; acting again at 50, renewed then.
        await using var schedule = new Schedule
        {
            OnPeriod = (tokens, period) =>
            {
                if (period == 5)
                {
                    tokens.Acted();
                }
            },
        };
        schedule.Tokens.Acted();
        await schedule.RenewsAsync();
        await schedule.RenewsAsync();
        await schedule.RenewsAsync();
        await schedule.LooksAsync();
        await schedule.RenewsAsync();

        Assert.Equal(["tick", "renew", "tick", "renew", "tick", "renew", "tick", "tick", "renew"], await schedule.EndAsync());
        Assert.Equal(TimeSpan.FromMinutes(30), Cc30Tokens.ActivityWindow);
    }

    [Fact]
    public async Task A_socket_not_at_the_table_is_not_renewed()
    {
        await using var schedule = new Schedule { Seated = false };
        schedule.Tokens.Acted();
        await schedule.LooksAsync();
        schedule.Seated = true;
        await schedule.RenewsAsync();

        Assert.Equal(["tick", "tick", "renew"], await schedule.EndAsync());
    }

    [Fact]
    public async Task Renewals_end_once_the_login_is_gone()
    {
        await using var schedule = new Schedule { LoginLives = false };
        schedule.Tokens.Acted();
        await schedule.RenewsAsync();
        // Ended on its own: no period after it looks again.
        await schedule.Loop.WaitAsync(Patience, TestContext.Current.CancellationToken);
        schedule.Time.Advance(Cc30Tokens.RenewalPeriod * 3);

        Assert.Equal(["tick", "renew"], await schedule.EndAsync());
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>
    /// One socket's renewals on its own schedule, on a fake clock: what each period did, in order — "tick" when it looked
    /// (whether the socket is at the table: asked first, every period), "renew" when it renewed. The clock moves on only
    /// once a period that renews has renewed: a period looks at the clock after it asks whether the socket is at the table.
    /// </summary>
    private sealed class Schedule : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _ticks = new(0);
        private readonly SemaphoreSlim _renewals = new(0);
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _log = new();
        private int _period;

        public Schedule()
        {
            Tokens = new Cc30Tokens("a", Time);
            Loop = Tokens.RenewWhileSeatedAsync(
                () =>
                {
                    // Settled on the schedule's own thread before the test hears of the period.
                    var seated = Seated;
                    OnPeriod?.Invoke(Tokens, ++_period);
                    _log.Enqueue("tick");
                    _ticks.Release();
                    return seated;
                },
                _ =>
                {
                    _log.Enqueue("renew");
                    _renewals.Release();
                    return Task.FromResult(LoginLives);
                },
                _stop.Token);
        }

        public FakeTimeProvider Time { get; } = new();

        public Cc30Tokens Tokens { get; }

        public Task Loop { get; }

        public bool Seated { get; set; } = true;

        public bool LoginLives { get; init; } = true;

        /// <summary>Run as a period begins (its number, from 1), before it looks at the player's activity.</summary>
        public Action<Cc30Tokens, int>? OnPeriod { get; init; }

        /// <summary>The clock on a period, which looks; whatever it decides, the clock moving on can only make it renew less.</summary>
        public async Task LooksAsync()
        {
            Time.Advance(Cc30Tokens.RenewalPeriod);
            Assert.True(await _ticks.WaitAsync(Patience, TestContext.Current.CancellationToken), "the period was never looked at");
        }

        /// <summary>The clock on a period, which renews.</summary>
        public async Task RenewsAsync()
        {
            await LooksAsync();
            Assert.True(await _renewals.WaitAsync(Patience, TestContext.Current.CancellationToken), "the period did not renew");
        }

        /// <summary>The schedule stopped, and what it did.</summary>
        public async Task<string[]> EndAsync()
        {
            await _stop.CancelAsync();
            await Loop.WaitAsync(Patience, TestContext.Current.CancellationToken);
            return [.. _log];
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _stop.Dispose();
            _ticks.Dispose();
            _renewals.Dispose();
        }
    }
}

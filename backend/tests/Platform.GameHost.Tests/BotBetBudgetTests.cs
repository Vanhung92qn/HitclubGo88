using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot bet budget of a host (<see cref="BotBetBudget"/>): every game's director asks it before each bot bet. On a
/// staged clock: a test says when time passes, and the budget never sees the machine's.
/// </summary>
public sealed class BotBetBudgetTests
{
    private const long TaiXiu = 100;
    private const long Sicbo = 407;

    [Fact]
    public void A_game_asking_within_the_rate_gets_every_bet()
    {
        var (budget, clock) = Budget();

        // 20 a second for a minute: under 25.
        var (granted, asked) = Ask(budget, clock, TimeSpan.FromMinutes(1), (TaiXiu, TimeSpan.FromMilliseconds(50)));

        Assert.Equal(asked[TaiXiu], granted[TaiXiu]);
        Assert.Equal((1_200L, 0L), budget.Counts(TaiXiu));
    }

    [Fact]
    public void A_game_asking_past_the_rate_gets_the_rate_and_what_it_was_refused_is_never_owed_it()
    {
        var (budget, clock) = Budget();

        // 100 a second for a minute: 25 a second of them, and the burst.
        var (granted, asked) = Ask(budget, clock, TimeSpan.FromMinutes(1), (TaiXiu, TimeSpan.FromMilliseconds(10)));

        Assert.Equal(6_000, asked[TaiXiu]);
        Assert.InRange(granted[TaiXiu], (25 * 60) - 25, (25 * 60) + Burst(25));
        Assert.Equal((granted[TaiXiu], asked[TaiXiu] - granted[TaiXiu]), budget.Counts(TaiXiu));

        // Ten quiet seconds, then a hundred asks at once: the burst — its own and what it left unspent — no more: a
        // refused bet left no debt behind it.
        clock.Advance(TimeSpan.FromSeconds(10));
        var burst = Enumerable.Range(0, 100).Count(_ => budget.TryTake(TaiXiu));
        Assert.InRange(burst, 1, 2 * Burst(25));
    }

    [Fact]
    public void A_busy_game_takes_what_the_others_leave_and_never_starves_a_light_one()
    {
        var (budget, clock) = Budget();

        // Tài Xỉu asks 200 a second — every 5 ms, before any token can wait for Sicbo — and Sicbo 5 a second. One bucket for
        // both would give Sicbo next to nothing; max-min gives it its five, and Tài Xỉu the twenty left.
        var (granted, asked) = Ask(budget, clock, TimeSpan.FromMinutes(2), (TaiXiu, TimeSpan.FromMilliseconds(5)), (Sicbo, TimeSpan.FromMilliseconds(200)));

        Assert.True(granted[Sicbo] >= 0.9 * asked[Sicbo], $"Sicbo was given {granted[Sicbo]} of its {asked[Sicbo]} asks.");
        Assert.InRange(granted[TaiXiu] + granted[Sicbo], (25 * 120) - 50, (25 * 120) + (2 * Burst(25)));
        Assert.True(granted[TaiXiu] >= 18 * 120, $"Tài Xỉu was given {granted[TaiXiu]}: less than what Sicbo left it.");
    }

    [Fact]
    public void The_rate_is_the_configurations_25_by_default_and_a_wrong_one_stops_the_host()
    {
        using var meters = new MeterFactory();
        Assert.Equal(25, new BotBetBudget(Configuration(null), new FakeTimeProvider(), meters).Rate);
        Assert.Equal(12.5, new BotBetBudget(Configuration("12.5"), new FakeTimeProvider(), meters).Rate);
        foreach (var wrong in new[] { "0", "-3", "fast", "20000" })
        {
            Assert.Throws<InvalidOperationException>(() => new BotBetBudget(Configuration(wrong), new FakeTimeProvider(), meters));
        }
    }

    [Fact]
    public void Each_answer_is_counted_by_game_and_outcome()
    {
        using var meter = new Meter("test.bots");
        var counted = new List<(string? Game, string? Outcome)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, subscriber) =>
        {
            if (ReferenceEquals(instrument.Meter, meter))
            {
                subscriber.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            Assert.Equal("bots.bets", instrument.Name);
            counted.Add((tags[0].Value as string, tags[1].Value as string));
        });
        listener.Start();
        var budget = new BotBetBudget(1, new FakeTimeProvider(), meter);

        Assert.True(budget.TryTake(Sicbo));
        Assert.False(budget.TryTake(Sicbo));

        Assert.Equal([("407", "granted"), ("407", "skipped")], counted);
    }

    /// <summary>A game's own burst at <paramref name="rate"/>: a fifth of a second of it, one bet at the least (as much again unspent).</summary>
    private static int Burst(double rate) => (int)Math.Ceiling(Math.Max(1, rate * BotBetBudget.Burst.TotalSeconds));

    private static (BotBetBudget Budget, FakeTimeProvider Clock) Budget()
    {
        var clock = new FakeTimeProvider();
        return (new BotBetBudget(BotBetBudget.DefaultRate, clock, new Meter("test.bots")), clock);
    }

    /// <summary>
    /// Each game asks once every its interval for <paramref name="lasting"/>, the clock moved a millisecond at a time:
    /// what each was granted, and asked.
    /// </summary>
    private static (Dictionary<long, long> Granted, Dictionary<long, long> Asked) Ask(
        BotBetBudget budget, FakeTimeProvider clock, TimeSpan lasting, params (long Game, TimeSpan Every)[] games)
    {
        var granted = games.ToDictionary(g => g.Game, _ => 0L);
        var asked = games.ToDictionary(g => g.Game, _ => 0L);
        for (var ms = 0L; ms < (long)lasting.TotalMilliseconds; ms++)
        {
            foreach (var (game, every) in games)
            {
                if (ms % (long)every.TotalMilliseconds == 0)
                {
                    asked[game]++;
                    if (budget.TryTake(game))
                    {
                        granted[game]++;
                    }
                }
            }

            clock.Advance(TimeSpan.FromMilliseconds(1));
        }

        return (granted, asked);
    }

    private static IConfiguration Configuration(string? rate) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [BotBetBudget.RateKey] = rate }).Build();

    private sealed class MeterFactory : IMeterFactory
    {
        private readonly List<Meter> _meters = [];

        public Meter Create(MeterOptions options)
        {
            var meter = new Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose() => _meters.ForEach(meter => meter.Dispose());
    }
}

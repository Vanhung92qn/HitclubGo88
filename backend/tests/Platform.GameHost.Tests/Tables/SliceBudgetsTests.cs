using Microsoft.Extensions.DependencyInjection;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The count of a slice's database budgets (<see cref="SliceBudgets"/>), on its own: what the slice's clock waits for, and what it
/// never waits for.
/// </summary>
public sealed class SliceBudgetsTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    [Fact]
    public void A_budget_of_a_counted_service_is_awake_until_it_is_disposed()
    {
        var (clock, budgets, provider) = Counted();
        var store = provider.GetRequiredService<Store>();

        Assert.NotSame(clock, store.Time);
        var budget = store.Arm(Budget);
        Assert.Equal(1, budgets.Awake);
        Assert.Contains("Store #1 (5 s, armed at +0.000 s on the clock", Assert.Single(budgets.Alive), StringComparison.Ordinal);

        budget.Dispose();
        Assert.Equal(0, budgets.Awake);
        Assert.Empty(budgets.Alive);
        Assert.Equal(1, budgets.Armed["Store"]);
    }

    [Fact]
    public void A_budget_run_out_is_over_too()
    {
        var (clock, budgets, provider) = Counted();
        using var budget = provider.GetRequiredService<Store>().Arm(Budget);

        clock.Advance(Budget);

        Assert.True(budget.IsCancellationRequested);
        Assert.Equal(0, budgets.Awake);
    }

    [Fact]
    public void A_keyed_registration_is_counted_too()
    {
        var clock = new StagedClock(DateTimeOffset.UnixEpoch);
        var budgets = new SliceBudgets(clock);
        var services = new ServiceCollection().AddSingleton<TimeProvider>(clock).AddKeyedSingleton<Store>("money");
        budgets.Count<Store>(services, "Store");
        using var provider = services.BuildServiceProvider();

        using var budget = provider.GetRequiredKeyedService<Store>("money").Arm(Budget);

        Assert.Equal(1, budgets.Awake);
    }

    [Fact]
    public void Nothing_else_is_a_budget()
    {
        var (clock, budgets, provider) = Counted();
        var store = provider.GetRequiredService<Store>();

        // A budget the service makes on the slice's clock itself, a sleep, a budget armed later (CancelAfter): none is counted.
        using var own = new CancellationTokenSource(Budget, clock);
        var sleep = Task.Delay(Budget, store.Time, TestContext.Current.CancellationToken);
        using var later = new CancellationTokenSource(Timeout.InfiniteTimeSpan, store.Time);
        later.CancelAfter(Budget);

        Assert.Equal(0, budgets.Awake);
        Assert.Empty(budgets.Armed);
        clock.Advance(Budget);
        Assert.True(sleep.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task A_budget_whose_own_flow_sleeps_on_the_clock_is_not_awake_while_it_sleeps()
    {
        var (clock, budgets, provider) = Counted();
        var store = provider.GetRequiredService<Store>();
        var resume = new TaskCompletionSource();

        var query = store.QueryThatPausesAsync(Budget, TimeSpan.FromSeconds(1), resume.Task);
        Assert.Equal(1, clock.Asleep);
        Assert.Equal(0, budgets.Awake);
        Assert.Contains("asleep on the clock", Assert.Single(budgets.Alive), StringComparison.Ordinal);
        Assert.Equal(1, budgets.Slept);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, budgets.Awake);

        resume.SetResult();
        await query;
        Assert.Equal(0, budgets.Awake);
    }

    [Fact]
    public async Task A_sleep_on_another_flow_puts_no_budget_to_sleep()
    {
        var (clock, budgets, provider) = Counted();
        var store = provider.GetRequiredService<Store>();
        var over = new TaskCompletionSource();
        var query = store.QueryAsync(Budget, over.Task);

        var elsewhere = Task.Run(() => Task.Delay(TimeSpan.FromSeconds(1), store.Time), TestContext.Current.CancellationToken);
        await StagedClock.InRealTimeAsync(() => clock.Asleep == 1, () => "The other flow never slept.");

        Assert.Equal(1, budgets.Awake);
        Assert.Equal(0, budgets.Slept);
        clock.Advance(TimeSpan.FromSeconds(1));
        await elsewhere;
        over.SetResult();
        await query;
        Assert.Equal(0, budgets.Awake);
    }

    [Fact]
    public async Task A_budget_never_disposed_is_a_failure_that_names_it_never_a_wait_without_end()
    {
        var (_, budgets, provider) = Counted();
        using var leaked = provider.GetRequiredService<Store>().Arm(Budget);
        var waited = System.Diagnostics.Stopwatch.StartNew();

        var failure = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() =>
            SliceBudgets.QuietAsync(() => budgets.Awake == 0, () => string.Join("; ", budgets.Alive), TimeSpan.FromMilliseconds(200)));

        Assert.StartsWith("Store #1 ", failure.Message, StringComparison.Ordinal);
        Assert.InRange(waited.Elapsed, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void A_service_not_registered_or_registered_as_an_instance_cannot_be_counted()
    {
        var clock = new StagedClock(DateTimeOffset.UnixEpoch);
        var budgets = new SliceBudgets(clock);

        Assert.ThrowsAny<Exception>(() => budgets.Count<Store>(new ServiceCollection(), "Store"));

        var services = new ServiceCollection().AddSingleton(new Store(clock));
        budgets.Count<Store>(services, "Store");
        using var provider = services.BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<Store>());
    }

    private static (StagedClock Clock, SliceBudgets Budgets, ServiceProvider Provider) Counted()
    {
        var clock = new StagedClock(DateTimeOffset.UnixEpoch);
        var budgets = new SliceBudgets(clock);
        clock.SleepWithin = budgets.SleepWithin;
        var services = new ServiceCollection().AddSingleton<TimeProvider>(clock).AddSingleton<Store>();
        budgets.Count<Store>(services, "Store");
        return (clock, budgets, services.BuildServiceProvider());
    }

    /// <summary>A service that bounds its queries on the clock it is given, as the host's database services do.</summary>
    private sealed class Store(TimeProvider time)
    {
        public TimeProvider Time => time;

        public CancellationTokenSource Arm(TimeSpan budget) => new(budget, time);

        public async Task QueryAsync(TimeSpan budget, Task answer)
        {
            using var within = new CancellationTokenSource(budget, time);
            await answer;
        }

        // A query that pauses on the clock within its budget — a store's pause before it retries with the same key.
        public async Task QueryThatPausesAsync(TimeSpan budget, TimeSpan pause, Task resume)
        {
            using var within = new CancellationTokenSource(budget, time);
            await Task.Delay(pause, time, within.Token);
            await resume;
        }
    }
}

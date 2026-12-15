using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The DATABASE BUDGETS of a slice's host, counted. The services that bound a query on the clock — DatabaseWork, the card
/// tables' store, the lobby's read of the slots — are built with a view of the slice's clock that counts
/// each budget they arm (a CancellationTokenSource made on it) until it is disposed, the query over. A budget alive is a query
/// under way, its wait for a permit of the database gate included: the slice's clock moves on only once none is
/// (<see cref="QuietAsync"/>). Moved under a query, the test's clock — not the database — cuts it short: a budget of 5 s ran
/// out in a few milliseconds of real time while the test moved its clock by 12 s, behind the gate's two background permits,
/// and the read of the bans that failed so made every gate of the tables answer "busy" (PlayerRestrictions.StaleAfter).
/// </summary>
/// <remarks>
/// <para>Counted by the service that armed it — the view it was given — never by a stack trace: an inlined frame renames
/// nothing here.</para>
/// <para>A budget whose own query sleeps on the clock (a store's pause before it retries with the same key) is not waited for
/// while it sleeps: only the clock ends that sleep. Told by the flow: the budget's flow carries it, and a sleep made on that
/// flow while the budget is alive says so (<see cref="StagedClock.SleepWithin"/>).</para>
/// </remarks>
internal sealed class SliceBudgets(StagedClock clock)
{
    /// <summary>How long the slice waits, in real time, for its host's database work to come to rest before it says so.</summary>
    public static readonly TimeSpan QuietWithin = TimeSpan.FromSeconds(30);

    // The budget whose flow this is: set where the budget is armed, inside the async method that armed it.
    private static readonly AsyncLocal<Budget?> Within = new();

    private readonly DateTimeOffset _origin = clock.GetUtcNow();
    private readonly Stopwatch _real = Stopwatch.StartNew();
    private readonly ConcurrentDictionary<long, Budget> _alive = new();
    private readonly ConcurrentDictionary<string, long> _armed = new(StringComparer.Ordinal);
    private long _next;
    private long _slept;

    /// <summary>Budgets alive whose own flow is not asleep on the clock: what the clock waits for.</summary>
    public int Awake => _alive.Values.Count(budget => budget.Awake);

    /// <summary>The budgets armed so far by each service counted.</summary>
    public IReadOnlyDictionary<string, long> Armed => new SortedDictionary<string, long>(_armed, StringComparer.Ordinal);

    /// <summary>Sleeps on the clock made so far within a budget alive, by the budget's own flow.</summary>
    public long Slept => Interlocked.Read(ref _slept);

    /// <summary>The budgets alive, oldest first: by whom, when on the clock and in real time, asleep or not.</summary>
    public IReadOnlyList<string> Alive => [.. _alive.Values.OrderBy(budget => budget.Id).Select(budget => budget.Describe(this))];

    /// <summary>Until <paramref name="calm"/>, in real time; past <paramref name="within"/>, a failure that says what never ended.</summary>
    public static async Task QuietAsync(Func<bool> calm, Func<string> describe, TimeSpan within)
    {
        var waited = Stopwatch.StartNew();
        while (!calm())
        {
            if (waited.Elapsed > within)
            {
                throw new Xunit.Sdk.XunitException(describe());
            }

            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Every registration of <typeparamref name="T"/> — keyed or not, a type or a factory — built as it is, but handed the
    /// counting view of the clock wherever it asks for a <see cref="TimeProvider"/>; its budgets are counted as
    /// <paramref name="label"/>'s.
    /// </summary>
    public void Count<T>(IServiceCollection services, string label)
        where T : class
    {
        var view = new Counting(clock, this, label);
        var registered = services.Where(descriptor => descriptor.ServiceType == typeof(T)).ToList();
        Assert.NotEmpty(registered);
        foreach (var descriptor in registered)
        {
            services.Remove(descriptor);
            services.Add(descriptor.IsKeyedService
                ? new ServiceDescriptor(typeof(T), descriptor.ServiceKey, (provider, key) => Build(descriptor, new Clocked(provider, view), key), descriptor.Lifetime)
                : new ServiceDescriptor(typeof(T), provider => Build(descriptor, new Clocked(provider, view), null), descriptor.Lifetime));
        }
    }

    /// <summary>A sleep made on this flow (<see cref="StagedClock.SleepWithin"/>): the budget the flow is in, asleep until it ends.</summary>
    public IDisposable? SleepWithin()
    {
        if (Within.Value is not { } budget || !_alive.ContainsKey(budget.Id))
        {
            return null;
        }

        Interlocked.Increment(ref _slept);
        return budget.Sleep();
    }

    private static object Build(ServiceDescriptor descriptor, IServiceProvider provider, object? key) =>
        descriptor.IsKeyedService
            ? descriptor.KeyedImplementationFactory?.Invoke(provider, key)
              ?? ActivatorUtilities.CreateInstance(provider, descriptor.KeyedImplementationType
                  ?? throw new InvalidOperationException($"{descriptor.ServiceType.Name} [{key}] is an instance: its clock cannot be counted."))
            : descriptor.ImplementationFactory?.Invoke(provider)
              ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType
                  ?? throw new InvalidOperationException($"{descriptor.ServiceType.Name} is an instance: its clock cannot be counted."));

    private Disarmed Arm(ITimer timer, string label, TimeSpan due)
    {
        var budget = new Budget(Interlocked.Increment(ref _next), label, due, clock.GetUtcNow() - _origin, _real.ElapsedMilliseconds);
        _alive[budget.Id] = budget;
        _armed.AddOrUpdate(label, 1, (_, count) => count + 1);
        Within.Value = budget;
        return new Disarmed(timer, () => _alive.TryRemove(budget.Id, out _));
    }

    /// <summary>One budget alive, and how many sleeps of its own flow are under way.</summary>
    private sealed class Budget(long id, string label, TimeSpan due, TimeSpan at, long real)
    {
        private int _asleep;

        public long Id => id;

        public bool Awake => Volatile.Read(ref _asleep) == 0;

        public Once Sleep()
        {
            Interlocked.Increment(ref _asleep);
            return new Once(() => Interlocked.Decrement(ref _asleep));
        }

        public string Describe(SliceBudgets book) => string.Create(
            CultureInfo.InvariantCulture,
            $"{label} #{id} ({due.TotalSeconds:0.###} s, armed at +{at.TotalSeconds:0.000} s on the clock, {book._real.ElapsedMilliseconds - real} ms of real time ago{(Awake ? "" : ", asleep on the clock")})");
    }

    /// <summary>The slice's clock as a counted service sees it: the same time; its budgets counted.</summary>
    private sealed class Counting(StagedClock clock, SliceBudgets book, string label) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();

        public override long GetTimestamp() => clock.GetTimestamp();

        public override long TimestampFrequency => clock.TimestampFrequency;

        public override TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            using var counted = StagedClock.Counted();
            var timer = clock.CreateTimer(callback, state, dueTime, period);
            return state is CancellationTokenSource && dueTime > TimeSpan.Zero && dueTime < StagedClock.NeverDue
                ? book.Arm(timer, label, dueTime)
                : timer;
        }
    }

    /// <summary>A provider that answers the counting view for a <see cref="TimeProvider"/>, and the container for anything else.</summary>
    private sealed class Clocked(IServiceProvider inner, TimeProvider view) : IServiceProvider, IKeyedServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(TimeProvider) ? view : inner.GetService(serviceType);

        public object? GetKeyedService(Type serviceType, object? serviceKey) => ((IKeyedServiceProvider)inner).GetKeyedService(serviceType, serviceKey);

        public object GetRequiredKeyedService(Type serviceType, object? serviceKey) => ((IKeyedServiceProvider)inner).GetRequiredKeyedService(serviceType, serviceKey);
    }

    /// <summary>A budget's timer: its budget is over when the source disposes it — the query over, or the budget run out.</summary>
    private sealed class Disarmed(ITimer timer, Action over) : ITimer
    {
        private readonly Once _over = new(over);

        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            _over.Dispose();
            timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            _over.Dispose();
            return timer.DisposeAsync();
        }
    }

    private sealed class Once(Action action) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                action();
            }
        }
    }
}

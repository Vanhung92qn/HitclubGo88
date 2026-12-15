using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The calls of the card tables' store a slice's host makes (<c>ITableMoney</c>, <c>ITableSlots</c>, <c>ISeatRegistry</c>), each
/// through a proxy that counts it while it is under way. Most of them have no budget on the clock to count (a slot's beat, a
/// seat written, a hold of a seat): the slice's clock waits for them too, so a test never moves it under a table's own work
/// (<see cref="SliceBudgets"/> counts the budgets).
/// </summary>
internal sealed class SliceCalls(TimeProvider clock)
{
    private readonly DateTimeOffset _origin = clock.GetUtcNow();
    private readonly Stopwatch _real = Stopwatch.StartNew();
    private readonly ConcurrentDictionary<long, string> _flying = new();
    private long _next;
    private int _inFlight;

    /// <summary>Calls under way.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);

    /// <summary>Calls begun so far.</summary>
    public long Seen => Interlocked.Read(ref _next);

    /// <summary>The calls under way, each with when it began on the clock and in real time.</summary>
    public IReadOnlyList<string> Flying => [.. _flying.OrderBy(call => call.Key).Select(call => call.Value)];

    /// <summary>Every registration of <typeparamref name="T"/> — keyed or not — replaced by the same service, watched.</summary>
    public void WatchAll<T>(IServiceCollection services, string label)
        where T : class
    {
        var registered = services.Where(descriptor => descriptor.ServiceType == typeof(T)).ToList();
        Assert.NotEmpty(registered);
        foreach (var descriptor in registered)
        {
            services.Remove(descriptor);
            if (descriptor.IsKeyedService)
            {
                var name = $"{label}[{descriptor.ServiceKey}]";
                services.Add(new ServiceDescriptor(typeof(T), descriptor.ServiceKey, (provider, key) => Watch((T)Original(descriptor, provider, key), name), descriptor.Lifetime));
            }
            else
            {
                services.Add(new ServiceDescriptor(typeof(T), provider => Watch((T)Original(descriptor, provider, null), label), descriptor.Lifetime));
            }
        }
    }

    private static object Original(ServiceDescriptor descriptor, IServiceProvider provider, object? key) =>
        descriptor.IsKeyedService
            ? descriptor.KeyedImplementationInstance
              ?? descriptor.KeyedImplementationFactory?.Invoke(provider, key)
              ?? ActivatorUtilities.CreateInstance(provider, descriptor.KeyedImplementationType!)
            : descriptor.ImplementationInstance
              ?? descriptor.ImplementationFactory?.Invoke(provider)
              ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!);

    private T Watch<T>(T inner, string label)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, Watched<T>>();
        ((Watched<T>)(object)proxy).Set(inner, label, this);
        return proxy;
    }

    private long Begin(string name)
    {
        var id = Interlocked.Increment(ref _next);
        Interlocked.Increment(ref _inFlight);
        _flying[id] = string.Create(CultureInfo.InvariantCulture, $"{name} #{id} (begun at +{(clock.GetUtcNow() - _origin).TotalSeconds:0.000} s on the clock, r{_real.ElapsedMilliseconds} ms)");
        return id;
    }

    private void End(long id)
    {
        _flying.TryRemove(id, out _);
        Interlocked.Decrement(ref _inFlight);
    }

    /// <summary>The proxy of one service: every call counted while it is under way.</summary>
#pragma warning disable CA1852 // DispatchProxy derives from it.
    internal class Watched<T> : DispatchProxy
#pragma warning restore CA1852
        where T : class
    {
        private static readonly MethodInfo OfTask = typeof(Watched<T>).GetMethod(nameof(AwaitedValueAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;
        private T _inner = null!;
        private string _label = "";
        private SliceCalls _calls = null!;

        internal void Set(T inner, string label, SliceCalls calls) => (_inner, _label, _calls) = (inner, label, calls);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            var id = _calls.Begin($"{_label}.{targetMethod.Name}");
            object? result;
            try
            {
                result = targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException thrown) when (thrown.InnerException is { } fault)
            {
                _calls.End(id);
                ExceptionDispatchInfo.Throw(fault);
                throw;
            }

            if (result is Task task && targetMethod.ReturnType.IsGenericType && targetMethod.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                return OfTask.MakeGenericMethod(targetMethod.ReturnType.GetGenericArguments()[0]).Invoke(this, [task, id]);
            }

            if (result is Task plain)
            {
                return AwaitedAsync(plain, id);
            }

            // Every method of the three returns a Task: a call that returns anything else is over when it returns.
            _calls.End(id);
            return result;
        }

        private async Task<TResult> AwaitedValueAsync<TResult>(Task<TResult> task, long id)
        {
            try
            {
                return await task;
            }
            finally
            {
                _calls.End(id);
            }
        }

        private async Task AwaitedAsync(Task task, long id)
        {
            try
            {
                await task;
            }
            finally
            {
                _calls.End(id);
            }
        }
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.GameHost.Tests;

/// <summary>
/// A game's round store with a hand on it, in place of the one registered: the first store read a call started by <see cref="Run"/>
/// makes waits until <see cref="Release"/>, and the narrator's loop-head reads are counted. A narrator's loop reads its round, steps,
/// then sleeps, one after the other: the second loop-head read begun after a moment comes after everything the step that read first
/// after it told.
/// </summary>
/// <param name="headRead">The store method the narrator's loop starts each look with; nothing else calls it on this store.</param>
internal sealed class StoreHold(string headRead)
{
    private static readonly MethodInfo HeldMethod = typeof(StoreHold).GetMethod(nameof(HeldAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly AsyncLocal<bool> _holding = new();
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _held;
    private int _headReads;

    /// <summary>Store reads held so far: one at most.</summary>
    public int Held => Volatile.Read(ref _held);

    /// <summary>The narrator's loop-head reads begun so far.</summary>
    public int HeadReads => Volatile.Read(ref _headReads);

    /// <summary>Done once the held read waits.</summary>
    public Task Reached => _reached.Task;

    /// <summary>Starts <paramref name="call"/> held: the first store read it makes, on whatever thread, waits for <see cref="Release"/>.</summary>
    public T Run<T>(Func<T> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        _holding.Value = true;
        try
        {
            return call();
        }
        finally
        {
            _holding.Value = false;
        }
    }

    public void Release() => _released.TrySetResult();

    /// <summary>Until <paramref name="count"/> loop-head reads have begun.</summary>
    public async Task UntilHeadReadsAsync(int count, CancellationToken cancellationToken)
    {
        while (HeadReads < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken);
        }
    }

    /// <summary>In place of <typeparamref name="TStore"/> registered under <paramref name="key"/>: the same store, through this hand.</summary>
    public void Wrap<TStore>(IServiceCollection services, object key)
        where TStore : class
    {
        ArgumentNullException.ThrowIfNull(services);
        var registered = services.Last(service => service.ServiceType == typeof(TStore) && service.IsKeyedService && Equals(service.ServiceKey, key));
        var factory = registered.KeyedImplementationFactory
            ?? throw new InvalidOperationException($"{typeof(TStore).Name} under {key} is not registered by a factory.");
        services.AddKeyedSingleton(key, (provider, serviceKey) =>
        {
            var store = DispatchProxy.Create<TStore, HeldStore<TStore>>();
            ((HeldStore<TStore>)(object)store).Bind((TStore)factory(provider, serviceKey), this);
            return store;
        });
    }

    /// <summary>The store's call, held if it is the first read a held call makes.</summary>
    private object? Through(MethodInfo method, Func<object?> call)
    {
        if (method.Name == headRead)
        {
            Interlocked.Increment(ref _headReads);
        }

        var returns = method.ReturnType;
        if (_holding.Value && returns.IsGenericType && returns.GetGenericTypeDefinition() == typeof(Task<>) && Interlocked.CompareExchange(ref _held, 1, 0) == 0)
        {
            _reached.TrySetResult();
            return HeldMethod.MakeGenericMethod(returns.GetGenericArguments()[0]).Invoke(null, [_released.Task, call]);
        }

        return call();
    }

    private static async Task<T> HeldAsync<T>(Task released, Func<object?> call)
    {
        // The read starts once let go: it reads the database as it stands then.
        await released;
        return await (Task<T>)call()!;
    }

    /// <summary>The proxy DispatchProxy derives the store's type from: not sealed, made by reflection.</summary>
    [SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "DispatchProxy derives the store's type from it.")]
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "DispatchProxy makes it.")]
    internal class HeldStore<TStore> : DispatchProxy
        where TStore : class
    {
        private TStore? _store;
        private StoreHold? _hold;

        public void Bind(TStore store, StoreHold hold)
        {
            _store = store;
            _hold = hold;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            return _hold!.Through(targetMethod, () =>
            {
                try
                {
                    return targetMethod.Invoke(_store, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
                {
                    ExceptionDispatchInfo.Throw(inner);
                    throw;
                }
            });
        }
    }
}

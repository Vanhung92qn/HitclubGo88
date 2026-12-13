using Microsoft.Extensions.DependencyInjection;

namespace Platform.GameHost.Tests;

/// <summary>The hand the refund-order tests put on a round store (<see cref="StoreHold"/>), without a database.</summary>
public sealed class StoreHoldTests
{
    private const string Key = "probe";

    // Every wait is bounded: a hand that holds what it should not fails the test, never hangs it.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public interface IProbeStore
    {
        Task<int> HeadAsync(CancellationToken cancellationToken);

        Task<int> ReadAsync(CancellationToken cancellationToken);
    }

    [Fact]
    public async Task Only_the_first_read_of_a_held_call_waits_for_its_release_and_head_reads_are_counted()
    {
        var hold = new StoreHold(nameof(IProbeStore.HeadAsync));
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IProbeStore>(Key, (_, _) => new ProbeStore());
        hold.Wrap<IProbeStore>(services, Key);
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredKeyedService<IProbeStore>(Key);

        Assert.Equal(0, await store.HeadAsync(Ct).WaitAsync(Bound, Ct));
        Assert.Equal(0, await store.HeadAsync(Ct).WaitAsync(Bound, Ct));
        Assert.Equal(2, hold.HeadReads);

        // A read no held call makes is never held.
        Assert.Equal(7, await store.ReadAsync(Ct).WaitAsync(Bound, Ct));
        Assert.Equal(0, hold.Held);

        var held = hold.Run(() => store.ReadAsync(Ct));
        await hold.Reached.WaitAsync(Bound, Ct);
        try
        {
            Assert.False(held.IsCompleted);

            // Once: a second held call, and a call that is not held, read at once.
            Assert.Equal(7, await hold.Run(() => store.ReadAsync(Ct)).WaitAsync(Bound, Ct));
            Assert.Equal(7, await store.ReadAsync(Ct).WaitAsync(Bound, Ct));
            Assert.Equal(1, hold.Held);
            Assert.False(held.IsCompleted);
        }
        finally
        {
            hold.Release();
        }

        await held.WaitAsync(Bound, Ct);
        Assert.Equal(2, hold.HeadReads);
    }

    private sealed class ProbeStore : IProbeStore
    {
        public Task<int> HeadAsync(CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<int> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(7);
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>The tombstones of ended logins (docs/THIET-KE-P4.md §4.5.3): kept at least two sweeps, then forgotten.</summary>
public sealed class SocketRegistryTests
{
    [Fact]
    public void A_tombstone_is_kept_two_sweeps_and_forgotten_after()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var registry = new SocketRegistry(clock, RealtimeOptions.FromConfiguration(new ConfigurationBuilder().Build()));

        Assert.Equal(0, registry.End(7, LoginEnd.Replaced));

        // Two sweeps of 30 s: a registration still to come within them is kicked.
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(0, registry.PruneTombstones());

        // Past them: forgotten, or a process running for months would keep every login that ever ended.
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, registry.PruneTombstones());
        Assert.Equal(0, registry.PruneTombstones());
    }
}

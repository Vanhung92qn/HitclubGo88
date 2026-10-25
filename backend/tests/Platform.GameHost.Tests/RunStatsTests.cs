using Platform.LoadGen;

namespace Platform.GameHost.Tests;

/// <summary>The load generator's own bookkeeping, no socket and no database.</summary>
public sealed class RunStatsTests
{
    [Fact]
    public void A_phase_reports_the_collections_of_the_generator_that_happened_inside_it()
    {
        var phase = new PhaseStats("hold-1", DateTimeOffset.UnixEpoch);
        // The large object heap takes it whole: counted at once, whatever the allocation context holds back.
        GC.KeepAlive(new byte[4 << 20]);
        GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        phase.End(DateTimeOffset.UnixEpoch.AddSeconds(1), sockets: 0, players: 0, reconnecting: 0);

        var gc = phase.ToReport().GeneratorGc;

        // Other tests allocate and collect at the same time: lower bounds only.
        Assert.True(gc.AllocatedMb >= 4, $"allocated {gc.AllocatedMb} MB, the phase itself made 4");
        Assert.True(gc.Gen0 >= 1, $"{gc.Gen0} gen0 collections, the phase itself forced one");
        Assert.True(gc.PauseMs >= 0);
        Assert.True(gc.Heaps >= 1, "The runtime reports at least one heap.");
    }
}

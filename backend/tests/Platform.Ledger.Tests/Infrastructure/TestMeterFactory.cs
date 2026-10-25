using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// The meter factory of a host, for what tests build without one (the cluster bus): every meter a new one, so a test that
/// reads one object's meter reads that object's numbers alone — the host's factory hands one meter per name to all.
/// </summary>
public sealed class TestMeterFactory : IMeterFactory
{
    private readonly ConcurrentBag<Meter> _meters = [];

    /// <summary>One for the whole run: its meters live as long as the objects that use them.</summary>
    public static TestMeterFactory Shared { get; } = new();

    public Meter Create(MeterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Scope = this;
        var meter = new Meter(options);
        _meters.Add(meter);
        return meter;
    }

    public void Dispose()
    {
        foreach (var meter in _meters)
        {
            meter.Dispose();
        }
    }
}

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Platform.GameHost.Tests;

/// <summary>Every measurement of one meter, as it is made: by instrument and first tag value.</summary>
internal sealed class MeterRecorder : IDisposable
{
    private readonly ConcurrentQueue<(string Instrument, string? Tag, double Value)> _measurements = new();
    private readonly MeterListener _listener = new();

    public MeterRecorder(Meter meter)
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (ReferenceEquals(instrument.Meter, meter))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.Start();
    }

    /// <summary>The sum of what <paramref name="instrument"/> measured, under <paramref name="tag"/> (any, when null).</summary>
    public double Sum(string instrument, string? tag = null) =>
        _measurements.Where(m => m.Instrument == instrument && (tag is null || m.Tag == tag)).Sum(m => m.Value);

    /// <summary>What <paramref name="instrument"/> measured, in order, under <paramref name="tag"/> (any, when null).</summary>
    public IReadOnlyList<double> Values(string instrument, string? tag = null) =>
        [.. _measurements.Where(m => m.Instrument == instrument && (tag is null || m.Tag == tag)).Select(m => m.Value)];

    /// <summary>
    /// Called with each measurement's instrument and first tag value once it is recorded — on the thread that made it,
    /// before that thread goes on: a test may hold that thread there.
    /// </summary>
    public Action<string, string?>? Measured { get; set; }

    public void Dispose() => _listener.Dispose();

    private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var tag = tags.Length > 0 ? tags[0].Value as string : null;
        _measurements.Enqueue((instrument.Name, tag, value));
        Measured?.Invoke(instrument.Name, tag);
    }
}

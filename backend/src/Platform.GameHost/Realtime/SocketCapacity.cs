namespace Platform.GameHost.Realtime;

/// <summary>
/// The host's cap on sockets (docs/THIET-KE-P4.md §4.8): an opening past <see cref="RealtimeOptions.MaxSockets"/> is refused
/// with 503 before any query — load shed on purpose, counted (realtime.admissions|full) — so one host never holds more
/// sockets than it, and the proxy in front of it within its memory limit, were measured to carry. A place is taken when an
/// opening begins and given back when it is refused or its socket ends: openings still being admitted count too.
/// </summary>
internal sealed class SocketCapacity(RealtimeOptions options)
{
    private int _taken;

    public int Max => options.MaxSockets;

    /// <summary>Places taken now: sockets open, and openings still being admitted.</summary>
    public int Taken => Volatile.Read(ref _taken);

    /// <summary>A place, given back by disposing it; null when the host is full.</summary>
    public Place? TryTake()
    {
        if (Interlocked.Increment(ref _taken) <= options.MaxSockets)
        {
            return new Place(this);
        }

        Interlocked.Decrement(ref _taken);
        return null;
    }

    internal sealed class Place(SocketCapacity capacity) : IDisposable
    {
        private int _given;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _given, 1) == 0)
            {
                Interlocked.Decrement(ref capacity._taken);
            }
        }
    }
}

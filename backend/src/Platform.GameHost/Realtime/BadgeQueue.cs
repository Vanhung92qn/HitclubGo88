using System.Threading.Channels;

namespace Platform.GameHost.Realtime;

/// <summary>A lobby whose badges are to be read, and the badge events that had reached it when it asked.</summary>
internal readonly record struct BadgeAsk(LobbyMember Member, long EventsAtAsk);

/// <summary>
/// The lobbies whose bell and news mark (cmd 104 <c>ur</c>, <c>na</c>) are to be read after their LogIn's reply
/// (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): asked by the socket, never waited on, and read in batches by <see cref="LobbyPush"/>
/// on the database door's background lane — never on the door's 24 permits, whose sum is written once
/// (<see cref="DatabaseGate.ReadersAtWorst"/>). Bounded: a full queue drops an ask and counts it, a line at most a minute;
/// that lobby's badges come with its player's next mail event, inbox read or LogIn.
/// </summary>
internal sealed partial class BadgeQueue(RealtimeMetrics metrics, TimeProvider time, ILogger<BadgeQueue> logger)
{
    /// <summary>Above a host's 25,000 sockets: a whole house logging in again at once (a colour switch) fits.</summary>
    public const int Capacity = 32_768;

    private readonly Channel<BadgeAsk> _asks = Channel.CreateBounded<BadgeAsk>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly LogThrottle _droppedLine = new(time, TimeSpan.FromMinutes(1));

    /// <summary>Any thread; never waits: the lobby's badges to be read, as of the events that reached it so far.</summary>
    public void Ask(LobbyMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (_asks.Writer.TryWrite(new BadgeAsk(member, member.BadgeEvents)))
        {
            metrics.BadgeAsked(BadgeAskOutcome.Queued);
            return;
        }

        metrics.BadgeAsked(BadgeAskOutcome.Dropped);
        if (_droppedLine.TryWrite(out var heldBack))
        {
            Log.AskDropped(logger, Capacity, heldBack);
        }
    }

    /// <summary>The reader's: up to <paramref name="most"/> asks waiting now, in the order they came; false when none waits.</summary>
    public bool TryTake(int most, out List<BadgeAsk> asks)
    {
        asks = [];
        while (asks.Count < most && _asks.Reader.TryRead(out var ask))
        {
            asks.Add(ask);
        }

        return asks.Count > 0;
    }

    /// <summary>The reader's: completes when an ask waits.</summary>
    public ValueTask<bool> WaitToTakeAsync(CancellationToken cancellationToken) => _asks.Reader.WaitToReadAsync(cancellationToken);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "A lobby's badges were not asked for: {Capacity} asks already wait ({HeldBack} more dropped since the last line); each comes with its player's next mail event, inbox read or LogIn")]
        public static partial void AskDropped(ILogger logger, int capacity, long heldBack);
    }
}

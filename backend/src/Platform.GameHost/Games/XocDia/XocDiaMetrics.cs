using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// Xóc Đĩa's numbers as .NET meters, beside Tài Xỉu's and Sicbo's under the same meter: the rounds' transitions by kind and
/// room, the lease, the bets, the zones watching, and the chat lines not told. Tags are few and bounded — a kind, one of a
/// version's rooms (its tag, the version's to name), an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class XocDiaMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly UpDownCounter<long> _watching;
    private readonly Counter<long> _fellBehind;
    private readonly Counter<long> _chatHeld;
    private readonly Counter<long> _chatSkipped;

    public XocDiaMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private XocDiaMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("xocdia.round.transitions", description: "Xóc Đĩa round transitions this host's driver made, by kind and room");
        _lease = meter.CreateCounter<long>("xocdia.lease", description: "Xóc Đĩa's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("xocdia.bets", description: "Xóc Đĩa betting requests answered, by outcome");
        _watching = meter.CreateUpDownCounter<long>("xocdia.watching", description: "Dual zones of this host watching a Xóc Đĩa room");
        _fellBehind = meter.CreateCounter<long>("xocdia.fell_behind", description: "Xóc Đĩa zones that fell behind the narrator and took a snapshot instead, by reason");
        _chatHeld = meter.CreateCounter<long>("xocdia.chat.held", description: "Xóc Đĩa chat lines not told to their rooms - too old, or over a bound - and handed back to their writers");
        _chatSkipped = meter.CreateCounter<long>("xocdia.chat.skipped", description: "Xóc Đĩa chat lines this host's narrator skipped unread, too far behind to tell them");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static XocDiaMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    /// <param name="room">The room's tag, one of a few the version names (2009's: <see cref="SevenGates.XocDiaSevenGatesTables.Tag"/>).</param>
    public void Transition(string kind, string room) =>
        _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind), new KeyValuePair<string, object?>("room", room));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Watching(int delta) => _watching.Add(delta);

    public void FellBehind(string reason) => _fellBehind.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void ChatHeld(int lines) => _chatHeld.Add(lines);

    public void ChatSkipped(long lines) => _chatSkipped.Add(lines);

    public void Dispose() => Meter.Dispose();
}

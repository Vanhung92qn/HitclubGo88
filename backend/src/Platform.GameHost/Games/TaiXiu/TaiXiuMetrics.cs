using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's numbers as .NET meters (docs/THIET-KE-P5.md §4.13): the bets and their batches, the rounds' transitions and
/// lease, the narrator and its watchers. Read in process by the game host's metrics line (RealtimeMetricsLog), next to the
/// gateway's, and by a collector later (P7). Tags are few and bounded — an outcome, a kind, a reason — never a player, a
/// socket or a round.
/// </summary>
internal sealed class TaiXiuMetrics : IDisposable
{
    public const string MeterName = "Platform.Games";

    private readonly Counter<long> _bets;
    private readonly Histogram<double> _confirm;
    private readonly Histogram<long> _batchSize;
    private readonly Histogram<double> _batchDuration;
    private readonly Counter<long> _batchResends;
    private readonly Histogram<double> _batchAge;
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Histogram<double> _lag;
    private readonly Counter<long> _narrations;
    private readonly UpDownCounter<long> _watchers;
    private readonly Counter<long> _behind;
    private readonly Counter<long> _snapshots;
    private readonly Counter<long> _chatHeld;
    private readonly Counter<long> _chatUnread;

    public TaiXiuMetrics(IMeterFactory meters)
        : this(meters?.Create(MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    /// <summary>
    /// The numbers of another version of the family on the same host (Tài Xỉu MD5, 2100): a meter of its own, tagged with its game — the
    /// factory hands the untagged one to every caller of <see cref="TaiXiuMetrics(IMeterFactory)"/>, and two versions' bets on one set of
    /// instruments could not be told apart.
    /// </summary>
    internal TaiXiuMetrics(IMeterFactory meters, short gameId)
        : this((meters ?? throw new ArgumentNullException(nameof(meters))).Create(
            new MeterOptions(MeterName) { Tags = [new KeyValuePair<string, object?>("game", gameId)] }))
    {
    }

    private TaiXiuMetrics(Meter meter)
    {
        Meter = meter;
        _bets = meter.CreateCounter<long>("taixiu.bets", description: "Bets answered, by outcome: taken, refused (by reason), busy, or unknown (the writer stopped before the batch had a known outcome)");
        _confirm = meter.CreateHistogram<double>("taixiu.bet.confirm", "ms", "From a bet queued to its answer");
        _batchSize = meter.CreateHistogram<long>("taixiu.batch.size", "{bet}", "Bets per ledger batch");
        _batchDuration = meter.CreateHistogram<double>("taixiu.batch.duration", "ms", "From a batch's first send to its fate known, resends included");
        _batchResends = meter.CreateCounter<long>("taixiu.batch.resends", description: "Bet batches tried again: an attempt did not end the batch, and after its pause the same batch goes again (sent, or its fate read)");
        _batchAge = meter.CreateHistogram<double>("taixiu.batch.age", "ms", "At each resend, how long its batch has been in flight: the bets behind it have waited at least as long");
        _transitions = meter.CreateCounter<long>("taixiu.round.transitions", description: "Round transitions this host's driver made, by kind");
        _lease = meter.CreateCounter<long>("taixiu.lease", description: "The lease acquired, lost, lapsed, offered, handed over, or taken (after an offer that got no answer), by this host");
        _lag = meter.CreateHistogram<double>("taixiu.narrator.lag", "ms", "From a transition's COMMIT (the database's clock) to the narrator telling it, by kind");
        _narrations = meter.CreateCounter<long>("taixiu.narrations", description: "Changes the narrator told, by kind");
        _watchers = meter.CreateUpDownCounter<long>("taixiu.watchers", description: "Minigame zones watching (sent 1005)");
        _behind = meter.CreateCounter<long>("taixiu.watch.behind", description: "Zones that fell behind and get a snapshot in place of frames, by reason");
        _snapshots = meter.CreateCounter<long>("taixiu.snapshots", description: "Snapshots (1005) read, by outcome");
        _chatHeld = meter.CreateCounter<long>("taixiu.chat.held", "{line}", "Chat lines never told live: they waited their writer's turn until they were too old, or over a bound; told to their writers' zones alone");
        _chatUnread = meter.CreateCounter<long>("taixiu.chat.unread", "{line}", "Chat lines this host's narrator never read: it skipped ahead under more lines than it can read while they are young");
    }

    public Meter Meter { get; }

    /// <summary>For drivers, writers and narrators built without a host (tests): numbers nobody reads, shared.</summary>
    public static TaiXiuMetrics Unread { get; } = new(new Meter(MeterName));

    public void Bet(BetPlacement placement, TimeSpan waited)
    {
        var outcome = placement switch
        {
            { Receipt: not null } => "taken",
            { Refusal: { } refusal } => "refused " + refusal,
            { MayBeTaken: true } => "unknown",
            _ => "busy",
        };
        _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _confirm.Record(waited.TotalMilliseconds);
    }

    public void Batch(int bets, TimeSpan took)
    {
        _batchSize.Record(bets);
        _batchDuration.Record(took.TotalMilliseconds);
    }

    /// <summary>A batch goes again after an attempt that did not end it: counted, with how long it has been in flight.</summary>
    public void BatchResent(TimeSpan age)
    {
        _batchResends.Add(1);
        _batchAge.Record(age.TotalMilliseconds);
    }

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string happened) => _lease.Add(1, new KeyValuePair<string, object?>("event", happened));

    public void Lag(string kind, TimeSpan lag) => _lag.Record(Math.Max(0, lag.TotalMilliseconds), new KeyValuePair<string, object?>("kind", kind));

    public void Narrated(string kind) => _narrations.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Watching(int change) => _watchers.Add(change);

    public void FellBehind(string reason) => _behind.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void Snapshot(string outcome) => _snapshots.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void ChatHeld(int lines) => _chatHeld.Add(lines);

    public void ChatUnread(int lines) => _chatUnread.Add(lines);

    public void Dispose() => Meter.Dispose();
}

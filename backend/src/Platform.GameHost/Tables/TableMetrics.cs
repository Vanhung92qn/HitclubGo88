using System.Diagnostics.Metrics;

namespace Platform.GameHost.Tables;

/// <summary>
/// The card tables' numbers as .NET meters (docs/THIET-KE-P6.md §5.17), read in process by the game host's metrics line and
/// by a collector later. Tags are few and bounded — an outcome, a reason — never a player, a table or a round.
/// </summary>
internal sealed class TableMetrics
{
    public const string MeterName = "Platform.Tables";

    private readonly UpDownCounter<long> _open;
    private readonly Counter<long> _rounds;
    private readonly Counter<long> _holdRefused;
    private readonly Counter<long> _moves;
    private readonly Counter<long> _machineTurns;
    private readonly Counter<long> _commandFaults;
    private readonly Counter<long> _actorFaults;
    private readonly Counter<long> _behind;
    private readonly Counter<long> _dropped;
    private readonly Counter<long> _resends;
    private readonly Counter<long> _joins;
    private readonly Counter<long> _chat;
    private readonly Counter<long> _policy;
    private readonly Counter<long> _doubtSwept;
    private readonly UpDownCounter<long> _registryPending;
    private readonly Counter<long> _registryResends;
    private readonly Counter<long> _reports;
    private readonly Counter<long> _buyIns;
    private readonly Counter<long> _bookings;
    private readonly Counter<long> _watches;
    private readonly Histogram<double> _hold;
    private readonly Histogram<double> _settle;

    public TableMetrics(IMeterFactory meters)
        : this(meters?.Create(MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private TableMetrics(Meter meter)
    {
        Meter = meter;
        _open = meter.CreateUpDownCounter<long>("tables.open", description: "Tables open in this host's memory");
        _rounds = meter.CreateCounter<long>("tables.rounds", description: "Rounds ended, by outcome: settled, voided (by reason), quarantined, in doubt — anything but settled is to be looked at");
        _holdRefused = meter.CreateCounter<long>("tables.hold.refused", description: "Holds refused, by reason; 'stranded' is money left by a fault");
        _moves = meter.CreateCounter<long>("tables.moves", description: "Room commands of games, by outcome: taken, refused, dropped (by why)");
        _machineTurns = meter.CreateCounter<long>("tables.machine.turns", description: "Turns the machine played for a seat whose clock ran out");
        _commandFaults = meter.CreateCounter<long>("tables.command.faults", description: "Player messages whose handling threw: the message failed, the table went on. Never normal");
        _actorFaults = meter.CreateCounter<long>("tables.actor.faults", description: "Tables closed on a fault no player's input was behind. Never normal");
        _behind = meter.CreateCounter<long>("tables.seat.behind", description: "Bindings whose watch refused a frame: dead, or behind and closing its socket");
        _dropped = meter.CreateCounter<long>("tables.mailbox.dropped", description: "Player messages a table's lane did not take: the lane or the sender's share of it was full");
        _resends = meter.CreateCounter<long>("tables.money.resends", description: "Holds, settlements and voids sent again unchanged because their outcome was not known, by which");
        _joins = meter.CreateCounter<long>("tables.joins", description: "JoinRoom requests, by outcome");
        _registryPending = meter.CreateUpDownCounter<long>("tables.registry.pending", description: "Seat rows to end, table rows to close, reports and looks handed to the registry writer and not yet done: it grows while the database is away");
        _registryResends = meter.CreateCounter<long>("tables.registry.resends", description: "Statements of the registry writer sent again because the database did not answer, by which");
        _doubtSwept = meter.CreateCounter<long>("tables.doubt.swept", description: "Rounds in doubt the resolver ended, by outcome: voided, quarantined");
        _policy = meter.CreateCounter<long>("tables.idle.policy", description: "What the idle policy of waiting tables did, by what: seat absent, seat silent, seat not ready (each a seat removed), owner idle (the table given to another seat), table alone (a table closed)");
        _chat = meter.CreateCounter<long>("tables.chat", description: "Chat lines that reached a table, by outcome: told, dropped (blank, or not one line of text)");
        _reports = meter.CreateCounter<long>("tables.reports", description: "'Báo quây' reports, by outcome: recorded, answered only (the player's second within a minute)");
        _buyIns = meter.CreateCounter<long>("tables.buyins", description: "Buy-ins at tables of the table stack (699), by outcome: applied, refused (by why), echoed (a round on), invalid, conflict — the last two never normal");
        _bookings = meter.CreateCounter<long>("tables.bookings", description: "BOOK_ROOM requests (315) at tables of a game that buys in, by outcome: booked, refused");
        _watches = meter.CreateCounter<long>("tables.watches", description: "Snapshots of a round in progress told to a seat that only watches it, by outcome: shown, not shown (the plain snapshot instead — never normal)");
        _hold = meter.CreateHistogram<double>("tables.hold.duration", "ms", "From a hold's first send to its outcome known, resends included");
        _settle = meter.CreateHistogram<double>("tables.settle.duration", "ms", "From a settlement's first send to its outcome known, resends included");
    }

    public Meter Meter { get; }

    /// <summary>For tables built without a host (tests): numbers nobody reads, shared.</summary>
    public static TableMetrics Unread { get; } = new(new Meter(MeterName));

    public void Opened() => _open.Add(1);

    public void Closed() => _open.Add(-1);

    public void Round(string outcome) => _rounds.Add(1, Tag("outcome", outcome));

    public void HoldRefused(string reason) => _holdRefused.Add(1, Tag("reason", reason));

    public void Move(string outcome) => _moves.Add(1, Tag("outcome", outcome));

    public void MachineTurn() => _machineTurns.Add(1);

    public void Watch(string outcome) => _watches.Add(1, Tag("outcome", outcome));

    public void CommandFault() => _commandFaults.Add(1);

    public void ActorFault() => _actorFaults.Add(1);

    public void Behind() => _behind.Add(1);

    public void Dropped() => _dropped.Add(1);

    public void Resend(string what) => _resends.Add(1, Tag("what", what));

    public void Join(string outcome) => _joins.Add(1, Tag("outcome", outcome));

    public void Chat(string outcome) => _chat.Add(1, Tag("outcome", outcome));

    public void Policy(string what) => _policy.Add(1, Tag("what", what));

    public void DoubtSwept(string outcome, int rounds)
    {
        if (rounds > 0)
        {
            _doubtSwept.Add(rounds, Tag("outcome", outcome));
        }
    }

    public void RegistryPending(int change) => _registryPending.Add(change);

    public void RegistryResend(string what) => _registryResends.Add(1, Tag("what", what));

    public void Report(string outcome) => _reports.Add(1, Tag("outcome", outcome));

    public void BuyIn(string outcome) => _buyIns.Add(1, Tag("outcome", outcome));

    public void Booking(string outcome) => _bookings.Add(1, Tag("outcome", outcome));

    public void Held(TimeSpan took) => _hold.Record(took.TotalMilliseconds);

    public void Settled(TimeSpan took) => _settle.Record(took.TotalMilliseconds);

    private static KeyValuePair<string, object?> Tag(string name, string value) => new(name, value);
}

using System.Collections.Immutable;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>What a host gives every table it holds. No seat registry and no slot is in it: see <see cref="TableActor"/>.</summary>
/// <param name="Money">The hold, the settlement, the void and the quarantine of a table's own round: the ONLY part of the store a table is handed.</param>
internal sealed record TableServices(
    ITableMoney Money,
    RoundIdPool RoundIds,
    TableClock Clock,
    IRandomSource Random,
    IRegistryWrites Registry,
    RetryJitter Jitter,
    TimeProvider Time,
    TablePolicy Policy,
    TableMetrics Metrics,
    ILogger Logger)
{
    /// <summary>
    /// Whether the game's switch is open, as the HOST last read it (its cached read of every game's switch, a second or
    /// two old: step P6.6 fills it in). A table decides no money on it — the hold reads the switch in its own
    /// transaction — and asks it for one thing only: whether an owner that does not start is idle, or has nothing it
    /// could start (docs/THIET-KE-P6.md §5.10). A host that does not say is taken to serve its games.
    /// </summary>
    public Func<int, bool> GameIsOpen { get; init; } = static _ => true;

    /// <summary>
    /// The admin's ban of a person from a game, as the HOST last read it (<see cref="Realtime.PlayerRestrictions"/>, part B2 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G2): the words a sit is refused with, or null. A sit decides no money on it either — the
    /// hold and the deal ask the database again (<see cref="Platform.Infrastructure.Identity.PlayerRestrictionSql.MayPlay"/>). A host that
    /// does not say bans nobody.
    /// </summary>
    public Func<long, int, string?> GameRefusal { get; init; } = static (_, _) => null;

    /// <summary>
    /// The admin's chat ban of a person, everywhere or in a game, as the HOST last read it (part B3, gate C3): the words a chat line of a seat
    /// is refused with, or null. A host that does not say bans nobody.
    /// </summary>
    public Func<long, int, string?> ChatRefusal { get; init; } = static (_, _) => null;

    /// <summary>
    /// THE PLATFORM'S RULE FOR ONE CHAT LINE: the line as it is told, or null when it is dropped without a word
    /// (docs/THIET-KE-P6.md §5.13). The frame names no game, so it is HANDED the rule — the one game #1 learnt in its
    /// reviews (a tab is a space; nothing visible, a line break or another control character, marks piled on a letter,
    /// a control that turns the text around: dropped). Required: a host that forgot it would not compile, where a
    /// default would have been a table whose chat is silently dead — or a second rule.
    /// </summary>
    public required Func<string, string?> ChatLine { get; init; }

    /// <summary>
    /// Who deals a round: the game's own deal, or one the admin's levers chose among the game's deals
    /// (docs/THIET-KE-CAN-THIEP-GAME-BAI.md). A host that gives none deals every round the game's own way.
    /// </summary>
    public TableDealer Dealer { get; init; } = TableDealer.Plain;

    /// <summary>
    /// The wire the host's sockets speak (<see cref="Platform.Protocol.Tables.TableWireKind"/>), chosen once with its socket dialect: every
    /// snapshot a table draws carries it to its game, and the table's own frames — a seat taken, a chat line — are written for it
    /// (docs/cong/go88/THIET-KE-BAN-CHOI.md §3.6). Required: a host that forgot it would not compile, where a default would have been
    /// Sunwin's frames on a generation-B host, and nothing would have said so (the portal lead's review of B2).
    /// </summary>
    public required Platform.Protocol.Tables.TableWireKind Wire { get; init; }
}

/// <summary>Which table: its row's id, its game, its stake, its size, and the claim of the host that opened it.</summary>
internal sealed record TableIdentity(long TableId, ITableGame Game, long Stake, int Seats, SlotClaim Host);

/// <summary>
/// A table as anybody may look at it from any thread, without asking its loop: what matchmaking and the gateway's quick
/// answers read. A moment old at the most; whoever acts on it asks the table itself next (a reservation, a join back).
/// </summary>
/// <param name="InPlay">A round is being dealt, played, settled or shown: somebody who sits down now watches to its end.</param>
/// <param name="TakesSeats">Open, and its host is not retiring.</param>
/// <param name="Free">Places neither taken nor reserved.</param>
/// <param name="Seated">The players with a seat here that is THEIRS still: not one they left while its round runs.</param>
/// <param name="Reserved">The players a place is kept for while their seat row is written.</param>
/// <param name="Rows">The seat row of every seat in memory, a seat that left in mid-round among them: the sittings this table keeps.</param>
/// <param name="LeavingRows">The rows of the seats that left a round their game let them leave: kept until it has settled.</param>
internal sealed record TableGlance(
    bool Closed, bool InPlay, bool TakesSeats, int Free, ImmutableArray<long> Seated, ImmutableArray<long> Reserved, ImmutableArray<long> Rows, ImmutableArray<long> LeavingRows)
{
    /// <summary>
    /// The round in play was dealt to machines alone and its clock is held for a person (docs/THIET-KE-BOT-GAME-BAI.md
    /// §4.7, part E): somebody who sits down now watches the machines play it out.
    /// </summary>
    public bool Held { get; init; }

    /// <summary>The director's permit for a round of machines alone is there, not spent nor taken back (part E).</summary>
    public bool StagePermit { get; init; }

    /// <summary>The player has a seat here, or a place kept: a room frame of an unbound socket of theirs is answered by closing it.</summary>
    public bool Holds(long playerId) => Seated.Contains(playerId) || Reserved.Contains(playerId);

    /// <summary>A seat in memory keeps this row: it is a sitting, not garbage.</summary>
    public bool Keeps(long seatRowId) => Rows.Contains(seatRowId);

    /// <summary>The row is kept for its round only: its player left, and is not sent back to it.</summary>
    public bool IsLeaving(long seatRowId) => LeavingRows.Contains(seatRowId);
}

/// <summary>
/// ONE table: its seats, its owner, who is ready, its phase, and the round a game plays at it (docs/THIET-KE-P6.md §5.2,
/// §5.10–5.12). One loop reads its two lanes and nothing else ever touches its state, so every change of a table happens
/// in turn: there is no "read, await, write" across another change.
/// </summary>
/// <remarks>
/// <para><b>What a table may wait for.</b> Inside a turn it waits for exactly four things, all of them its OWN round's
/// money — the hold (phase Dealing), the settlement (phase Settling), and the void and the quarantine when it closes —
/// and for the pause before one of them is sent again. Never for the seat registry, a notice, a report, a balance to
/// show, the bus. That is structure, not care: the table is handed <see cref="ITableMoney"/> and no other part of the
/// store (<see cref="TableServices"/>), and Platform.GameHost.Tests pins every <c>await</c> of these files.</para>
/// <para><b>A player's input never ends a round.</b> A message of the players' lane that throws is a failure of THAT
/// message: the round is an immutable value swapped only when a whole step succeeded, the sender is told "busy", it is
/// counted and logged, and the table goes on. Only a fault with no player's input behind it — in a round's Begin or
/// Elapsed, in the table's own turn — closes the table, and then by the store's rungs: void; quarantine if the void is
/// invalid; and never a void for a settlement or a hold whose outcome is not known — that round is IN DOUBT: the table
/// closes, and the resolver of rounds in doubt ends it without a restart of the host.</para>
/// <para><b>Only what happened is told, and money only after its COMMIT.</b> A deal after the hold's, a result after the
/// settlement's and built from the rows it wrote; the words of a closing table say "refunded" only when a void committed.</para>
/// </remarks>
internal sealed partial class TableActor : IClockTarget
{
    private readonly TableMailbox _mailbox = new();
    private readonly TableAudience _audience;
    private readonly Seat?[] _seats;
    private readonly Dictionary<long, Reserved> _reservations = [];
    private readonly Action<TableActor, bool> _closed;
    private readonly RoomCommandTable _commands;

    private readonly ITableGame _game;
    private readonly ITableMoney _money;
    private readonly RoundIdPool _roundIds;
    private readonly TableClock _clock;
    private readonly IRandomSource _random;
    private readonly TableDealer _dealer;
    private readonly IRegistryWrites _registry;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly TablePolicy _policy;
    private readonly TableMetrics _metrics;
    private readonly ILogger _logger;
    private readonly Func<int, bool> _gameIsOpen;
    private readonly Func<long, int, string?> _gameRefusal;
    private readonly Func<long, int, string?> _chatRefusal;
    private readonly Func<string, string?> _chatLine;
    private readonly Platform.Protocol.Tables.TableWireKind _wire;
    private readonly SlotClaim _host;
    private readonly long _stake;

    // Set at a table of the table stack (docs/THIET-KE-VI-BAN.md): how its seats buy their chips.
    private readonly BuyInRules? _buyIn;

    private Stage _stage = Stage.Waiting;
    private int? _owner;
    private int _lastOwner = -1;
    private long _lastReservation;
    private bool _retiring;
    private bool _closing;
    private TableGlance _glance;
    private long _handled;

    // Of the turn in progress: the places told a snapshot in it, the places invited to say "ready" (204) in it, whether a
    // "ready" the table knew of was taken back, and whether a countdown the pages show ended without a deal.
    private readonly HashSet<int> _toldSnapshot = [];
    private readonly HashSet<int> _invited = [];
    private bool _readyTakenBack;
    private bool _countdownEnded;

    /// <param name="closed">Called once, from the table's loop, when the table has closed; true when it stopped because its host was fenced.</param>
    public TableActor(TableIdentity identity, TableServices services, Action<TableActor, bool> closed)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(closed);
        var rules = identity.Game.Rules;
        if (!rules.TableSizes.Contains(identity.Seats) || !rules.Stakes.Contains(identity.Stake) || rules.MinimumPlayers < 2 || rules.ResultDisplay <= TimeSpan.Zero)
        {
            throw new ArgumentException($"Game {identity.Game.GameId} serves no table of {identity.Seats} seats at stake {identity.Stake}.", nameof(identity));
        }

        if (rules.Start is not (StartPolicy.OwnerStarts or StartPolicy.ReadyThenCountdown { CountdownCommand: > 0, Countdown.Ticks: > 0 }))
        {
            throw new ArgumentException($"Game {identity.Game.GameId} names no way to start a round, or a countdown with no frame or no time.", nameof(identity));
        }

        if (rules.BuyIn is { } buyIn
            && (buyIn.LeastStakes <= 0 || buyIn.MostStakes < buyIn.LeastStakes || (Int128)buyIn.MostStakes * identity.Stake > MostHold
                || buyIn.DealtFromStakes < 1 || buyIn.DealtFromStakes > buyIn.LeastStakes))
        {
            throw new ArgumentException($"Game {identity.Game.GameId} buys chips from {buyIn.LeastStakes} to {buyIn.MostStakes} stakes and deals from {buyIn.DealtFromStakes}: a sitting buys one at least, holds what a frame carries, and its least buy-in is dealt in.", nameof(identity));
        }

        TableId = identity.TableId;
        _game = identity.Game;
        _stake = identity.Stake;
        _host = identity.Host;
        _buyIn = rules.BuyIn;
        _seats = new Seat?[identity.Seats];
        _audience = new TableAudience(identity.TableId, identity.Seats);
        _commands = TableCommands.For(identity.Game);
        _money = services.Money;
        _roundIds = services.RoundIds;
        _clock = services.Clock;
        _random = services.Random;
        _dealer = services.Dealer;
        _registry = services.Registry;
        _jitter = services.Jitter;
        _time = services.Time;
        _policy = services.Policy;
        _metrics = services.Metrics;
        _logger = services.Logger;
        _gameIsOpen = services.GameIsOpen;
        _gameRefusal = services.GameRefusal;
        _chatRefusal = services.ChatRefusal;
        _chatLine = services.ChatLine;
        _wire = services.Wire;
        _closed = closed;
        _glance = Look();
        _metrics.Opened();
    }

    /// <summary>
    /// The phases of a table (docs/THIET-KE-P6.md §5.2). It waits for the ledger in Dealing and Settling only, where no
    /// move is valid. A table of a game that counts down to its rounds (<see cref="StartPolicy.ReadyThenCountdown"/>)
    /// counts down while it is Waiting: a countdown is a waiting table with a clock on it, every rule of a waiting table
    /// still its rule (<see cref="_countdown"/>).
    /// </summary>
    private enum Stage
    {
        Waiting,
        Dealing,
        Playing,
        Settling,
        Showing,
        Closed,
    }

    /// <summary>Why a table closes: what decides the reason of a void and the words its seats read.</summary>
    private enum CloseCause
    {
        Empty,
        Alone,
        Fault,
        Retire,
        RetireLimit,
        Stop,
        Operator,
    }

    public long TableId { get; }

    public int GameId => _game.GameId;

    public long Stake => _stake;

    public int Places => _seats.Length;

    /// <summary>The table as it stood at the end of its last change. Any thread.</summary>
    public TableGlance Glance => Volatile.Read(ref _glance);

    /// <summary>Messages handled to their end so far. Any thread.</summary>
    public long Handled => Interlocked.Read(ref _handled);

    /// <summary>Messages waiting for the table's loop now. Any thread.</summary>
    public int Waiting => _mailbox.Depth;

    /// <summary>Nothing waits and nothing is being handled, as far as two reads a moment apart can say. Any thread.</summary>
    public bool Idle => _mailbox.Depth == 0 && _mailbox.Taken == Handled;

    /// <summary>The internal lane: never refused while the table lives. Any thread; never waits.</summary>
    public bool Post(InternalMessage message) => _mailbox.Post(message);

    /// <summary>The players' lane. Any thread; never waits. What is not taken is counted, and its sender pays for it.</summary>
    public Delivery TryPost(PlayerMessage message)
    {
        var delivery = _mailbox.TryPost(message);
        if (delivery == Delivery.Full)
        {
            _metrics.Dropped();
        }

        return delivery;
    }

    void IClockTarget.ClockDue(long deadline) => _mailbox.Post(new ClockDue(deadline));

    void IClockTarget.ClockFailed(Exception fault) => _mailbox.Post(new ClockBroke(TableLog.Describe(fault)));

    /// <summary>
    /// The table's loop: one message at a time, the internal lane first, until the table has closed and answered what
    /// still waited. At <paramref name="stop"/> — the host ends NOW — it stops where it is and does nothing more: a round
    /// left running is voided by the slot's next start-up, exactly once (docs/THIET-KE-P6.md §5.16).
    /// </summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (_stage != Stage.Closed || _mailbox.Depth > 0)
            {
                await _mailbox.WaitAsync(stop);
                await DrainAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>Handles everything that waits now, in the lanes' order. The loop's body; tests drive a table through it by hand.</summary>
    internal async ValueTask DrainAsync(CancellationToken stop)
    {
        while (_mailbox.TryTake(out var message))
        {
            await HandleAsync(message, stop);
            Interlocked.Increment(ref _handled);
        }
    }

    private async ValueTask HandleAsync(TableMessage message, CancellationToken stop)
    {
        if (_stage == Stage.Closed)
        {
            AfterClose(message);
            return;
        }

        _toldSnapshot.Clear();
        _invited.Clear();
        _readyTakenBack = false;
        _countdownEnded = false;
        if (message is PlayerMessage fromPlayer)
        {
            try
            {
                await HandlePlayerAsync(fromPlayer, stop);
            }
            catch (Exception fault) when (!Ended(fault, stop))
            {
                CommandFailed(fromPlayer, fault);
            }
        }
        else
        {
            try
            {
                await HandleOwnAsync((InternalMessage)message, stop);
            }
            catch (Exception fault) when (!Ended(fault, stop))
            {
                await FaultAsync("the table's own turn", fault, stop);
            }
        }

        try
        {
            await UpkeepAsync(stop);
        }
        catch (Exception fault) when (!Ended(fault, stop))
        {
            await FaultAsync("the table's upkeep", fault, stop);
        }

        Publish();
    }

    private ValueTask HandlePlayerAsync(PlayerMessage message, CancellationToken stop)
    {
        switch (message)
        {
            case Reserve reserve:
                OnReserve(reserve);
                break;
            case Confirm confirm:
                OnConfirm(confirm);
                break;
            case Release release:
                OnRelease(release.ReservationId);
                break;
            case Rejoin rejoin:
                OnRejoin(rejoin);
                break;
            case Leave leave:
                OnLeave(leave);
                break;
            case RoomCommandReceived command:
                return OnRoomCommandAsync(command, stop);
            case BalanceSeen seen:
                OnBalanceSeen(seen.Balances);
                break;
            default:
                throw new InvalidOperationException($"A player's message of an unknown kind: {message.GetType().Name}.");
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask HandleOwnAsync(InternalMessage message, CancellationToken stop)
    {
        switch (message)
        {
            case ClockDue due:
                return OnClockDueAsync(due.Deadline, stop);
            case BindingDetached detached:
                if (_audience.SeatOf(detached.Binding) is { } place)
                {
                    _audience.Detach(place);
                    Unbound(_seats[place]);
                }

                return ValueTask.CompletedTask;
            case Retire:
                // A round held for a person plays on: a retiring host waits for nobody.
                _retiring = true;
                LiftHold();
                return _stage == Stage.Waiting ? CloseAsync(CloseCause.Retire, stop) : ValueTask.CompletedTask;
            case Unretire:
                _retiring = false;
                return ValueTask.CompletedTask;
            case RetireLimit:
                _retiring = true;
                return CloseAsync(_liveRound is null ? CloseCause.Retire : CloseCause.RetireLimit, stop);
            case Stop:
                return CloseAsync(CloseCause.Stop, stop);
            case CloseRequested:
                return CloseAsync(CloseCause.Operator, stop);
            case ClockBroke broke:
                var round = _liveRound ?? 0;
                Say(_metrics.ActorFault, () => TableLog.TableFault(_logger, TableId, round, "the host's clock", broke.Fault));
                return CloseAsync(CloseCause.Fault, stop);
            case StageRound stage:
                OnStage(stage);
                return ValueTask.CompletedTask;
            case HoldRound hold:
                OnHold(hold);
                return ValueTask.CompletedTask;
            case ReadRecord read:
                OnReadRecord(read);
                return ValueTask.CompletedTask;
            default:
                throw new InvalidOperationException($"A message of the table's own of an unknown kind: {message.GetType().Name}.");
        }
    }

    /// <summary>
    /// What every turn ends with: a seat whose watch refused a frame is unbound (its socket is closing; nothing was skipped
    /// for a seat that stays bound), a table nobody sits at closes, a countdown that can no longer deal ends, a waiting
    /// table whose owner has nobody behind it passes the ownership on, a waiting table at which a "ready" was taken back
    /// or a countdown ended is told afresh — and a waiting table's idle policy is applied (<see cref="ApplyPolicyAsync"/>),
    /// a countdown starts where enough seats are ready (<see cref="StartCountdown"/>), and the table's next look at
    /// itself is armed.
    /// </summary>
    private async ValueTask UpkeepAsync(CancellationToken stop)
    {
        // A round held for a person (part E) of a game whose switch the host reads closed plays on: nobody is sent there now.
        if (_held && !_gameIsOpen(_game.GameId))
        {
            LiftHold();
        }

        while (true)
        {
            while (_audience.TakeLost(out var place))
            {
                _metrics.Behind();
                Unbound(_seats[place]);
            }

            if (_stage is Stage.Waiting or Stage.Showing && _reservations.Count == 0 && !Seated().Any())
            {
                await CloseAsync(CloseCause.Empty, stop);
                return;
            }

            // Before anything is told afresh: what this turn tells the pages must not show a countdown that is over.
            if (_countdown is not null && (_stage != Stage.Waiting || ReadyCount() < _game.Rules.MinimumPlayers || !(PersonReady() || StagePermitted())))
            {
                EndCountdown();
            }

            if (_stage == Stage.Waiting && !EnsureOwner(fresh: null) && (_readyTakenBack || _countdownEnded))
            {
                TellWaitingAfresh();
            }

            _readyTakenBack = false;
            _countdownEnded = false;

            // Whatever the policy changed — a seat gone, a mark taken back, the table given to another seat — the table
            // is looked at again as it now stands.
            if (_stage == Stage.Waiting && await ApplyPolicyAsync(stop))
            {
                continue;
            }

            if (!_audience.AnyLost)
            {
                break;
            }
        }

        StartCountdown();
        ArmPolicy();
    }

    /// <summary>A message found waiting after the table closed: whoever waits for its answer gets one.</summary>
    private static void AfterClose(TableMessage message)
    {
        switch (message)
        {
            case Leave leave when leave.Reply.TryClaim():
                // The seat is gone with the table: the page goes back to the table list.
                leave.Reply.Answer(new LeaveAnswer(Left: true));
                break;
            case PlayerMessage fromPlayer:
                fromPlayer.Decline();
                break;
            case StageRound stage:
                stage.Reply.Decline();
                break;
            case HoldRound hold:
                hold.Reply.Decline();
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// A player's message threw: THAT message failed. Whoever waits for its answer is told it was not served, the sender
    /// of a room command reads "busy", and the table goes on as it was (docs/THIET-KE-P6.md §5.2, layer 3).
    /// </summary>
    /// <remarks>
    /// This runs inside the handler of the failure itself: what throws here has no handler left and would end the table's
    /// LOOP. So what it counts and writes cannot throw (<see cref="Say"/>; review FM2-2), and the rest of it is the
    /// table's own state, an ask's answer and a watch.
    /// </remarks>
    private void CommandFailed(PlayerMessage message, Exception fault)
    {
        var received = message as RoomCommandReceived;
        var command = received?.Command ?? 0;
        var round = _liveRound ?? 0;
        Say(_metrics.CommandFault, () => TableLog.CommandFailed(_logger, TableId, round, message.PlayerId, message.GetType().Name, command, TableLog.Describe(fault)));
        message.Decline();
        if (received is not null && _audience.SeatOf(received.Binding) is { } place)
        {
            _audience.Tell(place, Protocol.Tables.TableFrames.Error(TableWords.Busy));

            // The owner's start that failed leaves the table waiting, and its page without a start button: as after
            // every refused start, the owner is told the ready marks again (RefuseStart; review FC-1). (A start that
            // consumed a countdown ended it already: the table is told afresh in this turn's upkeep.)
            var start = received.Command == Protocol.Tables.TableWire.StartNow
                || (received.Command == Protocol.Tables.TableWire.Ready && _game.Rules.Start is StartPolicy.OwnerStarts);
            if (start && _stage == Stage.Waiting && place == _owner && _seats[place] is { } owner)
            {
                ReplayReady(owner);
            }
        }
    }

    private static bool Ended(Exception fault, CancellationToken stop) => fault is OperationCanceledException && stop.IsCancellationRequested;

    private long Now => _time.GetTimestamp();

    private long After(TimeSpan span) => Now + TableClock.Stamps(_time, span);

    private void Publish() => Volatile.Write(ref _glance, Look());

    private TableGlance Look()
    {
        var seated = ImmutableArray.CreateBuilder<long>();
        var rows = ImmutableArray.CreateBuilder<long>();
        var leaving = ImmutableArray.CreateBuilder<long>();
        var taken = 0;
        foreach (var seat in _seats)
        {
            if (seat is null)
            {
                continue;
            }

            taken++;
            rows.Add(seat.RowId);
            if (seat.Leaving)
            {
                leaving.Add(seat.RowId);
            }
            else
            {
                seated.Add(seat.PlayerId);
            }
        }

        var closed = _stage == Stage.Closed;
        return new TableGlance(
            closed,
            InPlay: _stage is not (Stage.Waiting or Stage.Closed),
            TakesSeats: !closed && !_closing && !_retiring,
            Free: closed ? 0 : _seats.Length - taken - _reservations.Count,
            seated.ToImmutable(),
            [.. _reservations.Values.Select(reserved => reserved.PlayerId)],
            rows.ToImmutable(),
            leaving.ToImmutable())
        {
            Held = _held && !closed,
            StagePermit = _stageUntil > 0 && !closed,
        };
    }

    /// <summary>The host's clock could not tell this table of a deadline: the table is faulty.</summary>
    private sealed record ClockBroke(string Fault) : InternalMessage;

    /// <summary>A place kept for a join: which, for whom, and the deadline that ends it.</summary>
    private readonly record struct Reserved(int Place, long PlayerId, long Deadline);

    /// <summary>A seat that somebody has: who, what the table shows of them, and what the round in progress knows of the seat.</summary>
    private sealed class Seat(int place, long playerId, long rowId)
    {
        public int Place { get; } = place;

        public long PlayerId { get; } = playerId;

        /// <summary>The seat row of THIS sitting: what the registry writer is handed when the seat is given up.</summary>
        public long RowId { get; } = rowId;

        /// <summary>A machine sits here, not a person: the seat was taken with a machine's watch (<see cref="IMachineWatch"/>). For the whole sitting.</summary>
        public bool Machine { get; init; }

        public string DisplayName { get; set; } = "";

        /// <summary>The avatar the player chose, or null for the one its id gives.</summary>
        public short? AvatarId { get; set; }

        /// <summary>The login of the socket bound to the seat now: what a hold checks.</summary>
        public long LoginId { get; set; }

        /// <summary>The player's balances as the table last learnt them: to SHOW at the seat, never to decide money on (CLAUDE.md rule 12).</summary>
        public PlayerBalances Shown { get; set; }

        /// <summary>The socket bound NOW said "ready": lost with the binding, and at every deal.</summary>
        public bool Ready { get; set; }

        /// <summary>The table has been told of <see cref="Ready"/>: false for one said during a result phase, until the phase ends.</summary>
        public bool ReadyTold { get; set; }

        /// <summary>Until when (the host's clock) frames to the seat's binding are held after its snapshot; 0 when not.</summary>
        public long QuietUntil { get; set; }

        /// <summary>Dealt in to the round in progress, or to the one whose result is shown.</summary>
        public bool Dealt { get; set; }

        /// <summary>Commands of its own the round took.</summary>
        public int OwnMoves { get; set; }

        /// <summary>Turns the machine played for it.</summary>
        public int MachineMoves { get; set; }

        /// <summary>
        /// The balance the settlement of the round just played WROTE for the seat, until the result phase ends: what the
        /// seat is judged on then ("can it cover the next round?"). Kept apart from <see cref="Shown"/>, which news of
        /// the bus may change meanwhile — and that news may be older than the settlement.
        /// </summary>
        public long? Settled { get; set; }

        /// <summary>
        /// Since when (the host's clock) the seat has had NO SOCKET: set when its binding ends, cleared when a socket takes
        /// the seat again. At a waiting table the seat keeps its place <see cref="TablePolicy.AbsentSeatKept"/> from then.
        /// </summary>
        public long? AbsentSince { get; set; }

        /// <summary>
        /// Since when a waiting table has FOUND the seat silent — bound, and no ping within the policy: it keeps its
        /// place <see cref="TablePolicy.SilentSeatKept"/> from then. Cleared when it is found alive, at a deal, at a new binding.
        /// </summary>
        public long? SilentSince { get; set; }

        /// <summary>
        /// Since when a waiting table has seen the seat alive, not the owner and NOT READY: it keeps its place
        /// <see cref="TablePolicy.NotReadyKept"/> from then while somebody waits. Cleared by "ready", at a deal, and
        /// while the seat is silent or absent (those have a rule of their own).
        /// </summary>
        public long? NotReadySince { get; set; }

        /// <summary>When (the host's clock) the seat's "Báo quây" was last RECORDED: one a minute a player. Null: never.</summary>
        public long? ReportedAt { get; set; }

        /// <summary>
        /// It left a round its game lets a dealt seat leave: the place and its row stay until the round has settled — its
        /// hold is in the round — but for its player the seat is GONE: no login is sent back to it, no join back takes it.
        /// </summary>
        public bool Leaving { get; set; }

        /// <summary>
        /// At a table of the table stack: the seat's chips as the last transaction of its money read or wrote them — to
        /// SHOW, and to leave a short seat out of a deal; the deal itself reads them under the lock (CLAUDE.md rule 12).
        /// </summary>
        public long Chips { get; set; }

        /// <summary>At a table of the table stack: the number of the sitting's next buy-in — every known answer spends one.</summary>
        public int BuyIns { get; set; }

        /// <summary>Since when a waiting table has found the seat SHORT — fewer chips than the least dealt (<see cref="TablePolicy.ShortSeatKept"/>).</summary>
        public long? ShortSince { get; set; }

        /// <summary>At a table of the table stack: the invitation to say "ready" that waits for the seat's chips (<see cref="InviteOnceBought"/>).</summary>
        public bool InviteOwed { get; set; }
    }
}

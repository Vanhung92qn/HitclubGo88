using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>How long a bot thinks: the admin's ranges as its seat took them when it sat down.</summary>
internal sealed record CardBotTiming(TimeSpan ThinkLeast, TimeSpan ThinkMost, TimeSpan ArrangeLeast, TimeSpan ArrangeMost);

/// <summary>
/// ONE bot at ONE table, sitting there as a page does (docs/THIET-KE-BOT-GAME-BAI.md §3, §4.2): it joins through the rooms
/// (seam 3) with its own session; it IS its seat's watch, so the table tells it its seat's frames — the bytes a client reads,
/// and nothing else (CLAUDE.md rule 17); it sends room commands through the rooms, the doors a page uses; and its money moves
/// only on the players' paths. Its loop reads the frames to its player, sends what the player wants once a person would have
/// thought it over, and leaves when asked — at the end of a round it plays, never in one. While the table's own frames (202,
/// 200) show nobody but bots seated it says no "ready" and starts nothing: it sits and waits for a person (§4.7) — and the
/// table, which knows it for a machine (<see cref="IMachineWatch"/>), deals no round that deals no person in, whatever a bot says.
/// The one exception is a round the director stages for a person (§4.7, part E: <see cref="Stage"/>): the bot says its "ready"
/// and starts for it, plays it, and — near its end, while still no person sits there — holds its move and asks the table to
/// hold the round's clock, until a person sits down or <see cref="HoldMost"/> has passed. Beside a person it talks (§13): what it says, and
/// when, is <see cref="CardBotTalk"/>'s, and the seat sends it as a page sends a chat line.
/// </summary>
/// <remarks>
/// As <see cref="ISeatWatch"/> asks, every member a table calls may be called from any thread, never waits and never throws.
/// A seat that falls behind — <see cref="Capacity"/> frames waiting — is dead, as a socket's would close, and its binding is
/// let go (<see cref="ITableRooms.Detached"/>): the table plays its turns as it plays an absent seat's.
/// </remarks>
internal sealed class CardBotSeat : IMachineWatch
{
    /// <summary>The most frames that wait for the seat's loop.</summary>
    public const int Capacity = 256;

    // A word at the table ("ready", "start") comes after half a second to two.
    private static readonly TimeSpan WordLeast = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WordMost = TimeSpan.FromSeconds(2);

    // How often a seat with nothing to do looks again: for a leave the director asked for.
    private static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The shortest the seat sleeps. A delay on a <see cref="TimeProvider"/> counts whole milliseconds: one of less is no sleep
    /// at all, and a seat whose move is due in under a millisecond went round its loop, asking its bot again and again, until
    /// the clock moved on. It sleeps one millisecond instead, and comes to its move that much late.
    /// </summary>
    internal static readonly TimeSpan LeastSleep = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// The longest a bot holds its staged round for a person: long before the table's own limit (TablePolicy.StagedHold, 30
    /// minutes), so that the bot plays its move itself and the round is not finished by the machine's default moves. With the
    /// pause between two staged rounds (CardBotDirector), a pool's one table is at a round about a third of the time.
    /// </summary>
    public static readonly TimeSpan HoldMost = TimeSpan.FromMinutes(6);

    private const int Live = 0;
    private const int Sealed = 1;
    private const int Dead = 2;

    // A frame the table told the seat, OR the whole truth of the round for a machine (part F) — both in the one queue, so a
    // bot reads them in the order the table gave them: the truth at the deal lands with the deal frames, before the decision.
    private readonly Channel<Incoming> _frames = Channel.CreateBounded<Incoming>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _gate = new();
    private readonly Session _session;
    private readonly long _roomId;
    private readonly bool _book;
    private readonly ICardBotGame _game;
    private readonly ICardBotPlayer _player;
    private readonly ITableRooms _rooms;
    private readonly ITableStaging _staging;
    private readonly CardBotThinking _thinking;
    private readonly Func<long, bool> _isBot;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly CardBotTalk? _talk;

    // The loop's own: the bot's voice at its table, when the table last told it anything but chat, and whether it said its goodbye.
    private CardBotTalk.Voice? _voice;
    private DateTimeOffset _movedAt;
    private bool _saidGoodbye;

    // Written under _gate, read anywhere.
    private int _state;

    // The table ended the binding itself (cancelled or sealed it): nothing to let go.
    private volatile bool _endedByTable;

    // The loop's own.
    private RoomBinding? _binding;
    private DateTimeOffset _leaveAgainAt;

    // The players seated at the table as its frames say — its snapshot, then every seat change — this seat's own among them.
    private readonly HashSet<long> _seated = [];
    private bool _seatsKnown;

    private long _tableId;
    private int _rounds;
    private int _leave;
    private int _gone;

    // Until when (UTC ticks) the director lets the bot say "ready" and start where only bots sit (part E). Any thread.
    private long _stagedUntil;

    // The loop's own: the hold of the round in progress was asked for; the move held back meanwhile, and since when.
    private bool _holdAsked;
    private string? _heldMove;
    private DateTimeOffset _heldSince;

    // The loop's own: the round in progress began with nobody but bots here; the rounds of bots alone played so far; the bot's
    // count of rounds played, as the last frame left it.
    private bool _wasInRound;
    private bool _roundAlone;
    private int _alone;
    private int _playedBefore;

    // The loop's own: the seat knows it was dealt in; when its page has shown the deal and the bot has looked at its hand.
    private bool _dealtSeen;
    private DateTimeOffset _settledAt;

    // The sleep the loop is in, or null while it is awake (written by the loop, read anywhere); the sleeps it has begun (the loop's own).
    // Only a test reads them: to move its clock once every seat sleeps on it.
    private Sleep? _asleep;
    private long _sleeps;

    /// <param name="pool">The game, stake and size of the table the seat is for.</param>
    /// <param name="plannedTable">The table the director meant: counted there until the join has its own; 0 for a new table.</param>
    /// <param name="roomId">What the seat joins: the table's own id, booked first; or a pool's number for a new table of it.</param>
    /// <param name="book">The seat books <paramref name="roomId"/> (315) before it joins it: the very table the director meant.</param>
    /// <param name="staging">What the bot asks of its table beyond what a page may: the hold of a round staged for a person (part E).</param>
    /// <param name="sitUntil">When the bot leaves a table no person sits at, to make room for another (§4.7).</param>
    /// <param name="isBot">Whether a player is a bot: the director's word, safe from any thread.</param>
    /// <param name="talk">What the host's bots say at their tables; null for bots that say nothing.</param>
    public CardBotSeat(
        CardBotRow bot,
        PoolKey pool,
        long plannedTable,
        long roomId,
        bool book,
        ICardBotGame game,
        ICardBotPlayer player,
        ITableRooms rooms,
        ITableStaging staging,
        CardBotTiming timing,
        int roundsTarget,
        DateTimeOffset sitUntil,
        Func<long, bool> isBot,
        TimeProvider time,
        ILogger logger,
        CardBotTalk? talk = null)
    {
        ArgumentNullException.ThrowIfNull(bot);
        _session = new Session(bot.PlayerId, bot.LoginId, bot.Username, bot.DisplayName);
        Pool = pool;
        PlannedTable = plannedTable;
        RoundsTarget = roundsTarget;
        SitUntil = sitUntil;
        _roomId = roomId;
        _book = book;
        _game = game;
        _player = player;
        _rooms = rooms;
        _staging = staging;
        _thinking = new CardBotThinking(bot.PlayerId, timing, game.MostThink, Random.Shared.NextDouble);
        _isBot = isBot;
        _time = time;
        _logger = logger;
        _talk = talk;
    }

    public long PlayerId => _session.PlayerId;

    /// <summary>The game, stake and size of the table the seat is for.</summary>
    public PoolKey Pool { get; }

    public int GameId => Pool.GameId;

    public long PlannedTable { get; }

    /// <summary>How many rounds the bot plays at a person's table before it leaves.</summary>
    public int RoundsTarget { get; }

    /// <summary>When the bot leaves a table no person sits at (§4.7).</summary>
    public DateTimeOffset SitUntil { get; }

    /// <summary>The director has asked the bot to leave. Any thread.</summary>
    public bool Leaving => Volatile.Read(ref _leave) == 1;

    /// <summary>The table the seat is at; 0 until its join is answered. Any thread.</summary>
    public long TableId => Volatile.Read(ref _tableId);

    /// <summary>
    /// Rounds the bot was dealt into that have ended and began with a person at the table: a round of bots alone, staged for
    /// a person (§4.7, part E), is none of the rounds the bot plays at a person's table. Any thread.
    /// </summary>
    public int RoundsPlayed => Volatile.Read(ref _rounds);

    /// <summary>The seat's loop has ended: the bot sits nowhere through it any more. Any thread.</summary>
    public bool Gone => Volatile.Read(ref _gone) == 1;

    /// <summary>Frames told to the seat that its loop has not read yet. Any thread.</summary>
    internal int QueuedFrames => _frames.Reader.Count;

    /// <summary>The sleep the seat's loop is in now, on the host's clock — null while the loop is awake. Only a test reads it. Any thread.</summary>
    internal Sleep? Asleep => Volatile.Read(ref _asleep);

    /// <summary>The table's own number: a live seat is a page that just pinged.</summary>
    public TimeSpan SinceLastPing => Volatile.Read(ref _state) == Live ? TimeSpan.Zero : TimeSpan.MaxValue;

    /// <summary>The director asks the bot to leave: at the end of the round it plays, or now when it plays none. Any thread.</summary>
    public void Leave() => Volatile.Write(ref _leave, 1);

    /// <summary>
    /// The director has let the bot's table deal its bots one round staged for a person (§4.7, part E): until
    /// <paramref name="until"/> the bot says its "ready" and starts where only bots sit. Any thread.
    /// </summary>
    public void Stage(DateTimeOffset until) => Interlocked.Exchange(ref _stagedUntil, until.UtcTicks);

    private bool Staging(DateTimeOffset now) => now.UtcTicks < Interlocked.Read(ref _stagedUntil);

    public bool Tell(RoomBinding to, WireFrame frame) => Take(to, frame, last: false);

    /// <summary>A bot has no scene to change: a snapshot's quiet holds nothing back.</summary>
    public bool TellSnapshot(RoomBinding to, WireFrame snapshot, TimeSpan quiet) => Take(to, snapshot, last: false);

    /// <summary>
    /// The whole truth of the round — every dealt seat's view (part F) — behind the frames told so far: the loop hands it to
    /// the player before its next decision. Never fatal: a full queue drops it (the bot plays with what it last saw), where a
    /// frame behind would kill the seat. Any thread, as the table's telling is.
    /// </summary>
    public void SeeTruth(RoomBinding to, ImmutableArray<SeatView> views, bool give)
    {
        if (to is null || views.IsDefault)
        {
            return;
        }

        lock (_gate)
        {
            if (_state == Live)
            {
                _frames.Writer.TryWrite(new Incoming(to, Frame: null, new CardBotSight(views, give, _isBot), Round: null));
            }
        }
    }

    /// <summary>What everybody at the table was told of a round, behind the frames that said it: for the bot's talk alone. Dropped by a full queue, as the truth is.</summary>
    public void SeeRound(RoomBinding to, TableRoundSeen seen)
    {
        if (_talk is null || to is null || seen is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_state == Live)
            {
                _frames.Writer.TryWrite(new Incoming(to, Frame: null, Sight: null, seen));
            }
        }
    }

    public void Seal(RoomBinding to, WireFrame last)
    {
        _endedByTable = true;
        Take(to, last, last: true);
    }

    public void Cancel()
    {
        _endedByTable = true;
        Kill();
    }

    /// <summary>The seat's whole life: the join, the play, the leave. Ends with the host's stop; never throws.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            await PlayAsync(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is stopping: its tables end their rounds by themselves.
        }
        catch (Exception ex)
        {
            CardBotLog.SeatFaulted(_logger, PlayerId, TableId, TableLog.Describe(ex));
        }
        finally
        {
            Kill();
            if (_voice is { } voice)
            {
                _talk?.Rise(voice);
            }

            if (_binding is { } binding && !_endedByTable)
            {
                // As a socket that ended: the seat stays, the table plays its turns, its policies take it away.
                _rooms.Detached(binding);
            }

            Volatile.Write(ref _gone, 1);
        }
    }

    private async Task PlayAsync(CancellationToken stop)
    {
        if (_book && await _rooms.BookAsync(new RoomBookRequest(_session, _roomId), stop).ConfigureAwait(false) is not RoomBooking.Booked)
        {
            // Nothing booked, nothing joined: the director plans another bot for the table, or none.
            _endedByTable = true;
            CardBotLog.JoinRefused(_logger, PlayerId, _roomId, "not booked");
            return;
        }

        var join = await _rooms.JoinAsync(new RoomJoinRequest(_session, _roomId, this), stop).ConfigureAwait(false);
        if (join is not RoomJoin.Joined joined)
        {
            _endedByTable = true;
            CardBotLog.JoinRefused(_logger, PlayerId, _roomId, join is RoomJoin.Refused refused ? refused.Words : "closed");
            return;
        }

        _binding = joined.Binding;
        Volatile.Write(ref _tableId, joined.Binding.TableId);
        CardBotLog.Joined(_logger, PlayerId, joined.Binding.TableId, joined.Binding.Seat);
        _movedAt = _time.GetUtcNow();
        _voice = _talk?.Sit(PlayerId, Pool.GameId, Pool.Stake, joined.Binding.TableId, _movedAt);

        (CardBotIntent Intent, DateTimeOffset Due)? pending = null;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            Drain(joined.Binding);
            var state = Volatile.Read(ref _state);
            if (state == Dead || (state == Sealed && !_frames.Reader.TryPeek(out _)))
            {
                CardBotLog.SeatEnded(_logger, PlayerId, joined.Binding.TableId, _endedByTable ? "taken away by its table" : "behind");
                return;
            }

            if (_player.TakeRefusal() is { } words)
            {
                CardBotLog.CommandRefused(_logger, PlayerId, joined.Binding.TableId, words);
            }

            var now = _time.GetUtcNow();

            // Dealt in: what the seat wants now waits for its page to have shown the deal, and for a look at the hand.
            if (_player.InRound != _dealtSeen)
            {
                _dealtSeen = _player.InRound;
                _settledAt = _dealtSeen ? now + _game.DealAnimation + _thinking.LookAtTheDeal() : default;
            }

            var leaving = Leaving;
            if (leaving && !_player.InRound && !_saidGoodbye)
            {
                // Once: a word to the people it leaves, and the while it takes them to read it.
                _saidGoodbye = true;
                if (!Alone && _voice is { } parting && _talk?.Goodbye(parting, now) is { } goodbye)
                {
                    Say(joined.Binding, goodbye);
                    _leaveAgainAt = now + WordLeast + ((WordMost - WordLeast) * Random.Shared.NextDouble()) + WordLeast;
                }
            }

            if (leaving && !_player.InRound && now >= _leaveAgainAt)
            {
                switch (await _rooms.LeaveAsync(new RoomLeaveRequest(_session, joined.Binding, joined.Binding.TableId), stop).ConfigureAwait(false))
                {
                    case RoomLeave.Left:
                        _endedByTable = true;
                        CardBotLog.Left(_logger, PlayerId, joined.Binding.TableId, _player.RoundsPlayed);
                        return;
                    case RoomLeave.RefusedWhilePlaying:
                        // Dealt into a round that began meanwhile: after it.
                        _leaveAgainAt = now + Recheck;
                        break;
                    default:
                        // The table did not answer in time: the seat is let go as a socket's would be.
                        return;
                }
            }

            var want = _player.Want(now);
            if (!Alone)
            {
                // A person sat down: the table took the director's permit back (part E), and so does the bot — a person who
                // leaves again finds bots that wait, not bots that start a round the table would refuse.
                Interlocked.Exchange(ref _stagedUntil, 0);
            }

            if (!_player.InRound)
            {
                _holdAsked = false;
                _heldMove = null;
            }
            else
            {
                // Dealt in: what the director staged is spent. A turn that went by while the bot held it — the table played
                // it when its own hold ran out — holds nothing back any more.
                Interlocked.Exchange(ref _stagedUntil, 0);
                if (_heldMove is not null && want?.Key != _heldMove)
                {
                    _heldMove = null;
                }
            }

            if (leaving && want is { Pace: CardBotPace.Word })
            {
                // A bot on its way out starts no new round; it plays the turns of the one it is in.
                want = null;
            }
            else if (Alone && !(Staging(now) && _staging.IsPermitted(joined.Binding.TableId)) && want is { Command: TableWire.Ready or TableWire.StartNow })
            {
                // Bots alone wait for a person: no mark, no start — a table at rest; but for the round the director stages
                // for one (part E), while the table still has its permit: a round won at the deal spends it with no seat ever
                // in a round, and a start then would only be refused. (Chips it may buy: a seat short of them is taken away by
                // the table even where nobody waits.)
                want = null;
            }
            else if (Alone && want is { Pace: not CardBotPace.Word } move)
            {
                want = await HoldAsync(joined.Binding, move, now, stop).ConfigureAwait(false);
            }
            else if (!Alone && _heldMove is not null)
            {
                // A person sat down: whatever the bot held back goes, after a person's while.
                _heldMove = null;
                want = Renewed(want);
            }

            if (want is null)
            {
                pending = null;
            }
            else if (pending is not { } held || held.Intent.Key != want.Key)
            {
                pending = (want, Due(want, now));
            }

            if (pending is { } due && now >= due.Due)
            {
                _rooms.Command(joined.Binding, due.Intent.Command, AsDecoded(due.Intent.Body));
                _player.Sent(due.Intent, now);
                pending = null;
                continue;
            }

            var wait = pending is { } next ? next.Due - now : Recheck;
            if (_voice is { } voice && !Alone && !leaving)
            {
                var moment = new CardTableMoment(_player.InRound, MyTurn: want is { Pace: not CardBotPace.Word }, now - _movedAt);
                if (_talk!.Next(voice, moment, now) is { } line)
                {
                    Say(joined.Binding, line);
                }

                // Something to say before the seat would wake for its move.
                if (voice.DueAt is { } dueAt && (dueAt > now ? dueAt - now : Recheck) is var untilDue && untilDue < wait)
                {
                    wait = untilDue;
                }
            }

            await WaitAsync(wait, stop).ConfigureAwait(false);
        }
    }

    // A chat line, as a page sends one (102).
    private void Say(RoomBinding binding, string line) =>
        _rooms.Command(binding, TableWire.Chat, AsDecoded(new JsonObject { ["cmd"] = TableWire.Chat, ["mgs"] = line }));

    // A move in a round where only bots sit — a round staged for a person, the one way such a round is dealt (part E). Near its
    // end the bot holds the move back and asks the table to hold the round's clock: until a person sits down (then the move
    // goes, after a person's while), HoldMost has passed, the director asks the bot to leave (it plays the round out first), or
    // the table lifts its hold — its host retires, its game's switch closed: the clock runs again, and the move is the bot's own,
    // not a machine's. Asked once a round; a table that does not hold gets the move as ever, and so does a round not near its end.
    private async Task<CardBotIntent?> HoldAsync(RoomBinding binding, CardBotIntent move, DateTimeOffset now, CancellationToken stop)
    {
        if (_heldMove == move.Key)
        {
            if (now - _heldSince < HoldMost && !Leaving && _staging.IsHeld(binding.TableId))
            {
                return null;
            }

            _heldMove = null;
            return Renewed(move);
        }

        if (_holdAsked || Leaving || !_player.NearTheEnd)
        {
            return move;
        }

        _holdAsked = true;
        if (!await _staging.HoldAsync(binding.TableId, binding.Seat, PlayerId, stop).ConfigureAwait(false))
        {
            return move;
        }

        CardBotLog.Held(_logger, PlayerId, binding.TableId);
        _heldMove = move.Key;
        _heldSince = now;
        return null;
    }

    // A hold ended, and with it the clock the bot went by while it waited: a latest set then has long passed.
    private CardBotIntent? Renewed(CardBotIntent? move)
    {
        _player.ClockRenewed();
        return move is null ? null : move with { Latest = null };
    }

    private void Drain(RoomBinding binding)
    {
        while (_frames.Reader.TryRead(out var told))
        {
            if (!ReferenceEquals(told.To, binding))
            {
                // Every frame a table tells names the binding it is for: one for another is a fault of the code, never a way things go.
                CardBotLog.Misdirected(_logger, PlayerId, told.To.TableId, told.To.Seat, told.To.PlayerId);
                continue;
            }

            if (told.Frame is { } wire)
            {
                if (JsonNode.Parse(wire.Json) is JsonArray frame)
                {
                    Follow(frame);
                    _player.Read(frame);
                    CountRound();
                }
            }
            else if (told.Sight is { } sight)
            {
                _player.See(sight);
            }
            else if (told.Round is { } seen && _voice is { } voice)
            {
                _talk!.See(voice, seen, _isBot, _time.GetUtcNow());
            }
        }

        Volatile.Write(ref _rounds, _player.RoundsPlayed - _alone);
    }

    // A round begins with nobody but bots at the table — dealt so only when staged for a person (part E) — or with a person
    // there; ended, only the latter counts as a round played at a person's table.
    private void CountRound()
    {
        var inRound = _player.InRound;
        var played = _player.RoundsPlayed;
        if (inRound && !_wasInRound)
        {
            _roundAlone = Alone;
        }
        else if (!inRound && _wasInRound && _roundAlone)
        {
            _alone++;
        }
        else if (!inRound && !_wasInRound && played > _playedBefore && Alone)
        {
            // A round begun and ended by one frame — won at the deal: Tiến Lên's 252, Sâm's 701, with no deal before it — among bots alone.
            _alone += played - _playedBefore;
        }

        _wasInRound = inRound;
        _playedBefore = played;
    }

    // Nobody but bots sits at the table, by its own frames; unknown — not alone — until its first snapshot. (It keeps a bot
    // quiet; the table itself is what keeps bots alone from a round.)
    private bool Alone => _seatsKnown && _seated.All(_isBot);

    // Who sits at the table, as the table vocabulary every game shares tells every page: the snapshot's rows (202), then each
    // seat taken (200, t 1) and left (200, t 2).
    private void Follow(JsonArray frame)
    {
        if (frame.Count < 2 || !FrameValues.TryInteger(frame[0], out var type) || type != TableWire.ExtensionResponse
            || frame[1] is not JsonObject payload || !FrameValues.TryInteger(payload["cmd"], out var command))
        {
            return;
        }

        if (command == TableWire.Chat)
        {
            if (_voice is { } voice && PlayerOf(payload["uid"]) is { } writer && FrameValues.TryText(payload["mgs"], out var line))
            {
                _talk!.Hear(voice, writer, _isBot(writer), line, _time.GetUtcNow());
            }

            return;
        }

        _movedAt = _time.GetUtcNow();
        if (command == TableWire.Snapshot)
        {
            _seated.Clear();
            foreach (var row in (payload["ps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (PlayerOf(row["uid"]) is { } player)
                {
                    _seated.Add(player);
                }
            }

            _seatsKnown = true;
        }
        else if (command == TableWire.SeatChange && payload["p"] is JsonObject seat && PlayerOf(seat["uid"]) is { } player)
        {
            if (FrameValues.TryInteger(payload["t"], out var change) && change == 2)
            {
                _seated.Remove(player);
            }
            else
            {
                _seated.Add(player);
            }
        }
    }

    private static long? PlayerOf(JsonNode? uid) =>
        uid is JsonValue value && value.TryGetValue(out string? text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var player) ? player : null;

    /// <summary>Until a frame arrives, or <paramref name="wait"/> has passed on the host's clock.</summary>
    private async Task WaitAsync(TimeSpan wait, CancellationToken stop)
    {
        if (wait <= TimeSpan.Zero || _frames.Reader.TryPeek(out _))
        {
            return;
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var frame = _frames.Reader.WaitToReadAsync(either.Token).AsTask();
        var passed = SleepAsync(wait, _time, either.Token);
        Volatile.Write(ref _asleep, new Sleep(++_sleeps, _time.GetUtcNow() + (wait < LeastSleep ? LeastSleep : wait)));
        await Task.WhenAny(frame, passed).ConfigureAwait(false);
        Volatile.Write(ref _asleep, null);
        await either.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(frame, passed).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The one that lost the race, cancelled here; a stop of the host is read by the loop.
        }
    }

    /// <summary>A sleep of the seat's loop: the how-manieth it began, and until when on the host's clock.</summary>
    internal sealed record Sleep(long Number, DateTimeOffset Until);

    /// <summary>A sleep of <paramref name="wait"/> on <paramref name="time"/>, never shorter than <see cref="LeastSleep"/>.</summary>
    internal static Task SleepAsync(TimeSpan wait, TimeProvider time, CancellationToken stop) =>
        Task.Delay(wait < LeastSleep ? LeastSleep : wait, time, stop);

    // A command as a socket's work loop hands it to the rooms: decoded from the client's codec (MessagePack, its default) —
    // the same nodes every table reads a client's body from, not the ones a bot built in memory.
    private static JsonObject AsDecoded(JsonObject body) =>
        WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body)) as JsonObject
            ?? throw new InvalidOperationException("A bot's command did not come back from the wire codec as an object.");

    // When the seat sends what it wants: a round's first decision once its page has shown the deal and the bot has looked at its hand.
    private DateTimeOffset Due(CardBotIntent intent, DateTimeOffset now)
    {
        var due = (intent.Pace != CardBotPace.Word && _settledAt > now ? _settledAt : now) + Think(intent);
        return intent.Latest is { } latest && latest < due ? latest : due;
    }

    private TimeSpan Think(CardBotIntent intent) =>
        intent.Pace == CardBotPace.Word ? WordLeast + ((WordMost - WordLeast) * Random.Shared.NextDouble()) : _thinking.Over(intent);

    private bool Take(RoomBinding to, WireFrame frame, bool last)
    {
        if (to is null || frame is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (_state != Live)
            {
                return false;
            }

            if (!_frames.Writer.TryWrite(new Incoming(to, frame, Sight: null, Round: null)))
            {
                // Behind: the seat is dead, as a socket that falls behind is closed.
                _state = Dead;
                _frames.Writer.TryComplete();
                return false;
            }

            if (last)
            {
                _state = Sealed;
            }
        }

        return true;
    }

    private void Kill()
    {
        lock (_gate)
        {
            _state = Dead;
            _frames.Writer.TryComplete();
        }
    }

    // One item of the seat's queue: a frame the table told (Frame set), the whole truth of the round for a machine
    // (Sight set — part F), or what everybody was told of a round (Round set — §13). Exactly one of them is set; To is the binding it is for.
    private readonly record struct Incoming(RoomBinding To, WireFrame? Frame, CardBotSight? Sight, TableRoundSeen? Round);
}

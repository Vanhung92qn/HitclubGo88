using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Chan;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>One frame to send: its event name and its data.</summary>
internal sealed record ChanFrame(string Event, JsonObject Data);

/// <summary>What a socket was last told of its table: the round and how many of its moves, the client phase, the players' line, the waiting state.</summary>
internal sealed record ChanTold(long? RoundId, int Moves, int Phase, string? Players, string? Waiting)
{
    /// <summary>Nothing told yet: a socket is first told its table by the answer that seated it (<see cref="ChanNarration.Now"/>).</summary>
    public static ChanTold Nothing { get; } = new(null, 0, -1, null, null);
}

/// <summary>
/// What a socket at a Chắn table is told, frame by frame (docs/HOP-DONG-CHAN.md §5; docs/THIET-KE-CHAN.md §7): every moment of every move
/// since its last frame — an action answered by the frame of its name (<c>pdc</c>, <c>ppc</c>…, the command's id for the one who sent it)
/// and then <c>ptu</c>, which the client waits for within 1.5 s (GS:561-572); every phase on the client's path entered by its frame
/// (GS:450-500, 573-621); one-shot fields only in the frame of what they tell (GW:873-1015). Pure: the table read and the clock in, the
/// frames out.
/// </summary>
internal static class ChanNarration
{
    /// <summary>The answers the client waits a <c>ptu</c> after (GS:404-443).</summary>
    private static readonly HashSet<string> TurnAnswers =
    [
        ChanWire.DiscardResult, ChanWire.DrawResult, ChanWire.EatResult, ChanWire.PassResult, ChanWire.ReturnResult, ChanWire.CallResult,
        ChanWire.ClaimResult, ChanWire.SkipClaimResult, "peu", ChanWire.SkipWinResult,
    ];

    /// <summary>The scene at <paramref name="nowMs"/>: the round shown as it is now, or the waiting table.</summary>
    public static ChanScene Now(ChanTableRead read, long nowMs, IReadOnlyDictionary<long, long> wallets, ChanViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(wallets);
        ArgumentNullException.ThrowIfNull(viewer);
        if (ChanTimeline.Shown(read, nowMs) is { } shown)
        {
            var last = shown.Moves.Count == 0 ? shown.StartedMs : shown.Moves[^1].AtMs;
            return new ChanScene(read, shown, shown.Round, ChanTimeline.Now(shown, nowMs), last, wallets);
        }

        return new ChanScene(read, null, null, ChanTimeline.Waited(WaitingSince(read, viewer.PlayerId)), nowMs, wallets);
    }

    /// <summary>What the socket is told to be where <paramref name="scene"/> is: a join or a resume.</summary>
    public static ChanTold ToldAt(ChanScene scene, ChanViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new ChanTold(
            scene.Shown?.Id ?? scene.Read.Round?.Id,
            scene.Shown?.Changes.Count ?? scene.Read.Round?.Changes.Count ?? 0,
            scene.Phase.Phase,
            ChanView.Players(scene),
            scene.Shown is null ? Waiting(scene, viewer) : null);
    }

    /// <summary>The frames from <paramref name="told"/> to <paramref name="nowMs"/>, and what is then told.</summary>
    public static (IReadOnlyList<ChanFrame> Frames, ChanTold Told) Between(
        ChanTableRead read, long nowMs, IReadOnlyDictionary<long, long> wallets, ChanViewer viewer, ChanTold told)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(wallets);
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(told);
        var frames = new List<ChanFrame>();
        var now = Now(read, nowMs, wallets, viewer);
        var players = ChanView.Players(now);
        if (players != told.Players && told.Players is not null)
        {
            // Who sits changed: the client finds who came and who left by the list (BTGameState.ts:1608-1630).
            var list = new JsonObject { ["ps"] = players, ["ac"] = ChanView.Player(now, viewer)["ac"]!.GetValue<string>() };
            frames.Add(new ChanFrame(ChanWire.PlayerList, list));
        }

        var phase = told.Phase;
        if (now.Shown is { } shown)
        {
            var from = told.Moves;
            var before = told.RoundId == shown.Id ? (from == 0 ? shown.Opening : shown.Changes[from - 1].Round) : shown.Opening;
            if (told.RoundId != shown.Id)
            {
                // A new round: the client goes 0 → 1 → 2 → 3 (GS:84-98), then its moves.
                from = 0;
                var opening = new ChanScene(read, shown, shown.Opening, ChanTimeline.Of(shown, shown.Opening, shown.StartedMs), shown.StartedMs, wallets);
                phase = Enter(frames, opening, viewer, phase, null, null, new Dictionary<string, JsonNode>());
            }

            for (var index = from; index < shown.Changes.Count; index++)
            {
                var move = shown.Moves[index];
                var change = shown.Changes[index];
                var moments = change.Moments.IsEmpty && move.Kind == ChanMoveRow.ByPlayer
                    ? [new RoundMoment([], change.Round)]
                    : change.Moments;
                for (var at = 0; at < moments.Length; at++)
                {
                    var moment = moments[at];
                    var played = at == 0 && move.Kind == ChanMoveRow.ByPlayer ? MoveText.Parse(move.Move!) : null;
                    var answers = played is not null && move.PlayerId == viewer.PlayerId ? move.CommandId : null;
                    var scene = new ChanScene(read, shown, moment.Round, ChanTimeline.Of(shown, moment.Round, move.AtMs), move.AtMs, wallets);
                    phase = Enter(frames, scene, viewer, phase, ActionOf(moment, played), answers, OneShots(shown, before, moment, viewer.PlayerId, move.AtMs));
                    before = moment.Round;
                }
            }

            var clock = new ChanScene(read, shown, shown.Round, ChanTimeline.Now(shown, nowMs), now.AtMs, wallets);
            phase = Enter(frames, clock, viewer, phase, null, null, new Dictionary<string, JsonNode>());
            return (frames, new ChanTold(shown.Id, shown.Changes.Count, phase, players, null));
        }

        // The table waits: the client goes on to 0 from its results (12 → 13 → 0); then a frame whenever its waiting state changes.
        var waiting = Waiting(now, viewer);
        if (ChanTimeline.Path(phase, ChanTimeline.Waiting).Count > 0)
        {
            phase = Enter(frames, now, viewer, phase, null, null, new Dictionary<string, JsonNode>());
        }
        else if (waiting != told.Waiting)
        {
            frames.Add(new ChanFrame(ChanWire.ReadyResult, ChanView.Player(now, viewer)));
        }

        return (frames, new ChanTold(read.Round?.Id, read.Round?.Changes.Count ?? 0, ChanTimeline.Waiting, players, waiting));
    }

    /// <summary>
    /// The frames of one scene: the phases the client must pass through first (each entered at once), then the scene's own frame — the
    /// action's answer then <c>ptu</c>, or the phase's frame, or a <c>ptu</c> carrying one-shot fields. Returns the phase the client is in.
    /// </summary>
    private static int Enter(List<ChanFrame> frames, ChanScene scene, ChanViewer viewer, int phase, string? action, string? commandId, Dictionary<string, JsonNode> shots)
    {
        var path = ChanTimeline.Path(phase, scene.Phase.Phase);
        for (var step = 0; step < path.Count - 1; step++)
        {
            var passing = scene with { Phase = new ChanPhaseAt(path[step], scene.AtMs, scene.AtMs) };
            frames.Add(new ChanFrame(ChanTimeline.FrameOf(path[step]), ChanView.Player(passing, viewer)));
        }

        if (action is not null)
        {
            var answer = With(ChanView.Player(scene, viewer), shots);
            ChanWire.AddCommand(answer, commandId);
            frames.Add(new ChanFrame(action, answer));
            frames.Add(new ChanFrame(ChanWire.TurnUpdate, ChanView.Player(scene, viewer)));
        }
        else if (path.Count > 0)
        {
            frames.Add(new ChanFrame(ChanTimeline.FrameOf(scene.Phase.Phase), With(ChanView.Player(scene, viewer), shots)));
        }
        else if (shots.Count > 0)
        {
            frames.Add(new ChanFrame(ChanWire.TurnUpdate, With(ChanView.Player(scene, viewer), shots)));
        }

        return scene.Phase.Phase;
    }

    /// <summary>A command answered again (sent again by the client, already applied): the state now under the command's answer, then <c>ptu</c>.</summary>
    public static IReadOnlyList<ChanFrame> Answer(ChanScene scene, ChanViewer viewer, string answer, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var data = ChanView.Player(scene, viewer);
        ChanWire.AddCommand(data, commandId);
        return TurnAnswers.Contains(answer) || answer == ChanWire.WinResult
            ? [new ChanFrame(answer, data), new ChanFrame(ChanWire.TurnUpdate, ChanView.Player(scene, viewer))]
            : [new ChanFrame(answer, data)];
    }

    /// <summary>The answer a move's command waits for (GS:796-849).</summary>
    public static string AnswerOf(Move move) => move switch
    {
        Move.ChooseStock or Move.ChooseFlip => ChanWire.DealerDrawResult,
        Move.Draw => ChanWire.DrawResult,
        Move.Eat => ChanWire.EatResult,
        Move.Pass => ChanWire.PassResult,
        Move.Discard => ChanWire.DiscardResult,
        Move.Claim => ChanWire.ClaimResult,
        Move.SkipClaim or Move.SkipClaimWin => ChanWire.SkipClaimResult,
        Move.ReturnCard => ChanWire.ReturnResult,
        Move.DeclareWin or Move.ClaimWin => ChanWire.WinResult,
        Move.SkipWin => ChanWire.SkipWinResult,
        Move.CallOut => ChanWire.CallResult,
        _ => throw new ArgumentOutOfRangeException(nameof(move), move, "No answer for this move."),
    };

    /// <summary>The action a moment tells: the machine's move in it, or the player's own (its first moment); none for the clock alone.</summary>
    private static string? ActionOf(RoundMoment moment, Move? played)
    {
        var move = moment.Events.OfType<RoundEvent.MachinePlayed>().FirstOrDefault()?.Move ?? played;
        return move is null ? null : AnswerOf(move);
    }

    /// <summary>
    /// The one-shot fields of a moment for the viewer (GW:873-1015, 1065-1075, 1286-1325): who drew, ate, discarded, claimed, returned what;
    /// the claim clock (<c>apc</c>, only to the seat that may claim) and "somebody is claiming" (<c>ic</c>, only to the seat it holds up);
    /// a claim let go (<c>skc</c>); the clocks off on a card settled (<c>epc</c>); a fault (<c>pspe</c>); the warning before a win (<c>ub</c>).
    /// </summary>
    private static Dictionary<string, JsonNode> OneShots(ChanRoundRead shown, Round before, RoundMoment moment, long viewerId, long atMs)
    {
        var shots = new Dictionary<string, JsonNode>();
        var round = moment.Round;
        var me = shown.PlaceOf(viewerId);
        string Eui(int seat) => ChanView.Eui(shown.PlayerIds[seat]);
        string Clock(Card card) => string.Create(CultureInfo.InvariantCulture, $"{card.Id}:{atMs}:{round.NextDeadline ?? atMs}");

        foreach (var happened in moment.Events)
        {
            switch (happened)
            {
                case RoundEvent.Drew drew:
                    shots["dc"] = $"{Eui(drew.Seat)}:{drew.Card.Id}";
                    shots["ct"] = Clock(drew.Card);
                    break;
                case RoundEvent.Ate ate:
                    shots["ec"] = $"{Eui(ate.Seat)}:{ate.HandCard.Id}:{Eui(ate.FromSeat)}:{ate.Taken.Id}";
                    break;
                case RoundEvent.Discarded discarded:
                    shots["pc"] = $"{Eui(discarded.Seat)}:{discarded.Card.Id}";
                    shots["ct"] = Clock(discarded.Card);
                    break;
                case RoundEvent.Claimed claimed:
                    shots["cc"] = $"{Eui(claimed.Seat)}:{string.Join(':', claimed.HandCards.Select(card => card.Id))}:{Eui(claimed.FromSeat)}:{claimed.Taken.Id}";
                    break;
                case RoundEvent.Returned returned:
                    shots["tc"] = $"{Eui(returned.Seat)}:{Eui(returned.ToSeat)}:{returned.Card.Id}";
                    shots["ct"] = Clock(returned.Card);
                    break;
                case RoundEvent.WindowOpened when me >= 0:
                    var options = round.OptionsOf(me);
                    var held = HeldUp(round);
                    if ((options & (SeatOptions.Claim | SeatOptions.ClaimWin)) != 0 && round.Awaited.FirstOrDefault(entry => entry.Seat == me) is { } mine)
                    {
                        shots["apc"] = string.Create(CultureInfo.InvariantCulture, $"{Eui(me)}:{atMs}:{mine.Deadline}");
                    }
                    else if (me == held && round.Awaited.Any(entry => entry.Seat != me && (entry.Options & (SeatOptions.Claim | SeatOptions.ClaimWin)) != 0))
                    {
                        shots["ic"] = 1;
                    }

                    if ((options & (SeatOptions.DeclareWin | SeatOptions.ClaimWin)) != 0 && Warning(round.Seats[me]) is { } warning)
                    {
                        shots["ub"] = warning;
                    }

                    break;
                case RoundEvent.SkippedClaim skipped when me >= 0 && (skipped.Seat == me || me == HeldUp(before)):
                    shots["skc"] = 1;
                    break;
                case RoundEvent.Faulted faulted when !shots.ContainsKey("pspe"):
                    var cards = faulted.With is { } with ? $"{faulted.Card.Id}:{with.Id}" : faulted.Card.Id.ToString(CultureInfo.InvariantCulture);
                    shots["pspe"] = $"{Eui(faulted.Seat)}|{ChanView.Code(faulted.Fault)}|{cards}|{(int)faulted.Action}";
                    break;
            }
        }

        if (moment.Events.Any(happened => happened is RoundEvent.Opened) && me >= 0 && me == round.Dealer
            && round.Stage == Stage.Opening && Warning(round.Seats[me]) is { } dealt)
        {
            shots["ub"] = dealt;
        }

        if (ChanView.Lying(before) is { } settled
            && moment.Events.Any(happened => happened is RoundEvent.Ate or RoundEvent.Drew or RoundEvent.Passed or RoundEvent.Claimed or RoundEvent.Won))
        {
            shots["epc"] = settled.Id.ToString(CultureInfo.InvariantCulture);
        }

        return shots;
    }

    /// <summary>The seat a window holds up: the drawer of a drawn card, the next seat after a discarded or returned one.</summary>
    private static int HeldUp(Round round) =>
        round.Exposure is not { } exposure ? -1
        : exposure.Kind == ExposureKind.Drawn ? exposure.SpotSeat
        : round.Next(exposure.SpotSeat);

    /// <summary><c>ub</c> "let a win go before|codes" (GW:1286-1302): what a win would cost the seat, when it would cost something.</summary>
    private static string? Warning(SeatState seat)
    {
        var penalties = seat.Faults.Where(fault => Faults.WeightOf(fault) == FaultWeight.PenaltyIfWin).Distinct().Select(ChanView.Code).ToList();
        return seat.SkippedWin || penalties.Count > 0 ? $"{(seat.SkippedWin ? 1 : 0)}|{string.Join(',', penalties)}" : null;
    }

    /// <summary>The viewer's waiting state as text: a frame goes when it changes.</summary>
    private static string Waiting(ChanScene scene, ChanViewer viewer) => ChanView.Player(scene, viewer).ToJsonString();

    /// <summary>When the viewer's waiting started: the table's, or its own joining when later.</summary>
    private static long WaitingSince(ChanTableRead read, long playerId)
    {
        var joined = read.Seats.FirstOrDefault(seat => seat.PlayerId == playerId)?.JoinedAt.ToUnixTimeMilliseconds() ?? read.Clock.ToUnixTimeMilliseconds();
        return Math.Max(ChanTimeline.WaitingSinceMs(read), joined);
    }

    private static JsonObject With(JsonObject data, Dictionary<string, JsonNode> shots)
    {
        foreach (var (key, value) in shots)
        {
            data[key] = value.DeepClone();
        }

        return data;
    }
}

/// <summary>
/// One socket at one Chắn table: who it is and what it was last told (<see cref="ChanTold"/>), so that every frame goes once, in order. The
/// narrator's frames and a command's answer go through it alike.
/// </summary>
internal sealed class ChanWatch(Platform.GameHost.Games.Cc30.Cc30Session socket, long tableId, ChanViewer viewer)
{
    private readonly Lock _sending = new();
    private ChanTold _told = ChanTold.Nothing;
    private DateTimeOffset _toldRead = DateTimeOffset.MinValue;

    public long TableId { get; } = tableId;

    public long PlayerId => viewer.PlayerId;

    public ChanViewer Viewer => viewer;

    public Platform.GameHost.Games.Cc30.Cc30Session Socket => socket;

    /// <summary>The player sits at the table no more: the narrator took the socket back to the lobby.</summary>
    public bool Gone
    {
        get => Volatile.Read(ref _gone);
        set => Volatile.Write(ref _gone, value);
    }

    private bool _gone;

    /// <summary>The table told as a whole (a join, a resume): <paramref name="frame"/> builds the frame around the viewer's state and the table's.</summary>
    public void Show(ChanTableRead read, long nowMs, IReadOnlyDictionary<long, long> wallets, string eventName, Func<JsonObject, JsonObject, JsonNode> frame)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(frame);
        lock (_sending)
        {
            var scene = ChanNarration.Now(read, nowMs, wallets, viewer);
            var player = ChanView.Player(scene, viewer);
            ChanView.AddResume(player, scene, viewer);

            // A join or a resume reads the active player whatever it is (GameWriter7992.ts _makeScriptActivePlayer splits it unchecked
            // when told it resumes): nobody's turn is an empty one.
            player["ap"] ??= string.Empty;
            socket.SendPrivate(eventName, frame(player, ChanView.Table(scene)), ChanWire.ServiceId);
            _told = ChanNarration.ToldAt(scene, viewer);
            _toldRead = read.Clock > _toldRead ? read.Clock : _toldRead;
        }
    }

    /// <summary>
    /// What happened since the last frame, told; a read older than one already told (a command's answer read after it and told first)
    /// is not told again.
    /// </summary>
    public void Tell(ChanTableRead read, long nowMs, IReadOnlyDictionary<long, long> wallets)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            if (_told == ChanTold.Nothing || read.Clock < _toldRead)
            {
                return;
            }

            var (frames, told) = ChanNarration.Between(read, nowMs, wallets, viewer, _told);
            foreach (var frame in frames)
            {
                socket.SendPrivate(frame.Event, frame.Data, ChanWire.ServiceId);
            }

            _told = told;
            _toldRead = read.Clock;
        }
    }

    /// <summary>A command answered with the state now, naming it — after whatever the narration had to tell first.</summary>
    public void Answer(ChanTableRead read, long nowMs, IReadOnlyDictionary<long, long> wallets, string answer, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_sending)
        {
            if (_told != ChanTold.Nothing && read.Clock >= _toldRead)
            {
                var (frames, told) = ChanNarration.Between(read, nowMs, wallets, viewer, _told);
                foreach (var frame in frames)
                {
                    socket.SendPrivate(frame.Event, frame.Data, ChanWire.ServiceId);
                }

                _told = told;
                _toldRead = read.Clock;
            }

            foreach (var frame in ChanNarration.Answer(ChanNarration.Now(read, nowMs, wallets, viewer), viewer, answer, commandId))
            {
                socket.SendPrivate(frame.Event, frame.Data, ChanWire.ServiceId);
            }
        }
    }
}

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol;

namespace Platform.GameHost.Tables;

/// <summary>
/// Who hears what at ONE table: the bindings of its seats, and the only way a frame leaves the table
/// (docs/THIET-KE-P6.md §5.4). Hidden cards are kept by what can be SAID here, not by care at each call:
/// <list type="bullet">
/// <item>a <see cref="SeatFrame"/> — the one kind of frame that may carry cards nobody else has seen — is told by the
/// two <c>Prepare</c> methods alone, and both take its recipient from the frame itself (<see cref="SeatFrame.Seat"/>):
/// there is no way to say "this seat's frame, to that seat";</item>
/// <item>a <see cref="Narration.Private"/> is told to the binding of its seat and to nobody else, a
/// <see cref="Narration.AllExcept"/> to every binding but its seat's, a <see cref="Narration.Undealt"/> to every binding
/// of a seat that is not of the deal, a <see cref="Narration.Public"/> to all — in ONE function,
/// <see cref="Prepare(ImmutableArray{Narration}, ImmutableArray{DealtSeat})"/>;</item>
/// <item>every other method takes a frame the table built itself (Platform.Protocol.Tables: seats, owner, readiness,
/// words — no builder there has a field for a card). A game's frame is turned into bytes in this file only
/// (Platform.Architecture.Tests: <c>ToWire()</c> is called nowhere else under Tables/).</item>
/// </list>
/// </summary>
/// <remarks>
/// Only the table's loop calls this. A watch that refuses a frame is dead or fell behind (it closes its own socket): its
/// seat is unbound here at once and handed to the table through <see cref="TakeLost"/> — no frame is ever skipped for a
/// seat that stays bound.
/// </remarks>
internal sealed class TableAudience(long tableId, int places)
{
    private readonly Line?[] _lines = new Line?[places];
    private readonly Queue<int> _lost = new();

    /// <summary>The binding of <paramref name="seat"/> now, or null.</summary>
    public RoomBinding? Of(int seat) => _lines[seat]?.Binding;

    /// <summary>The seat <paramref name="binding"/> is bound to NOW — that very binding, not one like it — or null.</summary>
    public int? SeatOf(RoomBinding binding) =>
        binding.TableId == tableId && (uint)binding.Seat < (uint)_lines.Length && ReferenceEquals(_lines[binding.Seat]?.Binding, binding)
            ? binding.Seat
            : null;

    /// <summary>
    /// A new binding of <paramref name="seat"/> through <paramref name="watch"/>, in place of the one it had: the newest
    /// socket wins, and the one replaced is not told — telling it "you left" would make two tabs take the seat from each
    /// other for ever (docs/THIET-KE-P6.md §5.9). What still waited for the old binding dies with it.
    /// </summary>
    public RoomBinding Bind(int seat, long playerId, ISeatWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        _lines[seat]?.Watch.Cancel();
        var binding = new RoomBinding(tableId, seat, playerId);
        _lines[seat] = new Line(binding, watch);
        return binding;
    }

    /// <summary>
    /// How long ago the socket bound to <paramref name="seat"/> last proved a live page (<see cref="ISeatWatch.SinceLastPing"/>)
    /// — and <see cref="TimeSpan.MaxValue"/> for a seat no socket is bound to: nobody is behind it.
    /// </summary>
    public TimeSpan SinceLastPing(int seat) => _lines[seat]?.Watch.SinceLastPing ?? TimeSpan.MaxValue;

    /// <summary>The SOCKET ended the seat's binding: its watch is dead already and is not called.</summary>
    public void Detach(int seat) => _lines[seat] = null;

    /// <summary>The table ends the seat's binding without a word (the seat left on its own request, and its socket was answered).</summary>
    public void Cancel(int seat)
    {
        _lines[seat]?.Watch.Cancel();
        _lines[seat] = null;
    }

    /// <summary>
    /// The table takes the seat away: what waits for its socket is sent, then <paramref name="last"/>, then nothing ever
    /// again. The binding is over BEFORE the frame is queued, so the leave frame can only reach the socket that was bound.
    /// </summary>
    public void Seal(int seat, JsonArray last)
    {
        if (_lines[seat] is not { } line)
        {
            return;
        }

        _lines[seat] = null;
        line.Watch.Seal(line.Binding, Encode(last));
    }

    /// <summary>
    /// Everything a step of a round says, turned into bytes BEFORE any of it is told: a frame that cannot be encoded
    /// fails here, with nothing sent and nothing changed. Who hears each narration is decided here and nowhere else.
    /// </summary>
    /// <param name="deal">The seats of the round: a private frame for any other seat is a fault of the game.</param>
    public static Telling Prepare(ImmutableArray<Narration> tell, ImmutableArray<DealtSeat> deal)
    {
        var items = new List<Told>(tell.Length);
        foreach (var narration in tell)
        {
            switch (narration)
            {
                case Narration.Public told:
                    items.Add(new Told(Reach.Everybody, Seat: -1, Encode(told.Frame.ToWire())));
                    break;
                case Narration.Private told:
                    if (!deal.Any(dealt => dealt.Seat == told.Frame.Seat))
                    {
                        throw new InvalidOperationException($"A round told seat {told.Frame.Seat} a frame of its own, and that seat is not of its deal.");
                    }

                    items.Add(new Told(Reach.Only, told.Frame.Seat, Encode(told.Frame.ToWire())));
                    break;
                case Narration.AllExcept told:
                    items.Add(new Told(Reach.AllBut, told.Seat, Encode(told.Frame.ToWire())));
                    break;
                case Narration.Undealt told:
                    items.Add(new Told(Reach.Undealt, Seat: -1, Encode(told.Frame.ToWire())));
                    break;
                default:
                    throw new InvalidOperationException($"A narration of an unknown kind: {narration.GetType().Name}.");
            }
        }

        return new Telling(items, [.. deal.Select(dealt => dealt.Seat)]);
    }

    /// <summary>Tells what <see cref="Prepare(ImmutableArray{Narration}, ImmutableArray{DealtSeat})"/> made ready, in order. Cannot fail.</summary>
    public void Deliver(Telling telling)
    {
        foreach (var told in telling.Items)
        {
            switch (told.Reach)
            {
                case Reach.Only:
                    Send(told.Seat, told.Frame);
                    break;
                case Reach.AllBut:
                    SendAllBut(told.Seat, told.Frame);
                    break;
                case Reach.Undealt:
                    for (var seat = 0; seat < _lines.Length; seat++)
                    {
                        if (!telling.Dealt.Contains(seat))
                        {
                            Send(seat, told.Frame);
                        }
                    }

                    break;
                default:
                    SendAllBut(seat: -1, told.Frame);
                    break;
            }
        }
    }

    /// <summary>A public frame of a game — its result — ready to tell everybody.</summary>
    public static WireFrame Encode(TableFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return Encode(frame.ToWire());
    }

    /// <summary>
    /// A PUBLIC frame of a game — the result everybody at the table was told — as its page reads it, to be drawn again into
    /// the game's own snapshot of a result phase (<c>TableSnapshot.Result</c>). Built anew at each call.
    /// </summary>
    public static System.Text.Json.Nodes.JsonArray Public(TableFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return frame.ToWire();
    }

    /// <summary>A frame already encoded, to everybody bound.</summary>
    public void TellAll(WireFrame frame) => SendAllBut(seat: -1, frame);

    /// <summary>A frame the table built itself, to everybody bound.</summary>
    public void TellAll(JsonArray own) => SendAllBut(seat: -1, Encode(own));

    /// <summary>A frame the table built itself, to everybody bound but <paramref name="seat"/>.</summary>
    public void TellOthers(int seat, JsonArray own) => SendAllBut(seat, Encode(own));

    /// <summary>A frame the table built itself, to <paramref name="seat"/> alone.</summary>
    public void Tell(int seat, JsonArray own) => Send(seat, Encode(own));

    /// <summary>A frame already encoded, to <paramref name="seat"/> alone: a public one — a round's snapshot for a seat that watches it.</summary>
    public void Tell(int seat, WireFrame frame) => Send(seat, frame);

    /// <summary>A snapshot already encoded, to <paramref name="seat"/>: it goes at once, and what follows it waits out <paramref name="quiet"/>.</summary>
    public void TellSnapshot(int seat, WireFrame frame, TimeSpan quiet) => SendSnapshot(seat, frame, quiet);

    /// <summary>The snapshot the table built itself for <paramref name="seat"/>: it goes at once, and what follows it waits out <paramref name="quiet"/>.</summary>
    public void TellSnapshot(int seat, JsonArray own, TimeSpan quiet) => SendSnapshot(seat, Encode(own), quiet);

    /// <summary>
    /// A game's snapshot of ONE seat, made ready to tell: turned into bytes NOW — a view that cannot be encoded fails
    /// here, before the table has changed anything for the join it answers — and kept with the seat the frame names.
    /// </summary>
    public static SeatView Prepare(SeatFrame view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new SeatView(view.Seat, Encode(view.ToWire()));
    }

    /// <summary>A game's snapshot of ONE seat, to that seat: the frame named its own recipient when it was prepared.</summary>
    public void TellSnapshot(SeatView view, TimeSpan quiet)
    {
        ArgumentNullException.ThrowIfNull(view);
        SendSnapshot(view.Seat, view.Frame, quiet);
    }

    /// <summary>
    /// The whole truth of the round — every dealt seat's own view — to the watch bound to <paramref name="seat"/>, and ONLY
    /// when that watch is a machine (<see cref="IMachineWatch"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). A socket's watch
    /// is never a machine, so a human seat is never given another seat's cards here: the hidden-card guarantee this file keeps
    /// holds for the truth as it does for every frame. Unlike a frame it is not counted against the watch falling behind —
    /// it is dropped, never fatal — because a machine behind on the truth simply plays the round with what it last saw.
    /// </summary>
    public void SeeTruth(int seat, ImmutableArray<SeatView> views, bool give)
    {
        if ((uint)seat < (uint)_lines.Length && _lines[seat] is { } line && line.Watch is IMachineWatch machine)
        {
            machine.SeeTruth(line.Binding, views, give);
        }
    }

    /// <summary>What everybody was just told of a round, to every bound watch that is a machine's (<see cref="IMachineWatch.SeeRound"/>).</summary>
    public void SeeRound(TableRoundSeen seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        foreach (var line in _lines)
        {
            if (line is { Watch: IMachineWatch machine })
            {
                machine.SeeRound(line.Binding, seen);
            }
        }
    }

    /// <summary>A seat whose watch refused a frame since this was last asked: it is unbound already.</summary>
    public bool TakeLost(out int seat) => _lost.TryDequeue(out seat);

    /// <summary>Whether <see cref="TakeLost"/> has a seat to give.</summary>
    public bool AnyLost => _lost.Count > 0;

    private void SendAllBut(int seat, WireFrame frame)
    {
        for (var other = 0; other < _lines.Length; other++)
        {
            if (other != seat)
            {
                Send(other, frame);
            }
        }
    }

    private void Send(int seat, WireFrame frame)
    {
        if ((uint)seat < (uint)_lines.Length && _lines[seat] is { } line && !line.Watch.Tell(line.Binding, frame))
        {
            Lose(seat);
        }
    }

    private void SendSnapshot(int seat, WireFrame frame, TimeSpan quiet)
    {
        if (_lines[seat] is { } line && !line.Watch.TellSnapshot(line.Binding, frame, quiet))
        {
            Lose(seat);
        }
    }

    private void Lose(int seat)
    {
        _lines[seat] = null;
        _lost.Enqueue(seat);
    }

    private static WireFrame Encode(JsonArray frame)
    {
        // A frame a builder made holds its type as it was written there — a long, or an int for a game that wrote "5".
        long type;
        if (frame.Count > 0 && frame[0] is JsonValue first && first.TryGetValue<int>(out var small))
        {
            type = small;
        }
        else if (frame.Count == 0 || !FrameValues.TryInteger(frame[0], out type))
        {
            throw new InvalidOperationException("A frame begins with its type.");
        }

        return new WireFrame(WireCodec.EncodeMessagePack(frame), WireCodec.EncodeJson(frame), type);
    }

    private sealed record Line(RoomBinding Binding, ISeatWatch Watch);

    internal enum Reach
    {
        Everybody,
        Only,
        AllBut,
        Undealt,
    }

    internal readonly record struct Told(Reach Reach, int Seat, WireFrame Frame);
}

/// <summary>A game's view of ONE seat, encoded and addressed to that seat: made by <see cref="TableAudience.Prepare(SeatFrame)"/> alone.</summary>
internal sealed class SeatView
{
    internal SeatView(int seat, WireFrame frame) => (Seat, Frame) = (seat, frame);

    internal int Seat { get; }

    internal WireFrame Frame { get; }
}

/// <summary>What a step of a round says, encoded and addressed: made by <see cref="TableAudience.Prepare(ImmutableArray{Narration}, ImmutableArray{DealtSeat})"/> alone.</summary>
internal sealed class Telling
{
    internal Telling(List<TableAudience.Told> items, ImmutableArray<int> dealt) => (Items, Dealt) = (items, dealt);

    internal List<TableAudience.Told> Items { get; }

    /// <summary>The places of the round's deal when it was prepared: whom a narration to the seats not dealt in leaves out.</summary>
    internal ImmutableArray<int> Dealt { get; }
}

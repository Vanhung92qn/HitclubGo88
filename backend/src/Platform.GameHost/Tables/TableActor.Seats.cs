using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// Seats, bindings, the owner, readiness, snapshots, leaving (docs/THIET-KE-P6.md §5.8 the actor's side, §5.10-5.12).
internal sealed partial class TableActor
{
    private IEnumerable<Seat> Seated() => _seats.Where(seat => seat is not null)!;

    private Seat? SeatOf(long playerId) => _seats.FirstOrDefault(seat => seat?.PlayerId == playerId);

    private bool IsBound(Seat seat) => _audience.Of(seat.Place) is not null;

    /// <summary>A person sits here — there or not: a seat that was not taken by a machine (<see cref="IMachineWatch"/>).</summary>
    private bool PersonSeated() => Seated().Any(seat => !seat.Machine);

    /// <summary>
    /// A join asks for a place: the lowest one neither taken nor reserved, kept for it until its deadline — a join's own
    /// time, or a booking's (cmd 315). Answered at once — a table never waits for the row the join goes on to write.
    /// Nobody sees a reservation, and it is never dealt in.
    /// </summary>
    private void OnReserve(Reserve ask)
    {
        if (!ask.Reply.TryClaim())
        {
            return;
        }

        if (_retiring || SeatOf(ask.ForPlayer) is not null || _reservations.Values.Any(held => held.PlayerId == ask.ForPlayer))
        {
            ask.Reply.Decline();
            return;
        }

        var place = Enumerable.Range(0, _seats.Length).FirstOrDefault(free => _seats[free] is null && _reservations.Values.All(held => held.Place != free), -1);
        if (place < 0)
        {
            ask.Reply.Decline();
            return;
        }

        var id = ++_lastReservation;
        _reservations[id] = new Reserved(place, ask.ForPlayer, _clock.Schedule(this, ask.Kept ?? _policy.Reservation));
        Answer(ask.Reply, new Reservation(id, place));
    }

    private void OnRelease(long reservationId) => _reservations.Remove(reservationId);

    /// <summary>
    /// The reservation's row is written: the seat is real from now. The newcomer gets its snapshot — the table opens on
    /// it — and everybody else is told who sat down. A reservation that ran out is declined: the join ends the row itself.
    /// </summary>
    private void OnConfirm(Confirm confirm)
    {
        if (!confirm.Reply.TryClaim())
        {
            return;
        }

        if (!_reservations.TryGetValue(confirm.ReservationId, out var held) || held.PlayerId != confirm.Session.PlayerId)
        {
            confirm.Reply.Decline();
            return;
        }

        _reservations.Remove(confirm.ReservationId);
        var seat = new Seat(held.Place, held.PlayerId, confirm.SeatRowId)
        {
            Machine = confirm.Watch is IMachineWatch machine && machine.PlayerId == held.PlayerId,
            DisplayName = confirm.Session.DisplayName,
            AvatarId = confirm.Session.AvatarId,
            LoginId = confirm.Session.LoginId,
            Shown = confirm.Balances,
        };
        _seats[held.Place] = seat;
        if (!seat.Machine)
        {
            PersonSat();
        }

        var binding = _audience.Bind(seat.Place, seat.PlayerId, confirm.Watch);
        if (_stage == Stage.Waiting)
        {
            EnsureOwner(fresh: seat);
        }

        _audience.TellOthers(seat.Place, TableFrames.SeatJoined(GameRow(seat)));
        TellSnapshot(seat, answersJoin: true);
        Answer(confirm.Reply, new RoomJoin.Joined(binding, _commands));
    }

    /// <summary>
    /// A player with a seat here comes back on a new socket: the newest socket wins the seat, the one it replaces is not
    /// told, and "ready" does not carry over — it belonged to the binding that sent it. No balance is checked: somebody who
    /// has just lost must still get back into their own round.
    /// </summary>
    private void OnRejoin(Rejoin rejoin)
    {
        if (!rejoin.Reply.TryClaim())
        {
            return;
        }

        // A seat its player LEFT in mid-round stays only for its round's money: nobody comes back to it. (Its page was
        // answered "left"; a stray login or tap of that page must not seat the player again — review FC-9.)
        if (SeatOf(rejoin.Session.PlayerId) is not { Leaving: false } seat)
        {
            rejoin.Reply.Decline();
            return;
        }

        // The one thing here that can fail is the GAME's view of its round — and it is built first, before anything is
        // changed: a join back that cannot be answered leaves the seat exactly as it was, bound to the socket that
        // worked (its watch not cancelled, its "ready" not taken back), and tells the new watch nothing (review FC-6).
        var view = seat.Dealt && _stage == Stage.Playing ? ViewOf(seat) : null;

        var binding = _audience.Bind(seat.Place, seat.PlayerId, rejoin.Watch);
        Unbound(seat);
        seat.LoginId = rejoin.Session.LoginId;
        seat.DisplayName = rejoin.Session.DisplayName;
        seat.AvatarId = rejoin.Session.AvatarId;
        if (_stage == Stage.Waiting)
        {
            EnsureOwner(fresh: seat);
        }

        TellSnapshot(seat, answersJoin: true, view);

        // A machine that comes back to its round sees the whole truth again, at once (part F): it resumes with every hand
        // in view, not blind until the next step.
        if (seat.Machine && seat.Dealt && _stage == Stage.Playing)
        {
            ShowTruthToMachines();
        }

        Answer(rejoin.Reply, new RoomJoin.Joined(binding, _commands));
    }

    /// <summary>A LeaveRoom (docs/THIET-KE-P6.md §5.12): who may leave, whose seat is touched, and what the socket reads.</summary>
    private void OnLeave(Leave leave)
    {
        if (!leave.Reply.TryClaim())
        {
            return;
        }

        if (SeatOf(leave.Session.PlayerId) is not { } seat)
        {
            leave.Reply.Answer(new LeaveAnswer(Left: true));
            return;
        }

        // Another socket of the player holds the seat (this one was replaced): its page goes back to the table list and
        // the seat is not touched. With no socket holding the seat, the request is the seat's own.
        if (_audience.Of(seat.Place) is { } holder && !ReferenceEquals(holder, leave.Binding))
        {
            leave.Reply.Answer(new LeaveAnswer(Left: true));
            return;
        }

        if (_stage is Stage.Waiting or Stage.Showing || !seat.Dealt)
        {
            RemoveSeat(seat, words: null);
            Answer(leave.Reply, new LeaveAnswer(Left: true));
        }
        else if (_round is { } round && round.MayLeave(seat.Place))
        {
            // The game lets a seat of the deal go. Its hold is still in the round: the place and its row stay until the
            // round has settled. For the player the seat is gone from this answer on.
            seat.Leaving = true;
            _audience.Cancel(seat.Place);
            Unbound(seat);
            Answer(leave.Reply, new LeaveAnswer(Left: true));
        }
        else
        {
            leave.Reply.Answer(new LeaveAnswer(Left: false));
        }
    }

    /// <summary>
    /// Answers an ask that changed who sits here — after what anybody may look at (<see cref="Glance"/>) says so: whoever
    /// got its answer never reads a table older than its own change.
    /// </summary>
    private void Answer<T>(TableAsk<T> ask, T answer)
    {
        Publish();
        ask.Answer(answer);
    }

    private void OnBalanceSeen(PlayerBalances balances)
    {
        if (SeatOf(balances.PlayerId) is { } seat && balances.IsNewerThan(seat.Shown))
        {
            seat.Shown = balances;
        }
    }

    /// <summary>
    /// The seat has no socket behind it any more: what belonged to its binding goes with it. A "ready" the table had
    /// been told of is taken back: no frame turns ONE seat's mark off (probe S1), so a waiting table is told afresh at
    /// the end of this turn (<see cref="UpkeepAsync"/>) — no screen shows "ready" for a seat nobody is behind.
    /// </summary>
    private void Unbound(Seat? seat)
    {
        if (seat is null)
        {
            return;
        }

        if (seat.Ready && seat.ReadyTold && _stage == Stage.Waiting)
        {
            // Whatever snapshot was told earlier in this turn still shows the mark: it does not count any more.
            _readyTakenBack = true;
            _toldSnapshot.Clear();
        }

        seat.Ready = false;
        seat.ReadyTold = false;
        seat.QuietUntil = 0;

        // From NOW nobody is behind the seat — unless this is the old binding of a seat a new socket has just taken:
        // then somebody is, and whatever the table had found of the old socket's silence is void.
        seat.AbsentSince = IsBound(seat) ? null : seat.AbsentSince ?? Now;
        seat.SilentSince = null;
    }

    /// <summary>
    /// A seat is given up, memory first: the place is free from this line, everybody left is told, and the row goes to the
    /// registry writer. Never for a seat that holds cards in a round that is running: every caller comes from a waiting
    /// table, a result phase, a hold that was refused (nothing dealt yet), or a seat that only watches.
    /// </summary>
    /// <param name="words">
    /// Null: the seat left on its own request and its socket is answered by the gateway. Otherwise the table takes the
    /// seat away, and the socket bound to it reads these words in ONE leave frame, sent after its binding is over — so the
    /// frame cannot reach a page that is no longer at the table (there it throws the player out to the main lobby, the
    /// words lost: probe S8-b). At the table the page leaves at once and reads the words on the table list for two seconds
    /// (probes S4, S8-a). A watch holds the frame back behind the quiet of a snapshot it has just told (S8-b2).
    /// </param>
    private void RemoveSeat(Seat seat, string? words)
    {
        if (words is null)
        {
            _audience.Cancel(seat.Place);
        }
        else
        {
            _audience.Seal(seat.Place, TableFrames.SeatTaken(words, _wire));
        }

        _seats[seat.Place] = null;
        if (_owner == seat.Place)
        {
            _owner = null;
        }

        // What anybody may read of the table says so NOW: a table that takes a seat away inside a deal goes on to wait
        // for its next hold, and until then nothing else would say the seat is gone (review FC-4).
        Publish();
        _registry.SeatEnded(seat.RowId);
        _audience.TellAll(TableFrames.SeatLeft(seat.PlayerId));
    }

    /// <summary>
    /// A waiting table's owner is a seat SOMEBODY IS BEHIND, whenever there is one (<see cref="IsAlive"/>; review FC2-2):
    /// when the owner left, has no socket, or its socket fell silent, the ownership passes to the next seat somebody is
    /// behind, by ascending place, going round. Only when nobody is behind any seat does a socket alone count: an owner
    /// that is merely bound keeps the table, and one that is not gives it to the next seat that is bound — so that
    /// whoever comes back first, or sits down next, finds a table that names an owner (and takes it over, being there).
    /// NEVER while a round is played or shown (the lead's ruling, 2026-10-10): the snapshot that must follow an owner's
    /// change wipes the hand of a seat that holds cards (docs/HOP-DONG-TIEN-LEN.md §4.3). The new owner is not "ready"
    /// where an owner starts (<see cref="GiveOwnership"/>).
    /// </summary>
    /// <remarks>
    /// Asked at the end of every turn of a waiting table, at a seat's arrival and at the end of a result phase — never by
    /// a clock: an owner that falls silent while nothing else happens at its table keeps it until the table's next turn.
    /// That, and an owner that is there and never starts, is the idle policy's (step P6.4b).
    /// </remarks>
    /// <param name="fresh">A seat that gets its own snapshot right after, as the answer to its join: it is not told here.</param>
    /// <returns>True when the ownership passed on and every seat with a socket was told, with a new snapshot.</returns>
    private bool EnsureOwner(Seat? fresh)
    {
        var owner = _owner is { } place ? _seats[place] : null;
        if (owner is not null && IsAlive(owner))
        {
            return false;
        }

        // Each seat is asked once: the next one somebody is behind, and — should there be none — the next one bound.
        var from = _owner ?? _lastOwner;
        Seat? next = null;
        Seat? bound = null;
        for (var step = 1; step <= _seats.Length && next is null; step++)
        {
            if (_seats[(from + step + _seats.Length) % _seats.Length] is not { } candidate || candidate == owner)
            {
                continue;
            }

            if (IsAlive(candidate))
            {
                next = candidate;
            }
            else if (IsBound(candidate))
            {
                bound ??= candidate;
            }
        }

        if (next is null && owner is not null && IsBound(owner))
        {
            // Nobody is behind any seat, and the owner has a socket at least: it keeps the table.
            return false;
        }

        next ??= bound;
        if (next is null)
        {
            // Nobody has a socket: a table whose owner LEFT still names one, for whoever comes back first to read.
            _owner ??= Seated().FirstOrDefault()?.Place;
            _lastOwner = _owner ?? _lastOwner;
            return false;
        }

        GiveOwnership(next, fresh);
        return true;
    }

    /// <summary>
    /// The table is <paramref name="next"/>'s from now, and everybody with a socket is told. Not "ready" where an owner
    /// starts; at a table that counts down the owner says "ready" as every seat does, and keeps the mark it has — a mark
    /// taken there could end a countdown that two seats still wait for.
    /// </summary>
    private void GiveOwnership(Seat next, Seat? fresh)
    {
        _owner = next.Place;
        _lastOwner = next.Place;
        if (_game.Rules.Start is StartPolicy.OwnerStarts)
        {
            next.Ready = false;
            next.ReadyTold = false;
        }

        _ownerIdleSince = null;
        TellOwnerChanged(next, fresh);
    }

    /// <summary>
    /// A waiting table told afresh: every seat with a socket that was not given a snapshot in this turn gets one, and
    /// "ready" once for each seat that still is.
    /// </summary>
    private void TellWaitingAfresh()
    {
        foreach (var seat in Seated().Where(seat => IsBound(seat) && !_toldSnapshot.Contains(seat.Place)).ToList())
        {
            TellSnapshot(seat, answersJoin: false);
        }
    }

    /// <summary>
    /// The owner changed: each seat reads 203, then a NEW snapshot, then "ready" once for every seat that is (probe S1,
    /// as the design expected for a seat still bound and for a seat bound anew). The client hides its own ready button
    /// at every 203 and draws it again only from a snapshot; a snapshot clears every ready mark; and an owner's start
    /// button is only looked at again when a "ready" of somebody else arrives — without the replay nobody shows as
    /// ready and the new owner's button asks a question instead of starting. (An OLD owner still seated keeps a stale
    /// start button over its ready button until the client is patched: it asks, and at worst sends a "ready" — the
    /// lead, C1 / C2. The server sends nothing extra for it.)
    /// </summary>
    private void TellOwnerChanged(Seat owner, Seat? fresh)
    {
        foreach (var seat in Seated().Where(seat => seat != fresh && IsBound(seat)).ToList())
        {
            _audience.Tell(seat.Place, TableFrames.OwnerChanged(owner.PlayerId));
            TellSnapshot(seat, answersJoin: false);
        }
    }

    /// <summary>
    /// The snapshot (202) of the table for ONE seat, by the table's phase (docs/THIET-KE-P6.md §5.11). A seat of the deal
    /// that comes back to its round gets the game's view of THAT seat; everybody else — a viewer above all — gets the
    /// table's plain snapshot, in which a game has no say and no card has a place.
    /// </summary>
    /// <param name="answersJoin">
    /// The snapshot answers a JoinRoom: what follows it for this binding waits out the quiet
    /// (<see cref="TablePolicy.SnapshotQuiet"/>), and a turn of the seat that begins meanwhile is that much longer.
    /// </param>
    /// <param name="view">The game's view of the seat, built by <see cref="ViewOf"/> before the join changed anything: for a seat that comes back to its round.</param>
    private void TellSnapshot(Seat seat, bool answersJoin, SeatView? view = null)
    {
        _toldSnapshot.Add(seat.Place);
        var quiet = answersJoin ? _policy.SnapshotQuiet : TimeSpan.Zero;
        if (answersJoin)
        {
            seat.QuietUntil = After(quiet);
        }

        if (_stage is Stage.Waiting or Stage.Showing)
        {
            // Never "resume" in a result phase: the client would wait in mid-game for a result that never comes.
            TellPlain(seat, TablePhase.Waiting, answersJoin, quiet);
            ReplayReady(seat);

            // A page of a table that counts down shows its ready button at an invitation and nowhere else, and a snapshot
            // takes the button away: a seat that is not ready is invited after every snapshot of a waiting table. (The
            // end of a result phase invites everybody.)
            if (_stage == Stage.Waiting && _game.Rules.Start is StartPolicy.ReadyThenCountdown && !seat.Ready)
            {
                InviteOnceBought(seat, buying: seat.Chips == 0);
            }
        }
        else if (seat.Dealt && _round is not null)
        {
            // A plain snapshot would wipe the hand the seat holds (docs/HOP-DONG-TIEN-LEN.md §4.3): a seat that holds
            // cards is told a snapshot only when it comes back to its round, and then the game's view of it.
            _audience.TellSnapshot(view ?? throw new InvalidOperationException("A seat that holds cards is told a snapshot only when it comes back to its round."), quiet);
        }
        else
        {
            TellWatching(seat, answersJoin, quiet);
        }
    }

    /// <summary>
    /// A seat that only WATCHES the round in progress: the round's own snapshot for a watcher where the game gives one
    /// (<see cref="IWatchedRound"/>) — every seat's card backs, what lies on the table, whose turn —, the table's plain one
    /// where it does not. A snapshot of the round that cannot be built is told as the plain one: the seat is taken already,
    /// and a watcher only misses the cards. Never in a result phase, nor while a round is dealt or settled: the plain one then.
    /// </summary>
    /// <param name="plainOtherwise">Without a snapshot of the round, the plain one — false where the seat was told it just now.</param>
    private void TellWatching(Seat seat, bool answersJoin, TimeSpan quiet, bool plainOtherwise = true)
    {
        if (_stage == Stage.Playing && _round is IWatchedRound watched)
        {
            WireFrame? frame = null;
            try
            {
                frame = watched.WatchOf(seat.PlayerId, Page(TablePhase.Playing), ClockLeft()) is { } watch ? TableAudience.Encode(watch) : null;
            }
            catch (Exception fault) when (fault is not OperationCanceledException)
            {
                Say(() => _metrics.Watch("not shown"), () => TableLog.WatchNotShown(_logger, TableId, _liveRound ?? 0, TableLog.Describe(fault)));
            }

            if (frame is not null)
            {
                _metrics.Watch("shown");
                if (answersJoin)
                {
                    _audience.TellSnapshot(seat.Place, frame, quiet);
                }
                else
                {
                    _audience.Tell(seat.Place, frame);
                }

                return;
            }
        }

        if (plainOtherwise)
        {
            TellPlain(seat, TablePhase.Playing, answersJoin, quiet);
        }
    }

    /// <summary>
    /// The game's view of ONE seat of its round, checked and encoded — and nothing else: no state of the table changes
    /// here. The view must name the seat it was asked for: a game that hands out another seat's is stopped before a byte
    /// of it is told.
    /// </summary>
    /// <param name="chat">Whether it carries the table's last chat lines: a page's does, the truth shown to the machines at every step does not.</param>
    private SeatView ViewOf(Seat seat, bool chat = true)
    {
        var round = _round ?? throw new InvalidOperationException("No round is played.");
        var view = round.ViewOf(seat.Place, chat ? Page(TablePhase.Playing) : Plain(TablePhase.Playing), ClockLeft());
        if (view is null || view.Seat != seat.Place)
        {
            throw new InvalidOperationException($"Asked for the view of seat {seat.Place}, the round gave the view of another.");
        }

        return TableAudience.Prepare(view);
    }

    private void TellPlain(Seat seat, TablePhase phase, bool answersJoin, TimeSpan quiet)
    {
        var snapshot = _game.Snapshot(Page(phase));
        if (answersJoin)
        {
            _audience.TellSnapshot(seat.Place, snapshot, quiet);
        }
        else
        {
            _audience.Tell(seat.Place, snapshot);
        }
    }

    /// <summary>
    /// The replay rule (docs/THIET-KE-P6.md §5.10): after every snapshot of a table that is not in play, the seat is told
    /// "ready" once for each seat that is. A seat bound anew has no flag of its own left to hear.
    /// </summary>
    private void ReplayReady(Seat to)
    {
        foreach (var ready in Seated().Where(seat => seat.Ready).ToList())
        {
            _audience.Tell(to.Place, TableFrames.Ready(ready.PlayerId));
        }
    }

    /// <summary>The table as a page is drawn from it: with what was last said at it, for a snapshot is the page's whole history of the talk.</summary>
    private TableSnapshot Page(TablePhase phase) => _chatKept.Count == 0 ? Plain(phase) : Plain(phase) with { Chat = [.. _chatKept] };

    private TableSnapshot Plain(TablePhase phase) => new(
        _stake,
        phase,
        _seats.Length,
        (long)_game.Rules.ResultDisplay.TotalMilliseconds,
        [.. Seated().Select(Row)],
        CountdownMilliseconds: phase == TablePhase.Waiting && _countdown is { } countdown ? TableFrames.Milliseconds(_time.GetElapsedTime(Now, countdown.DueAt)) : 0,
        Result: _stage == Stage.Showing && _shownResult is { } shown ? TableAudience.Public(shown) : null,
        ResultLeftMilliseconds: _stage == Stage.Showing && _shownResult is not null ? TableFrames.Milliseconds(_time.GetElapsedTime(Now, _showingUntil)) : 0,
        Wire: _wire);

    /// <summary>
    /// A seat as a snapshot draws it. Holding per round, the money under the name is what the player OWNS at this table:
    /// the main balance plus what the round in progress holds of it — so the number does not jump at the deal
    /// (docs/THIET-KE-P6.md §5.7). At a table of the table stack the game draws the chips (<see cref="TableSeat.Chips"/>)
    /// beside the main balance.
    /// </summary>
    private TableSeat Row(Seat seat) => new(
        seat.PlayerId,
        seat.Place,
        seat.DisplayName,
        _buyIn is null ? seat.Shown.Gold + (seat.Dealt && _liveRound is not null ? _hold : 0) : seat.Shown.Gold,
        seat.Place == _owner,
        _wire == TableWireKind.GenerationB ? Avatars.NameFor(seat.PlayerId, seat.AvatarId) : Avatars.UrlFor(seat.PlayerId),
        seat.Ready,
        Chips: _buyIn is null ? 0 : seat.Chips,
        Dealt: seat.Dealt);
}

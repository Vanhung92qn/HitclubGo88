namespace Platform.GameHost.Tables;

// The idle policy of a WAITING table (docs/THIET-KE-P6.md §5.10, "Chính sách vắng mặt và ngồi im"; the owner's answer 6;
// the lead's rulings of 2026-10-10): nobody who is not there keeps a table from playing.
internal sealed partial class TableActor
{
    // Since when the owner could start — somebody else is ready and there — and has not; and whose idleness that is.
    private long? _ownerIdleSince;
    private int _idleOwner = -1;

    // Since when ONE seat has sat here alone.
    private long? _aloneSince;

    // The table's next look at itself: the deadline the host's clock named, and when it is due. 0: none is armed.
    private long _policyDeadline;
    private long _policyDueAt;

    /// <summary>
    /// The idle policy, applied to the table AS IT STANDS NOW. Only a table that waits has one: in a round the machine
    /// plays for whoever is not there, nobody leaves a bill by going away, and the round's end judges
    /// (<see cref="EndShowingAsync"/>).
    /// </summary>
    /// <remarks>
    /// <para>ONE look at every seat — its socket, and its watch asked once — and then, by what was seen:</para>
    /// <list type="bullet">
    /// <item>NO SOCKET: the seat keeps its place <see cref="TablePolicy.AbsentSeatKept"/> from the moment its binding
    /// ended, for its player to come back; then it is removed. It reads nothing: it has no socket, and nothing writes
    /// it a notice (the lead's ruling: a known "no words").</item>
    /// <item>SILENT — bound, and no ping within <see cref="TablePolicy.AliveWithin"/> (a hidden tab): found so, it loses
    /// its ready mark at once (every page is told afresh: what the owner sees is what a start deals), and is removed
    /// <see cref="TablePolicy.SilentSeatKept"/> later, whoever else is at the table, with words of its own. To its own
    /// player the place is worth nothing — its page leaves by itself when the tab is shown again at a waiting table —
    /// and to everybody else it is a dead seat; a table of hidden tabs empties itself and closes.</item>
    /// <item>THERE, not the owner, and NOT READY for <see cref="TablePolicy.NotReadyKept"/>: removed, with its words.
    /// Somebody waits for it all that time — the owner: this runs after <see cref="EnsureOwner"/>, so at a table where
    /// anybody is there the owner is. Never the owner: an owner starts.</item>
    /// <item>THE OWNER that could start — somebody else is ready and there — and has not for
    /// <see cref="TablePolicy.OwnerIdle"/>, where an owner starts (<see cref="StartPolicy.OwnerStarts"/>; at a table that
    /// counts down the countdown deals, and the owner has nothing to be idle at): the table goes to the next seat
    /// somebody is behind. Not while the frame
    /// itself would refuse the start whoever pressed it (the game's switch closed as the host last read it, no round
    /// id left): that is not the owner's idleness, and passing the table round every fifteen seconds would tell
    /// everybody a new owner and a new snapshot for nothing. (An owner that is SILENT gives the table up at this very
    /// turn's <see cref="EnsureOwner"/>: the look that brings this turn is what finds it so.)</item>
    /// <item>ONE SEAT ALONE for <see cref="TablePolicy.AloneKept"/>: the table closes, with its words.</item>
    /// </list>
    /// <para>Where NO PERSON sits — machines alone (<see cref="IMachineWatch"/>; docs/THIET-KE-BOT-GAME-BAI.md §4.7) —
    /// nobody waits for anybody and no round can be dealt: the not-ready, the owner's and the alone rules count nothing
    /// there, and only a seat nobody is behind (no socket, silent) is taken away.</para>
    /// <para>The counts are measured from what the table SAW: a table learns that a page fell silent only by looking,
    /// and it looks at the end of every turn and on a tick of its own (<see cref="ArmPolicy"/>).</para>
    /// </remarks>
    /// <returns>True when the table changed: the caller looks at it again as it now stands.</returns>
    private async ValueTask<bool> ApplyPolicyAsync(CancellationToken stop)
    {
        var now = Now;
        var seats = Seated().ToList();
        var there = seats.Where(seat => IsBound(seat) && IsAlive(seat)).ToHashSet();
        var person = PersonSeated();
        var changed = false;
        foreach (var seat in seats)
        {
            if (!IsBound(seat))
            {
                seat.SilentSince = null;
                seat.NotReadySince = null;
                if (Since(seat.AbsentSince ??= now, now) >= _policy.AbsentSeatKept)
                {
                    _metrics.Policy("seat absent");
                    RemoveSeat(seat, words: null);
                    changed = true;
                }
            }
            else if (!there.Contains(seat))
            {
                seat.NotReadySince = null;
                if (seat.SilentSince is not { } silent)
                {
                    seat.SilentSince = now;
                    if (seat.Ready)
                    {
                        TakeReadyBack(seat);
                        changed = true;
                    }
                }
                else if (Since(silent, now) >= _policy.SilentSeatKept)
                {
                    _metrics.Policy("seat silent");
                    RemoveSeat(seat, TableWords.Inactive);
                    changed = true;
                }
            }
            else if (_buyIn is not null && ApplyShortRule(seat, now))
            {
                changed = true;
            }
            else
            {
                seat.SilentSince = null;
                if (seat.Place == _owner || seat.Ready || !person)
                {
                    seat.NotReadySince = null;
                }
                else if (seat.NotReadySince is not { } idle)
                {
                    seat.NotReadySince = now;
                }
                else if (Since(idle, now) >= _policy.NotReadyKept)
                {
                    _metrics.Policy("seat not ready");
                    RemoveSeat(seat, TableWords.NotReady);
                    changed = true;
                }
            }
        }

        if (changed)
        {
            return true;
        }

        if (person && _game.Rules.Start is StartPolicy.OwnerStarts && _owner is { } place && _seats[place] is { } owner && there.Contains(owner) && there.Any(seat => seat != owner && seat.Ready))
        {
            if (_ownerIdleSince is not { } idle || _idleOwner != place)
            {
                _ownerIdleSince = now;
                _idleOwner = place;
            }
            else if (Since(idle, now) >= _policy.OwnerIdle)
            {
                if (!_gameIsOpen(_game.GameId) || _roundIds.Left == 0)
                {
                    // Not the owner's idleness: counted anew, for when the frame serves again.
                    _ownerIdleSince = now;
                }
                else
                {
                    _metrics.Policy("owner idle");
                    GiveOwnership(NextThereAfter(place, there), fresh: null);
                    return true;
                }
            }
        }
        else
        {
            _ownerIdleSince = null;
        }

        if (person && seats.Count == 1 && _reservations.Count == 0)
        {
            if (_aloneSince is not { } alone)
            {
                _aloneSince = now;
            }
            else if (Since(alone, now) >= _policy.AloneKept)
            {
                _metrics.Policy("table alone");
                await CloseAsync(CloseCause.Alone, stop);
                return true;
            }
        }
        else
        {
            _aloneSince = null;
        }

        return false;
    }

    /// <summary>The next seat somebody is behind, by ascending place going round from <paramref name="place"/>: never that place itself.</summary>
    private Seat NextThereAfter(int place, HashSet<Seat> there)
    {
        for (var step = 1; step < _seats.Length; step++)
        {
            if (_seats[(place + step) % _seats.Length] is { } candidate && there.Contains(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The table is given to another seat only when one is there.");
    }

    private TimeSpan Since(long then, long now) => _time.GetElapsedTime(then, now);

    /// <summary>
    /// Arms the table's NEXT LOOK AT ITSELF: at the earliest moment something the policy counts comes due — and, as long
    /// as a socket is bound here, no later than a <see cref="TablePolicy.PolicyTick"/> from now: a page falls silent
    /// without a frame, a message or anything else that would give the table a turn. A table in a round, and a table
    /// that is closing, arms nothing: the turn that brings it back to waiting ends in this again.
    /// </summary>
    /// <remarks>
    /// A deadline of the host's clock is never cancelled: an earlier look armed before is left to come — it finds the
    /// table as it is then, which is all a look does — and a later one is simply joined by a nearer one.
    /// </remarks>
    private void ArmPolicy()
    {
        if (_stage != Stage.Waiting || _closing)
        {
            return;
        }

        var now = Now;
        long? nearest = null;
        var bound = false;
        foreach (var seat in Seated())
        {
            bound |= IsBound(seat);
            Sooner(seat.AbsentSince, _policy.AbsentSeatKept);
            Sooner(seat.SilentSince, _policy.SilentSeatKept);
            Sooner(seat.NotReadySince, _policy.NotReadyKept);
            Sooner(seat.ShortSince, _policy.ShortSeatKept);
        }

        Sooner(_ownerIdleSince, _policy.OwnerIdle);
        Sooner(_aloneSince, _policy.AloneKept);
        if (bound)
        {
            Sooner(now, _policy.PolicyTick);
        }

        if (nearest is not { } due || (_policyDueAt > now && _policyDueAt <= due))
        {
            return;
        }

        _policyDueAt = due;
        _policyDeadline = _clock.Schedule(this, Since(now, due));

        // What is due already was looked at in this very turn and left as it is (a seat that is not ready and has
        // nobody to wait for it): only a moment still to come is worth a look.
        void Sooner(long? since, TimeSpan kept)
        {
            if (since is { } then && then + TableClock.Stamps(_time, kept) is var at && at > now && (nearest is not { } so || at < so))
            {
                nearest = at;
            }
        }
    }
}

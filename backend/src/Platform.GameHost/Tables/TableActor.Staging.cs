namespace Platform.GameHost.Tables;

// A round staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E; the owner 2026-10-29: "khoảng 30% lần vào thấy bot
// đang chơi dở gần hết"). At a table no person sits at, the card bots' director may let the machines there be dealt ONE
// round — a permit, used once, gone after TablePolicy.StagePermit and gone the moment a person sits down. A machine of that
// round, near its end, may ask the table to hold the round's clock for a person: the clock then runs on, LONGER than the
// round asked — never shorter (ClockRequest.For) — at most TablePolicy.StagedHold. A person who sits down (a viewer of the
// round) gives the turn a full bar again, as the round asked for it, and the machines play the round out while the person
// watches. Until a person sits at the table again, no other round is dealt to machines alone there.
internal sealed partial class TableActor
{
    // Until when (the host's clock) the machines alone may be dealt one round; 0: no permit.
    private long _stageUntil;

    // Since a person last sat here, a round was dealt to machines alone: none other until a person sits.
    private bool _machinesDealt;

    // The round in progress (or shown) was dealt to machines alone; its clock is held for a person now; it was held once.
    private bool _staged;

    // The dealer drew the round in play as one the bots give to the people at the table (part F): they are told with the truth.
    private bool _giving;
    private bool _held;
    private bool _heldOnce;

    /// <summary>The machines alone may be dealt a round now: a permit runs, and no person sits here (there is nobody else to deal).</summary>
    private bool StagePermitted() => _stageUntil > 0 && Now < _stageUntil && !_machinesDealt && !PersonSeated();

    /// <summary>
    /// The director's permit for one round of machines alone: only at a waiting table that takes seats, where no person sits
    /// and none was dealt such a round since a person last sat, with machines enough for a round and a place left for a
    /// person. Answered true when granted.
    /// </summary>
    private void OnStage(StageRound ask)
    {
        if (!ask.Reply.TryClaim())
        {
            return;
        }

        var granted = _stage == Stage.Waiting
            && !_closing
            && !_retiring
            && !_machinesDealt
            && !PersonSeated()
            && Seated().Count(seat => seat.Machine) >= _game.Rules.MinimumPlayers
            && _seats.Count(seat => seat is null) > _reservations.Count
            && _gameIsOpen(_game.GameId);
        if (granted)
        {
            _stageUntil = After(_policy.StagePermit);
        }

        ask.Reply.Answer(granted);
    }

    /// <summary>
    /// A machine of a staged round asks for the round's clock to be held for a person: only a machine dealt in, its own
    /// seat, while no person sits here, the host does not retire, the game's switch is open as the host reads it, the
    /// round's clock runs, and it was not held before in this round. The clock then runs on for
    /// <see cref="TablePolicy.StagedHold"/> from now. Answered true when held.
    /// </summary>
    private void OnHold(HoldRound ask)
    {
        if (!ask.Reply.TryClaim())
        {
            return;
        }

        if (_stage != Stage.Playing || !_staged || _heldOnce || _retiring || _closing || PersonSeated() || !_gameIsOpen(_game.GameId)
            || (uint)ask.Place >= (uint)_seats.Length || _seats[ask.Place] is not { Machine: true, Dealt: true } seat
            || seat.PlayerId != ask.PlayerId || _roundClock is not { } clock)
        {
            ask.Reply.Answer(false);
            return;
        }

        _roundClock = clock with { Deadline = _clock.Schedule(this, _policy.StagedHold), DueAt = After(_policy.StagedHold) };
        _held = true;
        _heldOnce = true;
        ask.Reply.Answer(true);
    }

    /// <summary>
    /// The held clock runs again from now as the round asked for it — a full bar for the turn: still longer than the round
    /// asked, never shorter. A clock that is not held is left as it runs.
    /// </summary>
    private void LiftHold()
    {
        if (_held && _roundClock is { } clock)
        {
            _roundClock = clock with { Deadline = _clock.Schedule(this, clock.Asked), DueAt = After(clock.Asked) };
        }

        _held = false;
    }

    /// <summary>A person sat down: the permit goes, the machines may be dealt a round of their own again once nobody sits here but them, and a held round plays on.</summary>
    private void PersonSat()
    {
        _stageUntil = 0;
        _machinesDealt = false;
        LiftHold();
    }

    /// <summary>A round begins: whether it was dealt to machines alone — the permit's one round, spent — and nothing of it held yet.</summary>
    private void RoundStaged(bool machinesAlone)
    {
        _staged = machinesAlone;
        _held = false;
        _heldOnce = false;
        if (machinesAlone)
        {
            _machinesDealt = true;
            _stageUntil = 0;
        }
    }
}

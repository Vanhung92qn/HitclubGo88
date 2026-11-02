using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// The second way a round starts (StartPolicy.ReadyThenCountdown; the p6-framework pack): the client's family
// BaseBettingGame — Mậu Binh, Liêng. Read in the client (AlonePokerFullScreenGameView.ts is its base class, PK):
//   204          the ONE frame that shows a page its ready button; the owner's page and an "auto ready" one answer it with
//                cmd 5 by themselves; every page clears the round before (AloneBinhMessageManager.ts:136-141).
//   5            a mark, from every seat — the owner's too; its echo marks the seat on every page (PK:1718-1762).
//   {cmd, T}     the game's START_BETTING (607, 708): the page's countdown, and the owner's START button (PK:677-689).
//   698          the owner's START (PK:1943-1959).
//   202          the one frame that takes a countdown back (resetUI, PK:237-239); while one runs its rmT restarts it.
// A countdown is a WAITING table with a clock on it: every rule of a waiting table is still its rule.
internal sealed partial class TableActor
{
    // The countdown of a waiting table: the deadline the host's clock named, and when it is due. Null: none runs.
    private RunningCountdown? _countdown;

    /// <summary>The seats whose pages show them ready: what a countdown follows. The deal asks who is there.</summary>
    private int ReadyCount() => Seated().Count(seat => seat.Ready && Dealable(seat));

    /// <summary>A PERSON is among them: a countdown of machines alone would deal nobody (<see cref="IMachineWatch"/>).</summary>
    private bool PersonReady() => Seated().Any(seat => seat.Ready && Dealable(seat) && !seat.Machine);

    /// <summary>
    /// At a waiting table of a game that counts down, once <see cref="TableRules.MinimumPlayers"/> seats are ready — a
    /// person among them, or machines a director's permit lets be dealt a round staged for a person (part E) — and no
    /// countdown runs: one starts, and every page is told. Not while the frame itself would refuse the deal whoever waited
    /// for it — the game's switch closed as the host last read it, no round id left —, nor at a table that is closing or
    /// retiring: the turn that changes any of that ends here again.
    /// </summary>
    private void StartCountdown()
    {
        if (_game.Rules.Start is not StartPolicy.ReadyThenCountdown policy
            || _stage != Stage.Waiting
            || _closing
            || _retiring
            || _countdown is not null
            || ReadyCount() < _game.Rules.MinimumPlayers
            || !(PersonReady() || StagePermitted())
            || !_gameIsOpen(_game.GameId)
            || _roundIds.Left == 0)
        {
            return;
        }

        _countdown = new RunningCountdown(_clock.Schedule(this, policy.Countdown), After(policy.Countdown));
        _audience.TellAll(TableFrames.Countdown(policy.CountdownCommand, policy.Countdown));
    }

    /// <summary>
    /// The countdown is over without a deal — fewer seats are ready than a round needs, or a start dealt nothing. The pages
    /// still show it, and no frame takes a countdown back but a fresh snapshot: every page is told the table afresh at the
    /// end of this turn (<see cref="UpkeepAsync"/>), and whatever snapshot this turn told already does not count.
    /// </summary>
    private void EndCountdown()
    {
        _countdown = null;
        _countdownEnded = true;
        _toldSnapshot.Clear();
    }

    /// <summary>
    /// The countdown ran out: the ready seats somebody is behind are dealt (<see cref="DealAsync"/>, with no starter) —
    /// and a start that deals nothing tells every page the table afresh. When the host reads the game's switch closed,
    /// no hold is sent for a round the ledger would refuse: the seats that were ready read why. No player's input is
    /// behind this: a fault from here closes the table.
    /// </summary>
    private ValueTask CountdownRanOutAsync(CancellationToken stop)
    {
        EndCountdown();
        if (_stage != Stage.Waiting)
        {
            return ValueTask.CompletedTask;
        }

        if (!_gameIsOpen(_game.GameId))
        {
            TellTheReady(TableWords.GameClosed);
            return ValueTask.CompletedTask;
        }

        return DealAsync(starter: null, stop);
    }

    /// <summary>
    /// The owner's START at a table that counts down (698): the round is dealt now, to the owner and every ready seat
    /// somebody is behind; a countdown that runs is over. From any other seat, or at a game whose owner starts with its
    /// "ready", it is dropped and counted; in a result phase the owner reads "busy", as an owner that starts with its
    /// "ready" does.
    /// </summary>
    private ValueTask OnStartNowAsync(Seat seat, CancellationToken stop)
    {
        if (_game.Rules.Start is not StartPolicy.ReadyThenCountdown || seat.Place != _owner)
        {
            _metrics.Move("dropped: not the owner's start");
            return ValueTask.CompletedTask;
        }

        switch (_stage)
        {
            case Stage.Waiting:
                return DealAsync(seat, stop);
            case Stage.Showing:
                _audience.Tell(seat.Place, TableFrames.Error(TableWords.Busy));
                break;
            default:
                _metrics.Move("dropped: not waiting");
                break;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The invitation to say "ready" (204), at most once a turn to a seat. A Liêng page counts every one its player
    /// answers with nothing pressed as a round not played and leaves by itself at the fourth (TableFrames.ReadyInvite):
    /// a seat is invited once a round, and otherwise only when its page has no other way to show its ready button.
    /// </summary>
    private void Invite(Seat seat)
    {
        if (_invited.Add(seat.Place))
        {
            _audience.Tell(seat.Place, TableFrames.ReadyInvite());
        }
    }

    /// <summary>
    /// The invitation of a seat whose page may have its buy-in on the way waits for the chips. A page told a snapshot with no
    /// chips sends its buy-in by itself, and the invitation it reads before the answer has it send the same one again (BBG:1384
    /// → withdrawMoney, BBG:462, with withdrawMoneyJoinRoom still set): a player who chose 1,000 sat with 2,000, one who chose
    /// more than half of the most read a refusal (seen live 2026-10-31). The buy-in's answer pays the debt (OnBuyInAsync).
    /// </summary>
    private void InviteOnceBought(Seat seat, bool buying)
    {
        if (_buyIn is not null && buying)
        {
            seat.InviteOwed = true;
            return;
        }

        // Invited now, whatever was owed from a buy-in refused: the next buy-in owes nothing, a Liêng page counts invitations.
        seat.InviteOwed = false;
        Invite(seat);
    }

    /// <summary>Words for every seat that is ready, when a start that nobody pressed — a countdown's — deals nothing for a reason they should read.</summary>
    private void TellTheReady(string words)
    {
        foreach (var seat in Seated().Where(seat => seat.Ready).ToList())
        {
            _audience.Tell(seat.Place, TableFrames.Error(words));
        }
    }

    /// <summary>A countdown that runs: the deadline the host's clock named, and when it is due on the host's clock.</summary>
    private readonly record struct RunningCountdown(long Deadline, long DueAt);
}

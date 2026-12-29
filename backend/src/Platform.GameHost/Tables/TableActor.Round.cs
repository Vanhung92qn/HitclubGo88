using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// A round at the table: ready and start, the hold, the deal, the round through the game's seam, its clock, the settlement,
// the result phase (docs/THIET-KE-P6.md §5.2, §5.3, §5.6, §5.10).
internal sealed partial class TableActor
{
    /// <summary>The most a hold may be: what a frame can carry (<see cref="ITableGame.HoldFor"/>).</summary>
    private const long MostHold = (1L << 53) - 1;

    private ITableRound? _round;
    private RoundEnd? _end;
    private object? _memory;
    private RoundClock? _roundClock;
    private long _showingDeadline;

    // In a result phase: the frame that told the result, and when the phase ends (the host's clock) — what a seat that
    // comes back meanwhile is shown (TableSnapshot.Result).
    private TableFrame? _shownResult;
    private long _showingUntil;

    // The seats of the round this table last sent a hold for: the round in progress, or the one whose result is shown.
    // Empty while the table waits. It says which seats a round's words are ABOUT when the table closes.
    private ImmutableArray<DealtSeat> _deal = [];

    // What each seat of _deal brought to the round, in its order, once the hold is applied: the most it can lose.
    private ImmutableArray<long> _dealChips = [];

    // The round whose hold is known to be applied — or was sent and is in doubt — and that is neither settled nor voided,
    // as far as this table knows.
    private long? _liveRound;
    private long _hold;

    // The rake rate that round's hold recorded: the round's own, whatever the game's rules say later.
    private int _rate;

    // What was last said at the table, oldest first, by whoever sat here: a page that joins, or is drawn anew, is shown it (TableSnapshot.Chat).
    private readonly Queue<TableChatLine> _chatKept = new();

    // A hold, a settlement or a void of _liveRound was sent and its outcome is not known: nothing here may void that
    // round. The table closes on it and the resolver of rounds in doubt ends it (ITableSlots.SweepRoundsInDoubtAsync).
    private bool _inDoubt;

    /// <summary>
    /// A room command of a socket: from the seat's CURRENT binding or it is nothing. The frame's own (ready / start) is
    /// served here; a game's reaches the round only from a seat of its deal, while it is played — a viewer's, a
    /// newcomer's, an unbound socket's never reach a game's rules at all (docs/THIET-KE-P6.md §5.2, layer 1).
    /// </summary>
    private async ValueTask OnRoomCommandAsync(RoomCommandReceived received, CancellationToken stop)
    {
        if (_audience.SeatOf(received.Binding) is not { } place || _seats[place] is not { } seat)
        {
            _metrics.Move("dropped: not bound");
            return;
        }

        switch (received.Command)
        {
            case TableWire.Ready:
                await OnReadyAsync(seat, stop);
                return;
            case TableWire.StartNow:
                await OnStartNowAsync(seat, stop);
                return;
            case TableWire.Chat:
                OnChat(seat, received.Body);
                return;
            case TableWire.Report:
                OnReport(seat);
                return;
            case TableWire.BuyIn when _buyIn is not null:
                await OnBuyInAsync(seat, received.Body, stop);
                return;
            case TableCommands.BuyInAtJoin:
                await OnBuyInAtJoinAsync(seat, received.Body, stop);
                return;
            default:
                break;
        }

        if (!_game.RoomCommands.Contains(received.Command) || _stage != Stage.Playing || !seat.Dealt || _round is not { } round)
        {
            _metrics.Move("dropped: not in a round");
            return;
        }

        // Everything that can fail — the game's rules, the checks of its step, the encoding of its frames — happens before
        // anything is told or changed: a failure here is this command's (the caller counts it and says "busy").
        var step = round.Handle(place, received.Command, received.Body);
        switch (step)
        {
            case RoundStep.Refused refused:
                _metrics.Move("refused");
                _audience.Tell(place, TableFrames.Error(refused.Words));
                return;
            case RoundStep.Moved moved:
                var telling = Checked(moved);
                _metrics.Move("taken");
                Commit(moved, telling, mover: seat);
                break;
            default:
                return;
        }

        if (_stage == Stage.Settling)
        {
            await SettleAsync(stop);
        }
    }

    /// <summary>
    /// A chat line (102; docs/THIET-KE-P6.md §5.13): told to everybody bound at the table — the writer included, whose own
    /// box shows nothing until the line comes back, and a seat that only watches the round — in whatever phase the table
    /// is. The table keeps its last <see cref="TablePolicy.ChatKept"/> lines in memory for the pages drawn after them, and
    /// nowhere else; nothing of a round waits for a line or learns of it.
    /// </summary>
    /// <remarks>
    /// The line is told as ONE line the client's box can show, or not at all: the platform's rule for a chat line, which
    /// the host hands the frame (<see cref="TableServices.ChatLine"/>: a tab is a space; a line with nothing visible in
    /// it, with a line break or another control character, with marks piled on a letter or a control that turns the
    /// text around is dropped without a word) — after it is cut to what the client's own input box takes, never through
    /// the middle of a character. How many lines a player may write is the socket's budget, per player
    /// (<see cref="TableCommands.ChatBudget"/>).
    /// </remarks>
    private void OnChat(Seat seat, JsonObject body)
    {
        // A seat whose chat the admin closed (part B3, gate C3) — dealt or watching: told so, the table told nothing. An emoticon is a line.
        if (_chatRefusal(seat.PlayerId, _game.GameId) is { } muted)
        {
            _metrics.Chat("refused");
            _audience.Tell(seat.Place, TableFrames.Error(muted));
            return;
        }

        if (!FrameValues.TryText(body["mgs"], out var written) || _chatLine(Cut(written, _policy.ChatMostCharacters)) is not { } line)
        {
            _metrics.Chat("dropped");
            return;
        }

        _metrics.Chat("told");
        _audience.TellAll(TableFrames.Chat(seat.PlayerId, line, seat.DisplayName, _wire));
        _chatKept.Enqueue(new TableChatLine(seat.PlayerId, seat.DisplayName, line, _time.GetUtcNow()));
        while (_chatKept.Count > _policy.ChatKept)
        {
            _chatKept.Dequeue();
        }
    }

    /// <summary>The first <paramref name="most"/> characters of <paramref name="text"/>, a character above U+FFFF counting as one and never cut in two.</summary>
    private static string Cut(string text, int most)
    {
        var units = 0;
        var characters = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (++characters > most)
            {
                return text[..units];
            }

            units += rune.Utf16SequenceLength;
        }

        return text;
    }

    /// <summary>
    /// "Báo quây" (106; docs/THIET-KE-P6.md §5.13): the sender reads the neutral words AT ONCE, every time, and a row —
    /// the table, the round that is running if one is, who reported, who sat where — is handed to the registry writer:
    /// the table writes nothing itself and waits for nothing. One row a minute a player; a report inside that minute is
    /// answered all the same and not recorded.
    /// </summary>
    private void OnReport(Seat seat)
    {
        _audience.Tell(seat.Place, TableFrames.ReportAnswer(TableWords.Reported));
        if (seat.ReportedAt is { } last && _time.GetElapsedTime(last) < _policy.ReportEvery)
        {
            _metrics.Report("answered only");
            return;
        }

        seat.ReportedAt = Now;
        _metrics.Report("recorded");
        _registry.Reported(new TableReport(
            TableId,
            _stage == Stage.Playing ? _liveRound : null,
            seat.PlayerId,
            [.. Seated().Select(seated => new SeatKey(TableId, seated.Place, seated.PlayerId))]));
    }

    /// <summary>
    /// "Ready" — and, from the owner of a waiting table of a game whose owner starts (<see cref="StartPolicy.OwnerStarts"/>),
    /// "start": the client sends one command for both. At a table that counts down it is a mark from every seat, the
    /// owner's too, and the countdown follows the marks (<see cref="StartCountdown"/>). A seat's
    /// readiness belongs to the socket bound NOW (it is lost with the binding), so only a seat with somebody behind it is
    /// ever dealt in. It is told to the whole table, the sender included: its own echo is what makes a client count
    /// itself in for the next round. Said AGAIN by a seat every page already shows as ready, it changes nothing: its
    /// sender reads its echo, and nobody else is told anything (the gateway's review: seventy "ready" of one seat were
    /// seventy frames for every other seat, and an owner waiting out a quiet lost its socket to them; how many a
    /// player may send at all is the socket's budget).
    /// </summary>
    /// <remarks>
    /// "READY" IS TAKEN ONLY FROM A SEAT SOMEBODY IS BEHIND (<see cref="IsAlive"/>; review FC2-2). From any other it is
    /// dropped and counted — and NOT echoed: a hidden tab with "auto ready" on answers every snapshot with this command
    /// (probes S2, S11), and a mark taken from it would be a seat every page shows as ready and no start ever deals.
    /// Its own page keeps what it showed: the ready button of a page that pressed it goes only by its own echo
    /// (TienLenFullScreenGameView.ts:256-258, 632 — read in the client; no probe has recorded it), so it is still there
    /// to press. A page with "auto ready" on draws no button: it says "ready" again at its next snapshot (1476).
    /// </remarks>
    private ValueTask OnReadyAsync(Seat seat, CancellationToken stop)
    {
        var ownerStarts = _game.Rules.Start is StartPolicy.OwnerStarts;
        switch (_stage)
        {
            case Stage.Waiting when ownerStarts && seat.Place == _owner:
                return DealAsync(seat, stop);
            case Stage.Showing when ownerStarts && seat.Place == _owner:
                // No deal in a result phase: the clients are still showing the result (docs/THIET-KE-P6.md §5.10). The
                // owner's marks come when the phase ends.
                _audience.Tell(seat.Place, TableFrames.Error(TableWords.Busy));
                break;
            case Stage.Waiting:
            case Stage.Showing:
            case Stage.Playing when !seat.Dealt:
                if (!IsAlive(seat))
                {
                    _metrics.Move("dropped: not alive");
                    break;
                }

                if (_stage == Stage.Waiting)
                {
                    if (seat is { Ready: true, ReadyTold: true })
                    {
                        // A page with "auto ready" on says it at every snapshot of a waiting table; its own page takes
                        // the echo as any other (it hides its button at its own echo, and has none to hide).
                        _audience.Tell(seat.Place, TableFrames.Ready(seat.PlayerId));
                        break;
                    }

                    seat.Ready = true;
                    seat.ReadyTold = true;
                    _audience.TellAll(TableFrames.Ready(seat.PlayerId));
                    break;
                }

                // Said while a round is on, by a seat that watches it (its ready button shows all through the round:
                // probe S3; the lead, C6), or while the result is shown: kept for the next round. Its sender reads its
                // own echo now — its mark on, its button gone. Everybody else is told when the result phase ends: an
                // owner's start button is only looked at when a "ready" of somebody else ARRIVES, and one that arrives
                // while its page is still in the round would never be looked at again.
                if (!seat.Ready)
                {
                    seat.Ready = true;
                    seat.ReadyTold = false;
                }

                _audience.Tell(seat.Place, TableFrames.Ready(seat.PlayerId));
                break;
            default:
                _metrics.Move("dropped: not waiting");
                break;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Somebody is behind the seat NOW (docs/THIET-KE-P6.md §5.10; the lead's C5): a socket is bound to it, and that
    /// socket proved a live page within the policy — a ping, not any frame (a hidden tab pings never, and still answers a
    /// snapshot with "ready"). ONE rule, asked of the seat's watch wherever the table decides something for a seat that
    /// must be there: when its "ready" arrives, before each hold attempt, when a hold is known applied, and when the
    /// ownership is given. It is a value another thread writes: a decision asks it ONCE for a seat and stands on that
    /// answer (review FC2-4).
    /// </summary>
    private bool IsAlive(Seat seat) => _audience.SinceLastPing(seat.Place) <= _policy.AliveWithin;

    /// <summary>
    /// A seat that said "ready" and is found with nobody behind it loses its mark at once (review FC2-2): what the pages
    /// show as ready is what a start would deal. No frame turns ONE seat's mark off (probe S1), so a table that waits on
    /// is told afresh at the end of this turn, exactly as for a mark that went with its socket (<see cref="Unbound"/>).
    /// </summary>
    private void TakeReadyBack(Seat seat)
    {
        if (seat.ReadyTold)
        {
            _readyTakenBack = true;
            _toldSnapshot.Clear();
        }

        seat.Ready = false;
        seat.ReadyTold = false;
    }

    /// <summary>
    /// A start, and the deal (docs/THIET-KE-P6.md §5.6, §5.10): the HOLD first — one ledger transaction for every seat
    /// dealt in, awaited inside this turn — and a card only after its COMMIT. A refusal debits nobody: the seats it names
    /// are stood up with their words and the rest are held again under a NEW round id; a hold whose outcome is not known
    /// is sent again, unchanged, until it is. Who is dealt is asked before EACH attempt — the starter and every ready
    /// seat that somebody is behind, each asked once — and once more when the hold is known applied: a seat that lost
    /// its socket or fell silent meanwhile means the round is voided before any card. A ready seat found with nobody
    /// behind it, at either moment, loses its mark there and then (<see cref="TakeReadyBack"/>).
    /// </summary>
    /// <param name="starter">
    /// The owner that pressed its start — dealt in, ready or not, and the one told why a start that deals nothing did
    /// not. Null when a countdown ran out (<see cref="CountdownRanOutAsync"/>): only the ready seats are dealt, and a
    /// start that deals nothing tells nobody — every page is told the table afresh — but a game closed meanwhile, which
    /// the seats that were ready read.
    /// </param>
    private async ValueTask DealAsync(Seat? starter, CancellationToken stop)
    {
        // A start: whatever becomes of it, the owner's fifteen seconds of idleness begin anew after it. A countdown that
        // runs is over once the round begins, or once this start deals nothing (BackToWaiting).
        _ownerIdleSince = null;
        _stage = Stage.Dealing;
        Publish();
        var sent = false;
        long roundId = 0;
        try
        {
            while (true)
            {
                if (starter is not null && _seats[starter.Place] != starter)
                {
                    // The owner itself was stood up by a refusal: it read its leave frame; there is nobody to tell.
                    BackToWaiting();
                    return;
                }

                // An owner nobody is behind deals nothing — however its "start" arrived (a hidden page sends none as the
                // owner; one sent before the page knew the table was its own may still be on its way). Asked ONCE a
                // lap: the owner that passes here is in this lap's hold, whatever its watch says a moment later.
                if (starter is not null && !IsAlive(starter))
                {
                    RefuseStart(starter, TableWords.Busy);
                    return;
                }

                // A seat that is not ready holds nothing back: it watches the round (probe S3). Neither does a ready
                // seat nobody is behind: it is not dealt in, and its mark goes — every page then shows what is dealt.
                // At a table of the table stack a seat short of chips is not dealt in either (K2): it keeps its mark, and
                // its place for the rule of a short seat.
                var dealing = new List<Seat>(_seats.Length);
                foreach (var seat in Seated().ToList())
                {
                    if (seat != starter && !seat.Ready)
                    {
                        continue;
                    }

                    if (seat != starter && !IsAlive(seat))
                    {
                        TakeReadyBack(seat);
                    }
                    else if (Dealable(seat))
                    {
                        dealing.Add(seat);
                    }
                }

                // Machines alone are never dealt a round (docs/THIET-KE-BOT-GAME-BAI.md §4.7): a round deals a person in,
                // or it is not dealt — however the start, or the marks a countdown ran on, came about. The one exception is
                // the round a director's permit lets them be dealt, staged for a person (part E: TableActor.Staging.cs).
                if (dealing.Count < _game.Rules.MinimumPlayers || (dealing.TrueForAll(seat => seat.Machine) && !StagePermitted()))
                {
                    RefuseStart(starter, TableWords.NobodyReady);
                    return;
                }

                if (!_roundIds.TryTake(out roundId))
                {
                    RefuseStart(starter, TableWords.Busy);
                    return;
                }

                ImmutableArray<DealtSeat> deal = [.. dealing.Select(seat => new DealtSeat(seat.Place, seat.PlayerId))];
                var request = new DealRequest(deal, _stake, _memory);

                // Holding per round, what each seat of the deal may lose at most; at a table of the table stack, the least
                // chips a seat must bring — what each seat of the round may have to put in first (a stake; Poker's big blind
                // two). Its chips are what it holds.
                var hold = _buyIn is { } buyIn ? buyIn.LeastDealt(_stake) : _game.HoldFor(_stake, deal.Length);
                if (hold < _stake || hold <= 0 || hold > MostHold)
                {
                    throw new InvalidOperationException($"Game {_game.GameId} holds {hold} at stake {_stake}: a hold covers the stake at least, and fits a frame.");
                }

                var rules = _game.Rules;
                var holding = new HoldRequest(
                    _host, roundId, TableId, _game.GameId, _stake, hold, rules.RakeBasisPoints, rules.RulesVersion, _game.ParametersOf(request),
                    [.. dealing.Select(seat => new HeldSeat(seat.Place, seat.PlayerId, seat.LoginId))],
                    _buyIn is null ? CardMoneyModel.HoldPerRound : CardMoneyModel.TableStack);

                var began = Now;
                _deal = deal;
                _dealChips = [];
                sent = true;
                var (outcome, attempts) = await UntilKnownAsync("hold", roundId, () => _money.HoldAsync(holding, stop), stop);

                // What the outcome means becomes STATE in the very next statements, before anything that can throw (a
                // meter's listener among them): a known outcome is never forgotten for a fault that came after it.
                switch (outcome)
                {
                    case MoneyOutcome<HeldRound, HoldRefusal>.Applied { Replayed: true } replayed when attempts == 1:
                        // "An EARLIER attempt applied this key" — and this was the first attempt: the id was used before
                        // (a sequence set back by a restore). Whatever is held under it is not this deal's: no card.
                        _liveRound = roundId;
                        _inDoubt = true;
                        sent = false;
                        SayMoneyFault(roundId, "hold", "replayed on its first attempt", $"ledger transaction {replayed.TransactionId}");
                        await CloseAsync(CloseCause.Fault, stop);
                        return;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Applied applied:
                        _liveRound = roundId;
                        _hold = hold;
                        _rate = holding.RakeBasisPoints;
                        sent = false;

                        // What each seat brings to the round, as the hold's own transaction read or wrote it: the hold,
                        // or — the table stack — its chips at the deal, read under the lock of its stack.
                        _dealChips = [.. deal.Select(dealt => _buyIn is null ? hold : ChipsOf(applied.Value, dealt.Seat))];
                        request = request with { Chips = _dealChips };
                        _metrics.Held(_time.GetElapsedTime(began));
                        var gone = dealing.Where(seat => !IsAlive(seat)).ToList();
                        if (gone.Count > 0)
                        {
                            foreach (var seat in gone.Where(seat => seat != starter))
                            {
                                TakeReadyBack(seat);
                            }

                            await VoidUndealtAsync(starter, stop);
                            return;
                        }

                        await BeginRoundAsync(request, dealing, applied.Value, stop);
                        return;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Refused { Why: HoldRefusal.GameClosed }:
                        sent = false;
                        _metrics.HoldRefused("game closed");
                        RefuseStart(starter, TableWords.GameClosed);
                        if (starter is null)
                        {
                            TellTheReady(TableWords.GameClosed);
                        }

                        return;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Refused { Why: HoldRefusal.TableNotOpen }:
                        sent = false;
                        _metrics.HoldRefused("table not open");
                        RefuseStart(starter, TableWords.Busy);
                        return;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Refused { Why: HoldRefusal.Seats refusal }:
                        sent = false;
                        _deal = [];
                        _dealChips = [];
                        if (!await StandUpAsync(refusal, stop))
                        {
                            return;
                        }

                        continue;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Invalid invalid:
                        // Nothing was written and nobody was debited: no round exists, and none is voided.
                        sent = false;
                        _deal = [];
                        _dealChips = [];
                        SayMoneyFault(roundId, "hold", "invalid", invalid.Detail);
                        await CloseAsync(CloseCause.Fault, stop);
                        return;
                    case MoneyOutcome<HeldRound, HoldRefusal>.Conflict conflict:
                        // Money moved under this round's key for something else: nobody here knows what is held.
                        _liveRound = roundId;
                        _inDoubt = true;
                        sent = false;
                        SayMoneyFault(roundId, "hold", "conflict", $"ledger transaction {conflict.AppliedTransactionId}");
                        await CloseAsync(CloseCause.Fault, stop);
                        return;
                    default:
                        throw new InvalidOperationException($"A hold answered {outcome.GetType().Name}.");
                }
            }
        }
        catch (Exception fault) when (!Ended(fault, stop) && _stage == Stage.Dealing)
        {
            if (_liveRound is not null)
            {
                // The hold is known — applied, or in doubt — and that is state already: the table closes by it (an
                // applied hold with no card dealt is voided; a round in doubt is not).
                await FaultAsync("the deal", fault, stop);
            }
            else if (sent)
            {
                // The hold was sent and nobody knows what became of it: no void may follow (CLAUDE.md rule 10).
                _liveRound = roundId;
                _inDoubt = true;
                await FaultAsync("the hold", fault, stop);
            }
            else
            {
                // Nothing of this attempt reached the ledger: the owner's start failed, the table waits as before.
                BackToWaiting();
                throw;
            }
        }
    }

    /// <summary>
    /// The table waits again: no round is in progress and none is being dealt. A countdown the pages show is over: a
    /// start that deals nothing now could deal nothing at its end either. They are told the table afresh at the end of
    /// this turn, and a new countdown starts there if enough seats are still ready.
    /// </summary>
    private void BackToWaiting()
    {
        _stage = Stage.Waiting;
        _deal = [];
        _dealChips = [];
        if (_countdown is not null)
        {
            EndCountdown();
        }
    }

    /// <summary>
    /// A start that deals nothing and leaves the table waiting: the owner reads why — and then the ready marks again. Its
    /// page HID its start button on the click, and looks at it again at only three moments, one of which is a "ready" of
    /// somebody else ARRIVING (TienLenFullScreenGameView.ts:244-255, 631; probe S11): without the replay the owner has no
    /// button, the ready seats have none either, and a table whose start was refused once could never start
    /// (docs/THIET-KE-P6.md §5.10; review FC-1). A countdown's start that deals nothing has nobody to tell.
    /// </summary>
    private void RefuseStart(Seat? starter, string words)
    {
        BackToWaiting();
        if (starter is not null && _seats[starter.Place] == starter)
        {
            _audience.Tell(starter.Place, TableFrames.Error(words));
            ReplayReady(starter);
        }
    }

    /// <summary>
    /// The hold is applied — and a seat of it has nobody behind it any more (it lost its socket or fell silent while
    /// the hold was in flight: as long as a database outage lasts; its watch says so — nothing the seat SENT meanwhile
    /// has been handled yet, a LeaveRoom included). No card was dealt and none will be: the round
    /// is VOIDED BEFORE ANY CARD (<see cref="VoidReason.NotDealt"/>), every hold goes back, and the table waits again —
    /// but only for a void that is APPLIED. Any other outcome of that void closes the table, by the rungs it went down.
    /// </summary>
    private async ValueTask VoidUndealtAsync(Seat? starter, CancellationToken stop)
    {
        var roundId = _liveRound ?? throw new InvalidOperationException("No round is held.");
        var fate = await VoidAsync(roundId, VoidReason.NotDealt, stop);
        if (fate == RoundFate.Voided)
        {
            _liveRound = null;
            RefuseStart(starter, TableWords.Busy);
            return;
        }

        await CloseAsync(CloseCause.Fault, stop, fate);
    }

    /// <summary>
    /// A hold refused for one seat or more. What the table shows of EVERY seat is refreshed from what the refusal's lock
    /// read (CLAUDE.md rule 12: the error path refreshes too), then each seat it names leaves with its words. False when
    /// the table closed over it: a seat of memory without its row, or a refusal that takes no seat out of the deal, is a
    /// fault of the table.
    /// </summary>
    private async ValueTask<bool> StandUpAsync(HoldRefusal.Seats refusal, CancellationToken stop)
    {
        Refresh(refusal.Funds, posted: false);
        if (refusal.Refused.Any(refused => refused.Fault == SeatHoldFault.NoOpenSeat))
        {
            Say(() => _metrics.HoldRefused("no open seat"));
            SayMoneyFault(0, "hold", "refused", "a seat of memory has no open row in the registry");
            await CloseAsync(CloseCause.Fault, stop);
            return false;
        }

        var stoodUp = 0;
        foreach (var refused in refusal.Refused)
        {
            if (_seats[refused.Seat] is not { } seat)
            {
                continue;
            }

            if (refused.Fault == SeatHoldFault.CannotCover && _buyIn is not null)
            {
                // Fewer chips than the least dealt under the lock (the table's own number was older): the seat stays, NOT dealt
                // in — the rule of a short seat decides when it leaves (K3). Its funds, refreshed above, say so; funds that
                // would deal it again are no progress, and counted as none.
                _metrics.HoldRefused("short of chips");
                if (!Dealable(seat))
                {
                    stoodUp++;
                }

                continue;
            }

            stoodUp++;
            switch (refused.Fault)
            {
                case SeatHoldFault.CannotCover:
                    _metrics.HoldRefused("cannot cover");
                    RemoveSeat(seat, TableWords.CannotCoverNextRound);
                    break;
                case SeatHoldFault.StrandedStack:
                    _metrics.HoldRefused("stranded");
                    TableLog.StrandedStack(_logger, TableId, seat.PlayerId, seat.Place);
                    RemoveSeat(seat, TableWords.StrandedStack);
                    break;
                case SeatHoldFault.GameBanned:
                    // The admin banned the player from the game (part B2 §4.3): dealt no round from now; the host's words if it read
                    // the ban already (its time), else — not read yet, or not read lately — the words for good.
                    _metrics.HoldRefused("game banned");
                    RemoveSeat(seat, _gameRefusal(seat.PlayerId, _game.GameId) is { } words && words != Platform.Core.Identity.IdentityMessages.Busy
                        ? words
                        : Platform.Core.Identity.IdentityMessages.GameBanned);
                    break;
                default:
                    _metrics.HoldRefused("login not live");
                    RemoveSeat(seat, TableWords.Busy);
                    break;
            }
        }

        if (stoodUp == 0)
        {
            // "Refused for some seats" that takes no seat out: the next attempt would be refused the same, and the one
            // after — a loop that spends a round id each lap, at the database's speed.
            Say(() => _metrics.HoldRefused("no seat named"));
            SayMoneyFault(0, "hold", "refused", "for some seats, and it names no seat of this table");
            await CloseAsync(CloseCause.Fault, stop);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The hold has committed: the round exists. Cards are dealt only now, every seat of the deal is told its own first
    /// frames, and every other seat — it only watches — gets the plain snapshot that says "a round is on". A fault from
    /// here has no player's input behind it and a live round under it: the table closes and the round is voided.
    /// </summary>
    private async ValueTask BeginRoundAsync(DealRequest request, List<Seat> dealing, HeldRound held, CancellationToken stop)
    {
        try
        {
            // A countdown that ran is over: the deal stops it on every page (AlonePokerFullScreenGameView.ts:1016).
            _countdown = null;
            _end = null;
            _ownerIdleSince = null;
            _aloneSince = null;
            RoundStaged(dealing.TrueForAll(seat => seat.Machine));
            foreach (var seat in Seated())
            {
                seat.Ready = false;
                seat.ReadyTold = false;
                seat.SilentSince = null;
                seat.NotReadySince = null;
                seat.Dealt = dealing.Contains(seat);
                seat.OwnMoves = 0;
                seat.MachineMoves = 0;
                seat.Leaving = false;
                seat.Settled = null;
            }

            Refresh(held.Seats, posted: _buyIn is null);
            var round = _dealer.Deal(_game, TableId, _liveRound ?? 0, request, _random, out _giving) ?? throw new InvalidOperationException("A game dealt no round.");

            // A round whose frames show its seats' balances (IShownBalancesRound) is given them here, on every round the table
            // deals — steered or not —, from the very rows the table's snapshots draw, the hold above committed and refreshed:
            // never from the ledger while the round plays.
            if (round is IShownBalancesRound shown)
            {
                round = shown.WithShownBalances(ShownBalances(request, dealing));
            }

            if (round.Begin() is not RoundStep.Moved begun)
            {
                throw new InvalidOperationException("A round did not begin.");
            }

            var telling = Checked(begun);
            _stage = Stage.Playing;

            // A round that speaks to the seats it did not deal speaks to them itself (Mậu Binh's 600 and Liêng's 700 with
            // no card: a Liêng page that reads a snapshot of a round on, with chips and no seat in it, BUYS IN again by
            // itself — AloneLiengMessageManager.ts:121, probe L7).
            var undealtSpoken = begun.Tell.Any(told => told is Narration.Undealt);
            if (!undealtSpoken)
            {
                TellViewers(TablePhase.Playing);
            }

            Commit(begun, telling, mover: null);
            _audience.SeeRound(new TableRoundSeen(_liveRound ?? 0, ShownFor: null, [.. _deal.Select(dealt => new TableSeatSeen(dealt.PlayerId, Net: 0))]));

            // A round that shows itself to a seat that watches (IWatchedRound): the seats it did not deal read it once the
            // deal is told — every seat's backs, the first turn —, after the plain snapshot that made their pages watch.
            if (!undealtSpoken && _stage == Stage.Playing && _round is IWatchedRound)
            {
                foreach (var seat in Seated().Where(seat => !seat.Dealt && IsBound(seat)).ToList())
                {
                    TellWatching(seat, answersJoin: false, TimeSpan.Zero, plainOtherwise: false);
                }
            }
        }
        catch (Exception fault) when (!Ended(fault, stop))
        {
            await FaultAsync("the deal", fault, stop);
            return;
        }

        if (_stage == Stage.Settling)
        {
            await SettleAsync(stop);
        }
    }

    /// <summary>
    /// The balance each seat of <paramref name="request"/> shows in the table's snapshot (<see cref="Row"/>), in the request's
    /// order: what a round of <see cref="IShownBalancesRound"/> tells as that seat's number.
    /// </summary>
    private ImmutableArray<long> ShownBalances(DealRequest request, List<Seat> dealing) =>
    [
        .. request.Seats.Select(dealt => Row(dealing.Single(seat => seat.Place == dealt.Seat && seat.PlayerId == dealt.PlayerId)).Balance),
    ];

    /// <summary>
    /// Every seat that is not of the deal and has a socket gets the table's plain snapshot (probe S3): "a round is on"
    /// when a round begins — without it the client stays "waiting", takes the result for an instant win and shows no
    /// amount at any seat — and "waiting" again, with the ready marks, when the result phase ends: what a viewer's seats
    /// show of money only changes at that snapshot, and after an instant win a viewer was shown nothing at all.
    /// </summary>
    private void TellViewers(TablePhase phase)
    {
        foreach (var seat in Seated().Where(seat => !seat.Dealt && IsBound(seat)).ToList())
        {
            _audience.Tell(seat.Place, _game.Snapshot(Page(phase)));
            if (phase == TablePhase.Waiting)
            {
                ReplayReady(seat);
            }
        }
    }

    /// <summary>
    /// What a step may be, checked, and its frames encoded — all of it BEFORE anything is told or changed. Throws for a
    /// step no game may return: the caller decides whose failure that is.
    /// </summary>
    private Telling Checked(RoundStep.Moved step)
    {
        if (step.Next is null || step.Tell.IsDefault || step.Clock is null)
        {
            throw new InvalidOperationException("A step without its round, its narration or its clock.");
        }

        if (step.Clock is ClockRequest.For clock && (clock.After <= TimeSpan.Zero || (clock.Seat is { } timed && !IsOfDeal(timed))))
        {
            throw new InvalidOperationException("A clock of no time, or for a seat that is not of the deal.");
        }

        // A round that goes on needs a clock: one that has none and is not over is a round nothing ever ends — the seat to
        // act may have nobody behind it, the others may not leave, and the table could never leave "playing" by itself.
        if (step.Finished is null && (step.Clock is ClockRequest.None || (step.Clock is ClockRequest.Keep && _roundClock is null)))
        {
            throw new InvalidOperationException("A round that goes on with no clock: nothing would ever end it.");
        }

        if (step.MachineMoveFor is { } moved && !IsOfDeal(moved))
        {
            throw new InvalidOperationException("A machine's move for a seat that is not of the deal.");
        }

        if (!step.MachineMovesAlsoFor.IsDefault
            && (step.MachineMovesAlsoFor.Any(other => !IsOfDeal(other) || other == step.MachineMoveFor)
                || step.MachineMovesAlsoFor.Distinct().Count() != step.MachineMovesAlsoFor.Length))
        {
            throw new InvalidOperationException("The machine's moves for a seat that is not of the deal, or for one seat twice.");
        }

        if (step.Finished is { } end)
        {
            CheckEnd(end);
        }

        return TableAudience.Prepare(step.Tell, _deal);
    }

    /// <summary>
    /// A round's end as the settlement will take it, checked here first: every seat of the deal once, no seat losing
    /// more than its hold, the nets and the rake summing to what the house pays into the round — nothing but where its game
    /// lets the house pay, and within that — and the house taking no more of the rake's base than the round's own rate. The
    /// store's brake and the table's constraints check the same again; here a wrong end stops before any of it is sent.
    /// </summary>
    /// <remarks>
    /// THE RAKE'S BASE is the game's to SAY (<see cref="RoundEnd.Collected"/>), and nothing here works it out from the
    /// nets: they cannot say it. A seat's net is of either sign whoever the seat is — a seat that went out first and was
    /// chopped ends below zero — and what the seats below zero lost is not what the rake was taken from. What can be
    /// checked is checked: the base is within what the OTHER seats hold, and the rake within its rate of the base.
    /// </remarks>
    private void CheckEnd(RoundEnd end)
    {
        if (end.Seats.IsDefault || end.Record is null || end.Result is null || end.ResultPhase <= TimeSpan.Zero
            || !end.Seats.Select(seat => seat.Seat).Order().SequenceEqual(_deal.Select(dealt => dealt.Seat)))
        {
            throw new InvalidOperationException("A round's end does not name every seat of its deal once, or lacks its record, its result or its time.");
        }

        long sum = 0;
        long rake = 0;
        foreach (var seat in end.Seats)
        {
            if (seat.Net < -ChipsOf(seat.Seat) || seat.RakePaid < 0)
            {
                throw new InvalidOperationException("A round's end takes more than a seat brought to it, or a rake below zero.");
            }

            sum = checked(sum + seat.Net);
            rake = checked(rake + seat.RakePaid);
        }

        // What the house pays into the round (Cào Rùa's bonus) is within its game's bound, and only a round held per round has
        // any: a table stack's round is between its seats alone (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.1, I2-I3).
        var housePays = _buyIn is null ? (Int128)_game.Rules.HouseBonusStakes * _stake : 0;
        if (end.HousePaid < 0 || end.HousePaid > housePays)
        {
            throw new InvalidOperationException("A round's end has the house pay below zero, or above what its game lets the house pay a round.");
        }

        if (end.Rake != rake || checked(sum + rake) != end.HousePaid)
        {
            throw new InvalidOperationException("A round's end does not balance: its nets and its rake must sum to what the house pays into it.");
        }

        // The base is within what the OTHER seats brought: Σ of the deal − the least of it ((seats − 1) × hold, holding per round).
        var others = _dealChips.Aggregate(Int128.Zero, (all, chips) => all + chips) - _dealChips.Min();
        if (end.Collected < 0 || end.Collected > others || rake > (long)((Int128)end.Collected * _rate / 10_000))
        {
            throw new InvalidOperationException("A round's end takes a rake above the round's rate of its base, or names a base the other seats cannot have paid.");
        }
    }

    private bool IsOfDeal(int place) => _deal.Any(dealt => dealt.Seat == place);

    /// <summary>What a seat of the deal brought to the round: the most it can lose.</summary>
    private long ChipsOf(int place) =>
        _dealChips.Length == _deal.Length && _deal.Select((dealt, at) => (dealt, at)).SingleOrDefault(found => found.dealt.Seat == place) is { dealt.PlayerId: > 0 } seat
            ? _dealChips[seat.at]
            : throw new InvalidOperationException($"Seat {place} is not of the deal, or the deal's chips are not known.");

    /// <summary>A seat's chips at the deal, as the hold's transaction read them under its lock.</summary>
    private static long ChipsOf(HeldRound held, int place) =>
        held.Seats.SingleOrDefault(funds => funds.Seat == place) is { PlayerId: > 0 } funds
            ? funds.Chips
            : throw new InvalidOperationException($"The deal's answer has no row for seat {place}.");

    /// <summary>The seats the machine played for in a step: <see cref="RoundStep.Moved.MachineMoveFor"/> and the others with it.</summary>
    private static IEnumerable<int> MachineSeats(RoundStep.Moved step) =>
        (step.MachineMoveFor is { } first ? [first] : Enumerable.Empty<int>()).Concat(step.MachineMovesAlsoFor.IsDefault ? [] : step.MachineMovesAlsoFor);

    /// <summary>The seat is a seat of the round this table last sent a hold for: whom a round's words are about.</summary>
    private bool IsOfTheRound(Seat seat) => _deal.Any(dealt => dealt.Seat == seat.Place && dealt.PlayerId == seat.PlayerId);

    /// <summary>
    /// The step happened: its frames go to their bindings in order, the round is the one after it, and its clock is the
    /// table's. Nothing here can fail, and no other message comes between "the state changed" and "the frames are queued".
    /// </summary>
    private void Commit(RoundStep.Moved step, Telling telling, Seat? mover)
    {
        // The machines at the table are shown the whole truth BEFORE they are told the step (part F): a bot that reads "your
        // turn" has already been shown the hands as that turn finds them. A finished round has nothing to show.
        _round = step.Next;
        if (step.Finished is null)
        {
            ShowTruthToMachines();
        }

        _audience.Deliver(telling);
        var machine = false;
        foreach (var place in MachineSeats(step))
        {
            if (_seats[place] is { } played)
            {
                played.MachineMoves++;
                _metrics.MachineTurn();
                machine = true;
            }
        }

        if (!machine && mover is not null)
        {
            mover.OwnMoves++;
        }

        switch (step.Clock)
        {
            case ClockRequest.None:
                _roundClock = null;
                _held = false;
                break;
            case ClockRequest.For clock:
                // A new clock in place of the running one: a hold for a person was the old clock's.
                _held = false;
                // The seat whose turn it is, still in the quiet after ITS snapshot, gets what is left of that quiet on
                // top: its bar has not started. Nobody else's quiet lengthens a turn.
                var after = clock.After;
                if (clock.Seat is { } timed && _seats[timed] is { QuietUntil: > 0 } seat && _time.GetElapsedTime(Now, seat.QuietUntil) is var quiet && quiet > TimeSpan.Zero)
                {
                    after += quiet;
                }

                _roundClock = new RoundClock(_clock.Schedule(this, after), clock.Token, After(after), clock.After);
                break;
            default:
                break;
        }

        if (step.Finished is { } end)
        {
            _end = end;
            _roundClock = null;
            _held = false;
            _stage = Stage.Settling;
            Publish();
        }
    }

    /// <summary>
    /// The whole truth of the round in progress — every dealt seat's own view, each seat's cards in it — to every MACHINE
    /// seat at the table (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F: the super-expert that sees every hand). Built on the
    /// table's own loop, where <see cref="ViewOf(Seat)"/> is safe, and handed in process to the machines' watches alone
    /// (<see cref="TableAudience.SeeTruth"/>) — a socket's watch is never a machine, so no hidden card leaves the table on
    /// the wire. Does nothing where no round is on or no machine is dealt in: an idle bot table and a human-only one pay
    /// nothing. A view that cannot be built is the bots' loss alone: they play on what their own frames say, and nothing that
    /// goes wrong here reaches a round or its money — the step it follows has been decided.
    /// </summary>
    private void ShowTruthToMachines()
    {
        if (_round is null || _stage != Stage.Playing)
        {
            return;
        }

        var dealt = Seated().Where(seat => seat.Dealt).OrderBy(seat => seat.Place).ToList();
        if (!dealt.Any(seat => seat.Machine && IsBound(seat)))
        {
            return;
        }

        try
        {
            var views = dealt.Select(seat => ViewOf(seat, chat: false)).ToImmutableArray();
            foreach (var machine in dealt.Where(seat => seat.Machine && IsBound(seat)))
            {
                _audience.SeeTruth(machine.Place, views, _giving);
            }
        }
        catch (Exception fault) when (fault is not OperationCanceledException)
        {
            Say(() => TableLog.TruthNotShown(_logger, TableId, _liveRound ?? 0, TableLog.Describe(fault)));
        }
    }

    /// <summary>
    /// What is left of the round's clock, for a seat that comes back to it — never more than the round itself asked for:
    /// what the table put on top for a quiet is the table's own, and a game is told a remainder of ITS clock
    /// (<see cref="ITableRound.ViewOf"/>).
    /// </summary>
    private TimeSpan ClockLeft()
    {
        if (_roundClock is not { } clock)
        {
            return TimeSpan.Zero;
        }

        var left = _time.GetElapsedTime(Now, clock.DueAt);
        return left <= TimeSpan.Zero ? TimeSpan.Zero : left < clock.Asked ? left : clock.Asked;
    }

    /// <summary>A deadline of this table came due: a reservation's, the round's clock, the end of a result phase, or a countdown's. Any other is stale and changes nothing.</summary>
    private async ValueTask OnClockDueAsync(long deadline, CancellationToken stop)
    {
        if (_reservations.FirstOrDefault(held => held.Value.Deadline == deadline) is { Value.Deadline: > 0 } lapsed)
        {
            _reservations.Remove(lapsed.Key);
        }
        else if (_stage == Stage.Playing && _roundClock is { } clock && clock.Deadline == deadline && _round is { } round)
        {
            // No player's input is behind this: whatever fails from here is the table's fault, and its round is voided. A
            // clock held for a person that ran out is the end of the hold: the machine plays the turn as it would have.
            _roundClock = null;
            _held = false;
            if (round.Elapsed(clock.Token) is not RoundStep.Moved moved)
            {
                throw new InvalidOperationException("A round did not take the clock it asked for.");
            }

            Commit(moved, Checked(moved), mover: null);
            if (_stage == Stage.Settling)
            {
                await SettleAsync(stop);
            }
        }
        else if (_stage == Stage.Showing && deadline == _showingDeadline)
        {
            await EndShowingAsync(stop);
        }
        else if (_countdown is { } countdown && deadline == countdown.Deadline)
        {
            await CountdownRanOutAsync(stop);
        }
        else if (deadline == _policyDeadline)
        {
            // The table's own look at itself: the upkeep that ends this turn applies the policy and arms the next look.
            _policyDeadline = 0;
            _policyDueAt = 0;
        }
    }

    /// <summary>
    /// The settlement (docs/THIET-KE-P6.md §5.6): ONE ledger transaction, awaited inside this turn and sent again
    /// unchanged for as long as its outcome is not known — a table stands here while the database is away, and is never
    /// let go for a void meanwhile. The result is told only once it has committed, from the rows it wrote.
    /// </summary>
    private async ValueTask SettleAsync(CancellationToken stop)
    {
        var roundId = _liveRound ?? throw new InvalidOperationException("A round ended that has no hold.");
        var end = _end ?? throw new InvalidOperationException("A round is settling that has no end.");
        try
        {
            var request = new SettleRequest(
                _host,
                roundId,
                [.. end.Seats.OrderBy(seat => seat.Seat).Select(seat => new SeatSettlement(seat.Seat, seat.Net, seat.RakePaid, Turns(seat.Seat), _seats[seat.Seat]?.MachineMoves ?? 0))],
                end.Collected,
                end.Rake,
                end.Record.Format,
                end.Record.Bytes,
                end.HousePaid);

            var began = Now;
            _inDoubt = true;
            var (outcome, _) = await UntilKnownAsync("settlement", roundId, () => _money.SettleAsync(request, stop), stop);

            // As at the hold: the outcome is state first, and only then is anything done that can throw.
            switch (outcome)
            {
                case MoneyOutcome<SettledRound, SettleRefusal>.Applied applied:
                    // Paid. From this line nothing voids the round, whatever fails next.
                    _liveRound = null;
                    _inDoubt = false;
                    _metrics.Settled(_time.GetElapsedTime(began));
                    _metrics.Round("settled");
                    ShowResult(roundId, end, applied.Value);
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Refused { Why: SettleRefusal.Fenced }:
                    // Another start of the slot holds it now and voids this round: this table stops without a word.
                    Abandon();
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Refused { Why: SettleRefusal.RoundVoided }:
                    // Somebody voided it: every hold is back. Known, and told as what it is.
                    _inDoubt = false;
                    Say(() => _metrics.Round("voided elsewhere"));
                    await CloseAsync(CloseCause.Fault, stop, RoundFate.Voided);
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Refused { Why: SettleRefusal.RoundQuarantined }:
                    _inDoubt = false;
                    SayMoneyFault(roundId, "settlement", "refused", nameof(SettleRefusal.RoundQuarantined), count: false);
                    await CloseAsync(CloseCause.Fault, stop, RoundFate.Quarantined);
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Refused refused:
                    // A round the ledger does not know, though its hold was answered "applied": two things that cannot
                    // both be. Nobody knows what is held: in doubt.
                    SayMoneyFault(roundId, "settlement", "refused", refused.Why.ToString(), count: false);
                    await CloseAsync(CloseCause.Fault, stop);
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Invalid invalid:
                    // The brake said no and nothing moved: one rung down — the round is voided, or quarantined.
                    _inDoubt = false;
                    SayMoneyFault(roundId, "settlement", "invalid", invalid.Detail);
                    await CloseAsync(CloseCause.Fault, stop);
                    return;
                case MoneyOutcome<SettledRound, SettleRefusal>.Conflict conflict:
                    // The key holds something else. Never voided here, never retried: in doubt.
                    SayMoneyFault(roundId, "settlement", "conflict", $"ledger transaction {conflict.AppliedTransactionId}");
                    await CloseAsync(CloseCause.Fault, stop);
                    return;
                default:
                    throw new InvalidOperationException($"A settlement answered {outcome.GetType().Name}.");
            }
        }
        catch (Exception fault) when (!Ended(fault, stop))
        {
            // Before it was sent: the round is live and is voided. Sent and unknown: in doubt, never voided. After its
            // COMMIT (the result could not be built or told, a meter threw): settled — the table closes and says
            // nothing of a refund.
            await FaultAsync("the settlement", fault, stop);
        }
    }

    /// <summary>
    /// An answer of a round's money that closes the table, counted and written on the way to that close — after the
    /// state the answer means is set, and so that it cannot keep the close from happening (<see cref="Say"/>).
    /// </summary>
    /// <param name="count">False for an answer that is no fault of this table's (somebody else quarantined the round).</param>
    private void SayMoneyFault(long roundId, string what, string outcome, string detail, bool count = true)
    {
        if (count)
        {
            Say(_metrics.ActorFault);
        }

        Say(() => TableLog.MoneyFault(_logger, TableId, roundId, what, outcome, detail));
    }

    private int Turns(int place) => _seats[place] is { } seat ? seat.OwnMoves + seat.MachineMoves : 0;

    /// <summary>
    /// The settlement has committed: the game builds its result from the rows the settlement wrote, everybody is told,
    /// and the result phase begins — no deal before it is over, and never shorter than the client shows a result.
    /// </summary>
    private void ShowResult(long roundId, RoundEnd end, SettledRound settled)
    {
        if (!settled.Seats.Select(row => row.Seat).Order().SequenceEqual(_deal.Select(dealt => dealt.Seat)))
        {
            throw new InvalidOperationException("The settlement's rows are not the seats of the deal.");
        }

        var told = end.Result.Tell([.. settled.Seats.Select(row => new SeatPayout(row.Seat, row.Net, row.BalanceAfter, row.Chips))]);
        var result = TableAudience.Encode(told);
        foreach (var row in settled.Seats)
        {
            if (_seats[row.Seat] is { } seat && seat.PlayerId == row.PlayerId)
            {
                // What the seat shows from now on, and — kept apart, where no news of the bus can reach it — the number
                // the end of the result phase judges the seat on.
                if (_buyIn is null)
                {
                    seat.Shown = Posted(seat.Shown, row.BalanceAfter);
                    seat.Settled = row.BalanceAfter;
                }
                else
                {
                    // The settlement posted on the stacks alone: the main balance is what its lock found.
                    seat.Shown = seat.Shown with { Gold = row.BalanceAfter };
                    seat.Chips = row.Chips;
                    seat.Settled = row.Chips;
                }
            }
        }

        _memory = end.Memory;
        _round = null;
        _end = null;
        _stage = Stage.Showing;
        _shownResult = told;
        _audience.TellAll(result);
        var phase = end.ResultPhase > _game.Rules.ResultDisplay ? end.ResultPhase : _game.Rules.ResultDisplay;
        _showingDeadline = _clock.Schedule(this, phase);
        _showingUntil = After(phase);
        _audience.SeeRound(new TableRoundSeen(roundId, phase, [.. settled.Seats.Select(row => new TableSeatSeen(row.PlayerId, row.Net))]));
    }

    /// <summary>
    /// The result phase is over (docs/THIET-KE-P6.md §5.10). In this order: the seats that must leave are unbound and
    /// taken away, each reading its words in one leave frame; a retiring host's table closes; the ownership passes on if
    /// the owner is gone or has no socket; the seats that watched get a fresh waiting snapshot; the "ready" said
    /// during the phase is told — and at a table that counts down, every seat is invited to say "ready" for the next
    /// round, its ONE invitation of the round (the page that played clears the round then).
    /// </summary>
    private async ValueTask EndShowingAsync(CancellationToken stop)
    {
        _stage = Stage.Waiting;
        _showingDeadline = 0;
        _shownResult = null;
        _deal = [];
        _dealChips = [];
        var toSit = _buyIn is null ? _game.HoldFor(_stake, _seats.Length) : 0;
        foreach (var seat in Seated().ToList())
        {
            // A seat of the round is judged on the balance ITS SETTLEMENT wrote, kept apart from what the seat shows:
            // news of the bus may have changed that meanwhile, and may be older than the settlement. A seat that watched
            // is not judged here at all: the next hold decides for it, under its lock. At a table of the table stack a
            // seat short of chips stays: the rule of a short seat gives it time to buy (K3).
            if (seat.Leaving)
            {
                RemoveSeat(seat, words: null);
            }
            else if (_buyIn is null && seat.Dealt && seat.Settled is { } balance && balance < toSit)
            {
                RemoveSeat(seat, TableWords.CannotCoverNextRound);
            }
            else if (seat.Dealt && seat.MachineMoves > 0 && seat.OwnMoves == 0)
            {
                RemoveSeat(seat, TableWords.PlayedNoMove);
            }
        }

        if (_retiring)
        {
            await CloseAsync(CloseCause.Retire, stop);
            return;
        }

        if (!EnsureOwner(fresh: null))
        {
            // Nobody got a snapshot for an owner's change. The seats of the round are told the "ready" said while it
            // was on (each sender has its own echo already); the seats that watched get a fresh snapshot, marks and all.
            foreach (var ready in Seated().Where(seat => seat.Ready && !seat.ReadyTold).ToList())
            {
                foreach (var played in Seated().Where(seat => seat.Dealt && seat != ready && IsBound(seat)).ToList())
                {
                    _audience.Tell(played.Place, TableFrames.Ready(ready.PlayerId));
                }
            }

            TellViewers(TablePhase.Waiting);
        }

        if (_game.Rules.Start is StartPolicy.ReadyThenCountdown)
        {
            foreach (var seat in Seated().Where(IsBound).ToList())
            {
                // A seat that lost its last chip IS invited: that is what opens its page's top-up. One that never had any sat
                // down during the result, and its page's first buy-in is on the way.
                InviteOnceBought(seat, buying: seat.Chips == 0 && seat.BuyIns == 0);
            }
        }

        foreach (var seat in Seated())
        {
            seat.ReadyTold = seat.Ready;
            seat.Dealt = false;
            seat.OwnMoves = 0;
            seat.MachineMoves = 0;
            seat.Settled = null;
        }
    }

    /// <summary>
    /// What the table shows of a seat's money follows what a transaction of its round read or wrote under its lock. To
    /// show only: no decision is ever taken on it.
    /// </summary>
    /// <param name="posted">The transaction posted on the seats' main accounts (a hold): each account's history moved on.</param>
    private void Refresh(ImmutableArray<SeatFunds> funds, bool posted)
    {
        foreach (var fund in funds)
        {
            if (_seats[fund.Seat] is { } seat && seat.PlayerId == fund.PlayerId)
            {
                seat.Shown = posted ? Posted(seat.Shown, fund.Balance) : seat.Shown with { Gold = fund.Balance };
                seat.Chips = fund.Chips;
            }
        }
    }

    /// <summary>
    /// A balance that a transaction of the round just read or WROTE under its lock. Where the number MOVED, the
    /// transaction posted on the account: its place in the account's history is one entry past what the seat showed, at
    /// least. The seam gives no sequence with the number; this lower bound is what keeps the round's OWN earlier news
    /// (the hold's, arriving after the settlement) from putting the number back.
    /// </summary>
    /// <remarks>
    /// Where the number did NOT move, nothing is counted: a settlement posts no entry on the main account of a seat that
    /// lost exactly its hold (the contract's words on <see cref="SettledSeat"/>), and a seat counted one entry further
    /// all the same dropped the next true news of its balance as "not newer" (review FM2-7). So the count can only be
    /// too low, never too high: news that is truly newer still gets in. To show only — no decision reads it.
    /// </remarks>
    private static PlayerBalances Posted(PlayerBalances shown, long balance) =>
        balance == shown.Gold ? shown : shown with { Gold = balance, GoldSeq = shown.GoldSeq + 1 };

    /// <summary>
    /// Sends ONE request of a round's money until its outcome is known: the same request, the same key, after a pause that
    /// grows and is spread, for as long as the ledger answers "unknown" or "unavailable" (CLAUDE.md rule 10). Never a new
    /// key, never the opposite transaction meanwhile. Says how many times it was sent.
    /// </summary>
    private async ValueTask<(MoneyOutcome<TDone, TRefusal> Outcome, int Attempts)> UntilKnownAsync<TDone, TRefusal>(
        string what, long roundId, Func<Task<MoneyOutcome<TDone, TRefusal>>> send, CancellationToken stop)
    {
        var pause = _policy.MoneyRetryFirst;
        for (var attempts = 1; ; attempts++)
        {
            var outcome = await send();
            if (outcome is not (MoneyOutcome<TDone, TRefusal>.Unknown or MoneyOutcome<TDone, TRefusal>.Unavailable))
            {
                return (outcome, attempts);
            }

            stop.ThrowIfCancellationRequested();
            _metrics.Resend(what);
            if (int.IsPow2(attempts))
            {
                // Which of the ledger's "unknown" keeps the table here is for whoever reads the line; the table does the
                // same on each.
                var why = outcome is MoneyOutcome<TDone, TRefusal>.Unknown unknown ? unknown.Cause.ToString() : "unavailable";
                TableLog.MoneyResent(_logger, TableId, roundId, what, attempts, why);
            }

            await Task.Delay(_jitter.Spread(pause), _time, stop);
            pause = pause * 2 < _policy.MoneyRetryMost ? pause * 2 : _policy.MoneyRetryMost;
        }
    }

    /// <summary>The round's one clock: the deadline the host's clock named, the game's token for it, when it is due, and what the round itself asked for.</summary>
    private readonly record struct RoundClock(long Deadline, ClockToken Token, long DueAt, TimeSpan Asked);
}

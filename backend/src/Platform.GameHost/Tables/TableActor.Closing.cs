using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// How a table ends, and what becomes of a round that ends with it (docs/THIET-KE-P6.md §5.2 "six things", §5.6, §5.12).
internal sealed partial class TableActor
{
    /// <summary>What became of the round a table closes with, as far as the table knows: what its seats' words follow.</summary>
    private enum RoundFate
    {
        /// <summary>No round to speak of: none was running, and none was just settled.</summary>
        None,

        /// <summary>A void COMMITTED: every hold is back. The one fate whose words say "refunded".</summary>
        Voided,

        /// <summary>The round is settled: its result stands. Never told as a refund.</summary>
        Settled,

        /// <summary>It could be neither settled nor voided: its holds stay held until an operator resolves it.</summary>
        Quarantined,

        /// <summary>
        /// A hold, a settlement or a void of it was sent and nobody knows what became of it. Nothing here voids it: the
        /// table closes, and the resolver of rounds in doubt ends it (<see cref="ITableSlots.SweepRoundsInDoubtAsync"/>).
        /// </summary>
        InDoubt,
    }

    /// <summary>
    /// What a table COUNTS and WRITES about itself on its way to a close, and in it (review FM2-2). A meter's listeners
    /// and a logger's providers are code the table does not own, run in line inside the statement that measures or
    /// logs, and may throw. No close may depend on them: each is said AFTER the state it speaks of is set, each by
    /// itself, and whatever it throws ends here — the next statement of the close runs as if nothing had happened.
    /// </summary>
    /// <remarks>
    /// Only for what is said where a table closes or one message fails. Everywhere else a throw of a meter is a fault
    /// like any other: it reaches <see cref="FaultAsync"/>, and the table closes by what its state says.
    /// </remarks>
    private static void Say(params ReadOnlySpan<Action> each)
    {
        foreach (var say in each)
        {
            try
            {
                say();
            }
            catch (Exception)
            {
                // Nothing to do, and nobody to tell: the table's state is already what it must be.
            }
        }
    }

    /// <summary>
    /// A fault with no player's input behind it: this table — and only this one — closes, once. Its round, if one is
    /// live, goes down the store's rungs (<see cref="CloseAsync"/>); the loop is not tried again.
    /// </summary>
    /// <remarks>
    /// The fault is said BEFORE the close — the close may stand in its void for as long as the database is away, and
    /// an operator must read why meanwhile — and said so that it cannot keep the close from happening (<see cref="Say"/>).
    /// </remarks>
    private ValueTask FaultAsync(string where, Exception fault, CancellationToken stop)
    {
        var round = _liveRound ?? 0;
        Say(_metrics.ActorFault, () => TableLog.TableFault(_logger, TableId, round, where, TableLog.Describe(fault)));
        return CloseAsync(CloseCause.Fault, stop);
    }

    /// <summary>
    /// Closes the table, once. A round that is live is VOIDED first — unless its hold or its settlement was sent and has
    /// no known outcome: nothing here voids a round in doubt (it may be settled; its hold may still commit) — and
    /// quarantined when the void is invalid. Then every seat is given up, memory first: its socket reads ONE leave frame
    /// and its row goes to the registry writer.
    /// </summary>
    /// <remarks>
    /// <para>THE WORDS follow what really became of the round, and are read by the seats they are ABOUT: a seat of the
    /// round reads the round's words — "refunded" only for a void that committed, "the result stands" for a round that
    /// is settled, "under review" for one quarantined or in doubt; a seat that only watched, or a table that closes with
    /// no round, reads that the table closed and nothing of money that was never held.</para>
    /// <para>IN DOUBT is not an ending of the money: it is this table closed with its round handed on. The round stays
    /// "playing" under a table whose row is now closed — the one state the resolver looks for — and is voided there after
    /// a grace, or found settled, without a restart of the host (docs/THIET-KE-P6.md §5.2).</para>
    /// <para>A CLOSE CANNOT STOP HALF-WAY (review FM2-2). From "closing" to the hand-over of the table's row every
    /// statement is the table's own state, a watch (which never throws: seam 3) or the registry's hand-over (which
    /// cannot fail); the one thing awaited is the round's money, and what it answers is the round's fate before
    /// anything else is done with it. What is counted and written about the close comes LAST, after the host was told,
    /// and cannot undo any of it (<see cref="Say"/>). A table that stopped between the two would keep its row OPEN over
    /// a round nobody plays: the one state the resolver cannot see.</para>
    /// </remarks>
    /// <param name="known">What became of the live round, when the caller knows it already (a settlement told it; a void was tried before any card).</param>
    private async ValueTask CloseAsync(CloseCause cause, CancellationToken stop, RoundFate? known = null)
    {
        if (_closing || _stage == Stage.Closed)
        {
            return;
        }

        _closing = true;
        _roundClock = null;
        _showingDeadline = 0;
        Publish();
        var roundId = _liveRound ?? 0;
        var fate = RoundFate.None;
        if (_liveRound is { } live)
        {
            fate = known ?? (_inDoubt ? RoundFate.InDoubt : await VoidAsync(live, ReasonOf(cause), stop));
            _liveRound = null;
        }
        else if (_stage is Stage.Settling or Stage.Showing)
        {
            // The round these seats played is paid: whatever closes the table now, its result stands.
            fate = RoundFate.Settled;
        }

        var roundWords = fate switch
        {
            RoundFate.Voided => _buyIn is null ? RefundedBy(cause) : ChipsKeptBy(cause),
            RoundFate.Settled => ResultStands(cause),
            RoundFate.Quarantined or RoundFate.InDoubt => TableWords.RoundUnderReview,
            _ => null,
        };
        var tableWords = WithoutRound(cause);
        foreach (var seat in Seated().ToList())
        {
            var words = roundWords is not null && IsOfTheRound(seat) ? roundWords : tableWords;
            if (words is null)
            {
                _audience.Cancel(seat.Place);
            }
            else
            {
                _audience.Seal(seat.Place, TableFrames.SeatTaken(words, _wire));
            }

            _seats[seat.Place] = null;
            _registry.SeatEnded(seat.RowId);
        }

        _reservations.Clear();
        _registry.TableClosed(TableId);
        Finish(cause.ToString(), roundId, fate, fenced: false);
    }

    /// <summary>
    /// The host was fenced: another start of the slot holds everything now, voids this table's round and ends its rows.
    /// This table stops without a word, a void or a write; its sockets go with the host, which restarts.
    /// </summary>
    private void Abandon()
    {
        if (_closing || _stage == Stage.Closed)
        {
            return;
        }

        _closing = true;
        var roundId = _liveRound ?? 0;
        _liveRound = null;
        foreach (var seat in Seated().ToList())
        {
            _audience.Cancel(seat.Place);
            _seats[seat.Place] = null;
        }

        _reservations.Clear();
        Finish("Fenced", roundId, RoundFate.None, fenced: true);
    }

    /// <summary>
    /// The table is closed: its state says so, anybody may read it, and the host is told — and only THEN is the close
    /// counted and written, the round in doubt named first.
    /// </summary>
    private void Finish(string cause, long roundId, RoundFate fate, bool fenced)
    {
        _stage = Stage.Closed;
        _round = null;
        _end = null;
        _owner = null;
        _deal = [];
        _dealChips = [];
        _mailbox.Close();
        Publish();
        _closed(this, fenced);

        if (fate == RoundFate.InDoubt)
        {
            Say(() => _metrics.Round("in doubt"), () => TableLog.RoundInDoubt(_logger, TableId, roundId));
        }

        var outcome = fenced ? "left to whoever fenced the host" : fate.ToString();
        Say(_metrics.Closed, () => TableLog.TableClosed(_logger, TableId, cause, roundId, outcome));
    }

    /// <summary>
    /// The void of a live round, sent until its outcome is known, and what became of the round. "Voided" only for a void
    /// that committed; a round found settled keeps its result; a void the ledger's brake refuses is one rung down — the
    /// quarantine; anything the table cannot be sure of is "in doubt", and nothing more is tried on it here.
    /// </summary>
    /// <remarks>
    /// The notice the void leaves for each player's next lobby login says the same words as the leave frame of a socket
    /// still bound: somebody reads one sentence twice, about two seconds each time, both on the table list (probes S7,
    /// S8). A notice is never told on a table server's path: at the table it lives under a second (probe S7).
    /// </remarks>
    private async ValueTask<RoundFate> VoidAsync(long roundId, VoidReason reason, CancellationToken stop)
    {
        var notice = NoticeOf(reason);
        MoneyOutcome<VoidedRound, VoidRefusal> outcome;
        try
        {
            (outcome, _) = await UntilKnownAsync("void", roundId, () => _money.VoidAsync(roundId, reason, notice, stop), stop);
        }
        catch (Exception fault) when (!Ended(fault, stop))
        {
            // The call itself failed: nothing is known of the round, and nothing more is tried on it here.
            Say(() => TableLog.TableFault(_logger, TableId, roundId, "the void", TableLog.Describe(fault)));
            return RoundFate.InDoubt;
        }

        // What the void answered IS the round's fate: decided here, on the answer alone. What is counted and written
        // about it cannot change it — an applied void is never told as "in doubt" because a meter threw (review FM2-2).
        switch (outcome)
        {
            case MoneyOutcome<VoidedRound, VoidRefusal>.Applied:
                Say(() => _metrics.Round("voided: " + reason));
                return RoundFate.Voided;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Refused { Why: VoidRefusal.RoundSettled }:
                return RoundFate.Settled;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Refused { Why: VoidRefusal.RoundQuarantined }:
                return RoundFate.Quarantined;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Refused refused:
                // "No such round", for a round whose hold was answered "applied": nobody knows what is held.
                Say(() => TableLog.MoneyFault(_logger, TableId, roundId, "void", "refused", refused.Why.ToString()));
                return RoundFate.InDoubt;
            case MoneyOutcome<VoidedRound, VoidRefusal>.Invalid invalid:
                Say(() => TableLog.MoneyFault(_logger, TableId, roundId, "void", "invalid", invalid.Detail));
                try
                {
                    return await QuarantineAsync(roundId, stop);
                }
                catch (Exception fault) when (!Ended(fault, stop))
                {
                    // The quarantine itself failed: the round is still "playing", and the resolver's own void of it
                    // will be refused by the same brake and quarantine it there.
                    Say(() => TableLog.TableFault(_logger, TableId, roundId, "the quarantine", TableLog.Describe(fault)));
                    return RoundFate.InDoubt;
                }

            case MoneyOutcome<VoidedRound, VoidRefusal>.Conflict conflict:
                Say(() => TableLog.MoneyFault(_logger, TableId, roundId, "void", "conflict", $"ledger transaction {conflict.AppliedTransactionId}"));
                return RoundFate.InDoubt;
            default:
                Say(() => TableLog.MoneyFault(_logger, TableId, roundId, "void", outcome.GetType().Name, "an answer this table does not know"));
                return RoundFate.InDoubt;
        }
    }

    /// <summary>
    /// The last rung: the round could be neither settled nor voided. No coin moves; its holds stay held, its seats are
    /// freed, and its players read that it is being looked at — never that anything was refunded. Sent until it is
    /// answered; a table that stands here says so, at its first, second, fourth, eighth… attempt.
    /// </summary>
    private async ValueTask<RoundFate> QuarantineAsync(long roundId, CancellationToken stop)
    {
        var pause = _policy.MoneyRetryFirst;
        for (var attempts = 1; ; attempts++)
        {
            if (await _money.QuarantineAsync(roundId, TableWords.RoundUnderReview, stop) is StoreAnswer<CardRoundStatus>.Done done)
            {
                switch (done.Value)
                {
                    case CardRoundStatus.Voided:
                        return RoundFate.Voided;
                    case CardRoundStatus.Settled:
                        return RoundFate.Settled;
                    default:
                        Say(() => _metrics.Round("quarantined"), () => TableLog.Quarantined(_logger, TableId, roundId));
                        return RoundFate.Quarantined;
                }
            }

            // The quarantine is never given up for what counts or writes it: it is sent until it is answered.
            stop.ThrowIfCancellationRequested();
            var attempt = attempts;
            Say(() => _metrics.Resend("quarantine"));
            if (int.IsPow2(attempts))
            {
                Say(() => TableLog.MoneyResent(_logger, TableId, roundId, "quarantine", attempt, "unavailable"));
            }

            await Task.Delay(_jitter.Spread(pause), _time, stop);
            pause = pause * 2 < _policy.MoneyRetryMost ? pause * 2 : _policy.MoneyRetryMost;
        }
    }

    /// <summary>The reason a table's own void gives for the round it closes with.</summary>
    private static VoidReason ReasonOf(CloseCause cause) => cause switch
    {
        CloseCause.RetireLimit => VoidReason.RetireLimit,
        CloseCause.Stop => VoidReason.Stop,
        CloseCause.Operator => VoidReason.Operator,
        _ => VoidReason.TableFault,
    };

    /// <summary>The notice a void leaves for every seat of its round: it says "refunded", and is written only by a void that commits.</summary>
    private static string NoticeOf(VoidReason reason) => reason switch
    {
        VoidReason.NotDealt => TableWords.RoundNotDealt,
        VoidReason.RetireLimit => TableWords.RoundVoidedForUpgrade,
        VoidReason.Operator => TableWords.ClosedByOperatorRefunded,
        _ => TableWords.RoundVoidedByFault,
    };

    /// <summary>What a seat of a round reads when the table closes and the round's void has COMMITTED — by this table or by somebody else.</summary>
    private static string RefundedBy(CloseCause cause) => cause switch
    {
        CloseCause.RetireLimit => TableWords.RoundVoidedForUpgrade,
        CloseCause.Operator => TableWords.ClosedByOperatorRefunded,
        _ => TableWords.RoundVoidedByFault,
    };

    /// <summary>
    /// What a seat of a round of the TABLE STACK reads when the table closes and the round's void has committed: no coin
    /// moved under it, nothing was refunded — its chips are kept (§11 Q-E), and its sitting's end takes them home.
    /// </summary>
    private static string ChipsKeptBy(CloseCause cause) => cause switch
    {
        CloseCause.RetireLimit => TableWords.RoundVoidedForUpgradeChipsKept,
        CloseCause.Operator => TableWords.ClosedByOperatorChipsKept,
        _ => TableWords.RoundVoidedChipsKept,
    };

    /// <summary>What a seat of a round reads when the table closes and the round is SETTLED: never a refund.</summary>
    private static string ResultStands(CloseCause cause) => cause switch
    {
        CloseCause.Fault => TableWords.ClosedByFaultResultStands,
        CloseCause.Operator => TableWords.ClosedByOperator,
        _ => TableWords.Upgraded,
    };

    /// <summary>
    /// The words of a table that closes, for a seat no round's words are about: none was running, or the seat only
    /// watched. None of them says "refunded", "the result" or "the held amount" — nothing of this seat's was held.
    /// </summary>
    private static string? WithoutRound(CloseCause cause) => cause switch
    {
        CloseCause.Empty => null,
        CloseCause.Alone => TableWords.ClosedAlone,
        CloseCause.Fault => TableWords.ClosedByFault,
        CloseCause.Operator => TableWords.ClosedByOperator,
        _ => TableWords.Upgraded,
    };
}

using Games.XiDach;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>The phase a round is in at a moment, and the bounds the client is given for it (docs/HOP-DONG-XI-HOANG-GIA.md §7).</summary>
internal readonly record struct XiDachHoangGiaPhase(int Number, DateTimeOffset Starts, DateTimeOffset Ends);

/// <summary>
/// When each thing of a round may be seen (docs/THIET-KE-XI-HOANG-GIA.md §7.3, §8): its phases from the times its rows hold, and — once
/// the dealer's plan is laid — when the dealer turns over, draws each card, checks each hand. Nothing here is a fact a frame may say
/// before its moment; everything is worked out from the stored round, so every host tells the same at the same moment.
/// </summary>
internal sealed class XiDachHoangGiaTimeline
{
    private readonly XiDachRoundRow _round;
    private readonly DateTimeOffset _revealAt;
    private readonly IReadOnlyList<DateTimeOffset> _dealerCardAt;
    private readonly IReadOnlyDictionary<HandKey, DateTimeOffset> _resultAt;
    private readonly IReadOnlyList<(HandKey Hand, DateTimeOffset At)> _checkedAlone;

    private XiDachHoangGiaTimeline(
        XiDachRoundRow round,
        DateTimeOffset revealAt,
        IReadOnlyList<DateTimeOffset> dealerCardAt,
        IReadOnlyDictionary<HandKey, DateTimeOffset> resultAt,
        IReadOnlyList<(HandKey, DateTimeOffset)> checkedAlone)
    {
        _round = round;
        _revealAt = revealAt;
        _dealerCardAt = dealerCardAt;
        _resultAt = resultAt;
        _checkedAlone = checkedAlone;
    }

    /// <summary>A round's timeline: the plan, when laid, played again from the stored cards (it throws on a round that does not replay).</summary>
    public static XiDachHoangGiaTimeline Of(XiDachRoundRow round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var never = DateTimeOffset.MaxValue;
        if (round.DealtAt is not { } dealtAt || round.DrawAt is not { } drawAt || round.DealerCards.Count < 2)
        {
            return new XiDachHoangGiaTimeline(round, never, [], new Dictionary<HandKey, DateTimeOffset>(), []);
        }

        var dealerNatural = Hand.Of([round.DealerCards[0], round.DealerCards[1]]).IsNatural;
        var resultAt = new Dictionary<HandKey, DateTimeOffset>();

        // A natural on either side is turned over and settled at the start of phase 7 (R6).
        foreach (var hand in round.Hands.Where(h => dealerNatural || h.Hand.IsNatural))
        {
            resultAt[hand.Key] = drawAt;
        }

        if (dealerNatural)
        {
            return new XiDachHoangGiaTimeline(round, drawAt, [dealtAt, dealtAt], resultAt, []);
        }

        if (round.Plan() is not { } plan || round.HostAt is not { } hostAt || round.ResultAt is not { } checkAll)
        {
            // Still drawing: the dealer is two cards face down, and only the naturals' results are known.
            return new XiDachHoangGiaTimeline(round, never, [dealtAt, dealtAt], resultAt, []);
        }

        var offsets = XiDachVariants.HoangGia.Timings.StepOffsets(plan, round.Solo);
        var revealAt = never;
        // The dealer's two cards are out from the deal (phase 6 deals them face down); a drawn card at its step.
        var cardAt = new List<DateTimeOffset> { dealtAt, dealtAt };
        var alone = new List<(HandKey, DateTimeOffset)>();
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            var at = hostAt + offsets[index];
            switch (step.Kind)
            {
                case DealerStepKind.Reveal:
                    revealAt = at;
                    break;
                case DealerStepKind.Draw:
                    cardAt.Add(at);
                    break;
                case DealerStepKind.Check:
                    foreach (var key in step.Hands)
                    {
                        resultAt[key] = at;
                        alone.Add((key, at));
                    }

                    break;
                case DealerStepKind.CheckAll:
                    // "Xét hết" is told as phase 9 begins (le.iPAPs, PUB:1822-1824): the hands left turn over then.
                    foreach (var key in step.Hands)
                    {
                        resultAt[key] = checkAll;
                    }

                    break;
            }
        }

        return new XiDachHoangGiaTimeline(round, revealAt, cardAt, resultAt, alone);
    }

    /// <summary>
    /// The phase at <paramref name="now"/>: 0, 4, 5 from the opening's times; 5, 6, 7 from the deal's; 8 to 11 from the plan's. A step
    /// whose next moment has come but whose work is not done yet (the deal, the plan, the settlement) keeps its phase: the client waits
    /// for the next frame until a second past its end, then asks again (GS:908-935).
    /// </summary>
    public XiDachHoangGiaPhase PhaseAt(DateTimeOffset now)
    {
        var round = _round;
        switch (round.Status)
        {
            case XiDachRoundStatus.Betting:
                if (now < round.BettingAt)
                {
                    return new(XiDachHoangGiaWire.PhaseStart, round.OpensAt, round.BettingAt);
                }

                return now < round.ClosesAt
                    ? new(XiDachHoangGiaWire.PhaseBetting, round.BettingAt, round.ClosesAt)
                    : new(XiDachHoangGiaWire.PhaseEndBetting, round.ClosesAt, round.ClosesAt + XiDachVariants.HoangGia.Timings.EndBetting(round.Solo));
            case XiDachRoundStatus.Empty:
                return new(XiDachHoangGiaWire.PhaseEndBetting, round.ClosesAt, round.EndsAt!.Value);
            case XiDachRoundStatus.Voided:
                return new(XiDachHoangGiaWire.PhaseStart, round.OpensAt, round.BettingAt);
        }

        var dealtAt = round.DealtAt!.Value;
        var drawAt = round.DrawAt!.Value;
        var hostAt = round.HostAt!.Value;
        if (now < dealtAt)
        {
            return new(XiDachHoangGiaWire.PhaseEndBetting, round.ClosesAt, dealtAt);
        }

        if (now < drawAt)
        {
            return new(XiDachHoangGiaWire.PhaseDeal, dealtAt, drawAt);
        }

        if (round.Status == XiDachRoundStatus.Drawing || now < hostAt)
        {
            return new(XiDachHoangGiaWire.PhaseDraw, drawAt, hostAt);
        }

        var resultAt = round.ResultAt!.Value;
        var finishAt = round.FinishAt!.Value;
        var endAt = round.EndAt!.Value;
        if (now < resultAt)
        {
            return new(XiDachHoangGiaWire.PhaseHost, hostAt, resultAt);
        }

        if (now < finishAt || round.Status != XiDachRoundStatus.Settled)
        {
            return new(XiDachHoangGiaWire.PhaseResult, resultAt, finishAt);
        }

        return now < endAt
            ? new(XiDachHoangGiaWire.PhaseFinish, finishAt, endAt)
            : new(XiDachHoangGiaWire.PhaseEnd, endAt, round.EndsAt!.Value);
    }

    /// <summary>The dealer's cards a viewer may see at <paramref name="now"/>: none before its reveal, then those drawn by then.</summary>
    public IReadOnlyList<Card> DealerShown(DateTimeOffset now) =>
        now < _revealAt ? [] : [.. _round.DealerCards.Take(_dealerCardAt.Count(at => at <= now))];

    /// <summary>How many cards the dealer holds in a viewer's eyes at <paramref name="now"/> (face down or up).</summary>
    public int DealerCount(DateTimeOffset now) => _dealerCardAt.Count(at => at <= now);

    /// <summary>Whether the dealer is turned over at <paramref name="now"/>.</summary>
    public bool DealerRevealed(DateTimeOffset now) => now >= _revealAt;

    /// <summary>Whether the hand's result may be told at <paramref name="now"/>.</summary>
    public bool ResultShown(HandKey hand, DateTimeOffset now) => _resultAt.TryGetValue(hand, out var at) && now >= at;

    /// <summary>The hands the dealer has checked one by one by <paramref name="now"/> (the spotlight, <c>ph</c>).</summary>
    public IReadOnlyList<HandKey> CheckedAlone(DateTimeOffset now) => [.. _checkedAlone.Where(check => check.At <= now).Select(check => check.Hand)];

    /// <summary>Whether "xét hết" has hands to turn over at <paramref name="now"/>: phase 9 has begun and a hand waited for it.</summary>
    public bool CheckingAll(DateTimeOffset now) =>
        _round.ResultAt is { } resultAt && now >= resultAt && _resultAt.Values.Any(at => at == resultAt);

    /// <summary>The next moment after <paramref name="now"/> at which something here becomes seeable: when a narrator looks again.</summary>
    public DateTimeOffset? NextChange(DateTimeOffset now)
    {
        var round = _round;
        IEnumerable<DateTimeOffset?> moments =
        [
            round.BettingAt, round.ClosesAt, round.DealtAt, round.DrawAt, round.HostAt, round.ResultAt, round.FinishAt, round.EndAt, round.EndsAt,
            round.TurnEndsAt, _revealAt == DateTimeOffset.MaxValue ? null : _revealAt,
            .. _dealerCardAt.Select(at => (DateTimeOffset?)at),
            .. _resultAt.Values.Select(at => (DateTimeOffset?)at),

            // A guest's bet shows at its own moment of the betting (docs/THIET-KE-XI-HOANG-GIA.md §19.3).
            .. round.GuestBets.Select(bet => (DateTimeOffset?)bet.ShownAt),
        ];
        return moments.Where(at => at > now).Min();
    }
}

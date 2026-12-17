namespace Games.XiDach;

/// <summary>
/// How long each phase of a version lasts (owner 2026-11-06, Q13, docs/THIET-KE-XI-HOANG-GIA.md §4.3, §7): a value of its
/// <see cref="XiDachVariant"/>, since each version's client plays its own animations. The client waits for the next phase exactly
/// <c>nt − svt + 1 s</c>, armed once on entering a phase, and drops every animation not yet started when the phase changes
/// (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §7) — so a phase's end is always known when it starts, and long enough for what the client plays in
/// it. Pure: lengths only, no clock. A length that grows with the cards dealt is the client's own formula, kept in seconds so that each
/// version's numbers are computed the way its client computes them.
/// </summary>
public sealed record XiDachTimings
{
    /// <summary>
    /// AutoDrawTo21 (canonical id 2422, the gen-B client 7994), from that client's animations (docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.3
    /// W15, §8.9): a deal of <c>0.3·(2N−1) + 0.6</c> s then its own two cards turned over in 1 s (g7994DealState.js:51); no 12.2 s
    /// squeeze — every hand done ends phase 7 early, never sooner than 3.5 s after its last event; a dealer's card 1.01 s; "xét hết"
    /// 1.6 s; the end ≈ 4.81 s (g7994FinishState.js:77-503). Each value at or above what the client plays: a phase that ends early drops
    /// the animations not yet started (the client's waiter, <c>nt − svt + 1 s</c>), one that ends late only waits.
    /// </summary>
    public static XiDachTimings AutoDrawTo21 { get; } = new()
    {
        Betting = TimeSpan.FromSeconds(15),
        Draw = TimeSpan.FromSeconds(20),
        DrawEarliestEnd = TimeSpan.FromSeconds(3.5),
        DrawQuiet = TimeSpan.FromSeconds(3.5),
        AutoDrawLead = TimeSpan.FromSeconds(6),
        NaturalDraw = TimeSpan.FromSeconds(5),
        Result = TimeSpan.FromSeconds(2),
        End = TimeSpan.FromSeconds(1),
        HostMargin = TimeSpan.FromSeconds(1),
        Start = TimeSpan.FromSeconds(2),
        EndBetting = TimeSpan.FromSeconds(1),
        DealStepSeconds = 0.3,
        DealFlightSeconds = 1.6,
        DealTailSeconds = 0.5,
        HostLead = TimeSpan.FromSeconds(2),
        RevealStep = TimeSpan.FromSeconds(1),
        DrawStep = TimeSpan.FromSeconds(1.5),
        CheckStep = TimeSpan.FromSeconds(2),
        FinishSeconds = 5,
        DoubleLossFinishSeconds = 1.5,
    };

    /// <summary>Phase 4 — the rules image: "Thời gian đặt cược (15s)".</summary>
    public required TimeSpan Betting { get; init; }

    /// <summary>Phase 7: the 12.2 s of an untouched squeeze (CardManager3966.ts:968-1034), a decision, draws of 2–3 s.</summary>
    public required TimeSpan Draw { get; init; }

    /// <summary>Phase 7 never ends before this, even when every hand is done: the squeeze of the first two cards.</summary>
    public required TimeSpan DrawEarliestEnd { get; init; }

    /// <summary>Phase 7 ends early only this long after its last event: a draw plays 2–3 s, a stand 0.7 s (PlayingCardState3966.ts:187, 290).</summary>
    public required TimeSpan DrawQuiet { get; init; }

    /// <summary>"Chống non" draws this long before phase 7 ends: up to three cards of 2 s each (PlayingCardState3966.ts:187).</summary>
    public required TimeSpan AutoDrawLead { get; init; }

    /// <summary>Phase 7 when the dealer has a natural: nobody draws; the dealer and every hand are turned over and paid.</summary>
    public required TimeSpan NaturalDraw { get; init; }

    /// <summary>Phase 9: "xét hết" holds 1 s and fades 1 s (PlayTurn3966.ts:106-114), then the last hands turn over.</summary>
    public required TimeSpan Result { get; init; }

    /// <summary>Phase 11: the table is cleared; no animation (EndState3966.ts:24-34).</summary>
    public required TimeSpan End { get; init; }

    /// <summary>The margin added after the dealer's last step.</summary>
    public required TimeSpan HostMargin { get; init; }

    /// <summary>Phase 0: the "ván mới" title holds 2 s (GameDirector3966.ts:1019-1027).</summary>
    public required TimeSpan Start { get; init; }

    /// <summary>Phase 5.</summary>
    public required TimeSpan EndBetting { get; init; }

    /// <summary>Phase 6: the seconds between two cards leaving (Config3966.ts:255-270).</summary>
    public required double DealStepSeconds { get; init; }

    /// <summary>Phase 6: the seconds a card flies.</summary>
    public required double DealFlightSeconds { get; init; }

    /// <summary>Phase 6: the seconds added after the last card lands.</summary>
    public required double DealTailSeconds { get; init; }

    /// <summary>The wait before the dealer's first step (HostPlayState3966.ts:77-90).</summary>
    public required TimeSpan HostLead { get; init; }

    /// <summary>A dealer's reveal (HostPlayState3966.ts, Config3966.ts:327-340).</summary>
    public required TimeSpan RevealStep { get; init; }

    /// <summary>A dealer's card.</summary>
    public required TimeSpan DrawStep { get; init; }

    /// <summary>A dealer's check of one hand and its chips.</summary>
    public required TimeSpan CheckStep { get; init; }

    /// <summary>Phase 10, in seconds: chips to the dealer, to the boxes, to the players (FinishState3966.ts:63-249).</summary>
    public required double FinishSeconds { get; init; }

    /// <summary>The seconds phase 10 grows by when someone loses twice.</summary>
    public required double DoubleLossFinishSeconds { get; init; }

    /// <summary>
    /// Phase 6 for <paramref name="hands"/> hands, the dealer's counted: the client deals two rounds, card k of hand i leaving at
    /// step × (i + k·N) and flying for a fixed time (Config3966.ts:255-270, CardManager3966.ts:494-527), plus a tail.
    /// </summary>
    public TimeSpan Deal(int hands)
    {
        if (hands is < 2 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(hands), hands, "A deal is for 2 to 6 hands, the dealer's counted.");
        }

        return TimeSpan.FromSeconds((DealStepSeconds * ((2 * hands) - 1)) + DealFlightSeconds + DealTailSeconds);
    }

    /// <summary>A dealer step's length; "check all" plays in phase 9.</summary>
    public TimeSpan StepLength(DealerStepKind kind) => kind switch
    {
        DealerStepKind.Reveal => RevealStep,
        DealerStepKind.Draw => DrawStep,
        DealerStepKind.Check => CheckStep,
        DealerStepKind.CheckAll => TimeSpan.Zero,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a dealer step."),
    };

    /// <summary>When each step of <paramref name="plan"/> starts, from the start of phase 8.</summary>
    public IReadOnlyList<TimeSpan> StepOffsets(DealerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var offsets = new List<TimeSpan>(plan.Steps.Count);
        var at = HostLead;
        foreach (var step in plan.Steps)
        {
            offsets.Add(at);
            at += StepLength(step.Kind);
        }

        return offsets;
    }

    /// <summary>Phase 8: the lead, every step, a margin. Without a plan (the dealer's natural, nothing to check) the lead and the margin.</summary>
    public TimeSpan Host(DealerPlan? plan) =>
        HostLead + (plan?.Steps.Aggregate(TimeSpan.Zero, (sum, step) => sum + StepLength(step.Kind)) ?? TimeSpan.Zero) + HostMargin;

    /// <summary>Phase 10 — longer when someone loses twice.</summary>
    public TimeSpan Finish(bool doubleLoss) =>
        TimeSpan.FromSeconds(FinishSeconds + (doubleLoss ? DoubleLossFinishSeconds : 0));
}

namespace Games.XiDach;

/// <summary>
/// How long each phase of a version lasts (owner 2026-11-06, Q13, docs/THIET-KE-XI-HOANG-GIA.md §4.3, §7): a value of its
/// <see cref="XiDachVariant"/>, since each version's client plays its own animations. The client waits for the next phase exactly
/// <c>nt − svt + 1 s</c>, armed once on entering a phase, and drops every animation not yet started when the phase changes
/// (docs/HOP-DONG-XI-HOANG-GIA.md §7) — so a phase's end is always known when it starts, and long enough for what the client plays in
/// it. Pure: lengths only, no clock. A length that differs between a solo and a public table is two values; one that grows with the
/// cards dealt is the client's own formula, kept in seconds so that each version's numbers are computed the way its client computes them.
/// </summary>
public sealed record XiDachTimings
{
    /// <summary>
    /// Hoàng Gia (gid 422, Sunwin), from the animations of client 3966 — each value as it was before the family had a second version
    /// (bài vàng X0: <c>tests/Games.XiDach.Tests/TestData/xidach-hoanggia-golden.txt</c>).
    /// </summary>
    public static XiDachTimings HoangGia { get; } = new()
    {
        Betting = TimeSpan.FromSeconds(15),
        Draw = TimeSpan.FromSeconds(25),
        DrawEarliestEnd = TimeSpan.FromSeconds(12.5),
        DrawQuiet = TimeSpan.FromSeconds(3.5),
        AutoDrawLead = TimeSpan.FromSeconds(6),
        NaturalDraw = TimeSpan.FromSeconds(5),
        SoloTurn = TimeSpan.FromSeconds(15),
        SoloAfterDraw = TimeSpan.FromSeconds(2.5),
        SoloAfterStand = TimeSpan.FromSeconds(0.5),
        Result = TimeSpan.FromSeconds(3.5),
        End = TimeSpan.FromSeconds(1),
        HostMargin = TimeSpan.FromSeconds(1),
        SoloStart = TimeSpan.FromSeconds(1),
        PublicStart = TimeSpan.FromSeconds(2),
        SoloEndBetting = TimeSpan.FromSeconds(0.5),
        PublicEndBetting = TimeSpan.FromSeconds(1),
        SoloDealStepSeconds = 0.15,
        SoloDealFlightSeconds = 0.6,
        PublicDealStepSeconds = 0.2,
        PublicDealFlightSeconds = 0.7,
        DealTailSeconds = 0.5,
        SoloHostLead = TimeSpan.FromSeconds(1.3),
        PublicHostLead = TimeSpan.FromSeconds(2),
        RevealStep = TimeSpan.FromSeconds(0.75),
        DrawStep = TimeSpan.FromSeconds(2),
        CheckStep = TimeSpan.FromSeconds(3.3 + 2.5),
        SoloFinishSeconds = 3,
        PublicFinishSeconds = 5,
        DoubleLossFinishSeconds = 1.5,
    };

    /// <summary>
    /// AutoDrawTo21 (canonical id 2422, the gen-B client 7994), from that client's animations (docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.3
    /// W15, §8.9): a deal of <c>0.3·(2N−1) + 0.6</c> s then its own two cards turned over in 1 s (g7994DealState.js:51); no 12.2 s
    /// squeeze — every hand done ends phase 7 early, never sooner than 3.5 s after its last event; a dealer's card 1.01 s; "xét hết"
    /// 1.6 s; the end ≈ 4.81 s (g7994FinishState.js:77-503). Each value at or above what the client plays: a phase that ends early drops
    /// the animations not yet started (the client's waiter, <c>nt − svt + 1 s</c>), one that ends late only waits. It has no solo table
    /// (<see cref="XiDachVariant.HasSolo"/>): the solo values are Hoàng Gia's, never read.
    /// </summary>
    public static XiDachTimings AutoDrawTo21 { get; } = new()
    {
        Betting = TimeSpan.FromSeconds(15),
        Draw = TimeSpan.FromSeconds(20),
        DrawEarliestEnd = TimeSpan.FromSeconds(3.5),
        DrawQuiet = TimeSpan.FromSeconds(3.5),
        AutoDrawLead = TimeSpan.FromSeconds(6),
        NaturalDraw = TimeSpan.FromSeconds(5),
        SoloTurn = TimeSpan.FromSeconds(15),
        SoloAfterDraw = TimeSpan.FromSeconds(2.5),
        SoloAfterStand = TimeSpan.FromSeconds(0.5),
        Result = TimeSpan.FromSeconds(2),
        End = TimeSpan.FromSeconds(1),
        HostMargin = TimeSpan.FromSeconds(1),
        SoloStart = TimeSpan.FromSeconds(1),
        PublicStart = TimeSpan.FromSeconds(2),
        SoloEndBetting = TimeSpan.FromSeconds(0.5),
        PublicEndBetting = TimeSpan.FromSeconds(1),
        SoloDealStepSeconds = 0.15,
        SoloDealFlightSeconds = 0.6,
        PublicDealStepSeconds = 0.3,
        PublicDealFlightSeconds = 1.6,
        DealTailSeconds = 0.5,
        SoloHostLead = TimeSpan.FromSeconds(1.3),
        PublicHostLead = TimeSpan.FromSeconds(2),
        RevealStep = TimeSpan.FromSeconds(1),
        DrawStep = TimeSpan.FromSeconds(1.5),
        CheckStep = TimeSpan.FromSeconds(2),
        SoloFinishSeconds = 3,
        PublicFinishSeconds = 5,
        DoubleLossFinishSeconds = 1.5,
    };

    /// <summary>Phase 4 — the rules image: "Thời gian đặt cược (15s)"; a solo table's countdown (<c>bcs</c>) too.</summary>
    public required TimeSpan Betting { get; init; }

    /// <summary>Phase 7 at a public table: the 12.2 s of an untouched squeeze (CardManager3966.ts:968-1034), a decision, draws of 2–3 s.</summary>
    public required TimeSpan Draw { get; init; }

    /// <summary>Phase 7 never ends before this, even when every hand is done: the squeeze of the first two cards.</summary>
    public required TimeSpan DrawEarliestEnd { get; init; }

    /// <summary>Phase 7 ends early only this long after its last event: a draw plays 2–3 s, a stand 0.7 s (PlayingCardState3966.ts:187, 290).</summary>
    public required TimeSpan DrawQuiet { get; init; }

    /// <summary>"Chống non" draws this long before phase 7 ends: up to three cards of 2 s each (PlayingCardState3966.ts:187).</summary>
    public required TimeSpan AutoDrawLead { get; init; }

    /// <summary>Phase 7 when the dealer has a natural: nobody draws; the dealer and every hand are turned over and paid.</summary>
    public required TimeSpan NaturalDraw { get; init; }

    /// <summary>A solo hand's turn (<c>cpl</c>).</summary>
    public required TimeSpan SoloTurn { get; init; }

    /// <summary>A solo hand done by a card waits for its draw to play (2 s + 0.5 s, PlayingCardState3966.ts:187, 207-209).</summary>
    public required TimeSpan SoloAfterDraw { get; init; }

    /// <summary>A solo hand done by a stand moves on almost at once (0.01 s on the client, PlayingCardState3966.ts:791-807).</summary>
    public required TimeSpan SoloAfterStand { get; init; }

    /// <summary>Phase 9: "xét hết" holds 1 s and fades 1 s (PlayTurn3966.ts:106-114), then the last hands turn over.</summary>
    public required TimeSpan Result { get; init; }

    /// <summary>Phase 11: the table is cleared; no animation (EndState3966.ts:24-34).</summary>
    public required TimeSpan End { get; init; }

    /// <summary>The margin added after the dealer's last step.</summary>
    public required TimeSpan HostMargin { get; init; }

    /// <summary>Phase 0 at a solo table, which shows no "ván mới" title.</summary>
    public required TimeSpan SoloStart { get; init; }

    /// <summary>Phase 0 at a public table: the "ván mới" title holds 2 s (GameDirector3966.ts:1019-1027).</summary>
    public required TimeSpan PublicStart { get; init; }

    /// <summary>Phase 5 at a solo table: no animation of its own (EndBettingState3966.ts:24-32).</summary>
    public required TimeSpan SoloEndBetting { get; init; }

    /// <summary>Phase 5 at a public table.</summary>
    public required TimeSpan PublicEndBetting { get; init; }

    /// <summary>Phase 6 at a solo table: the seconds between two cards leaving (Config3966.ts:255-270).</summary>
    public required double SoloDealStepSeconds { get; init; }

    /// <summary>Phase 6 at a solo table: the seconds a card flies.</summary>
    public required double SoloDealFlightSeconds { get; init; }

    /// <summary>Phase 6 at a public table: the seconds between two cards leaving.</summary>
    public required double PublicDealStepSeconds { get; init; }

    /// <summary>Phase 6 at a public table: the seconds a card flies.</summary>
    public required double PublicDealFlightSeconds { get; init; }

    /// <summary>Phase 6: the seconds added after the last card lands.</summary>
    public required double DealTailSeconds { get; init; }

    /// <summary>The wait before the dealer's first step at a solo table (HostPlayState3966.ts:77-90).</summary>
    public required TimeSpan SoloHostLead { get; init; }

    /// <summary>The wait before the dealer's first step at a public table.</summary>
    public required TimeSpan PublicHostLead { get; init; }

    /// <summary>A dealer's reveal (HostPlayState3966.ts, Config3966.ts:327-340).</summary>
    public required TimeSpan RevealStep { get; init; }

    /// <summary>A dealer's card.</summary>
    public required TimeSpan DrawStep { get; init; }

    /// <summary>A dealer's check of one hand and its chips.</summary>
    public required TimeSpan CheckStep { get; init; }

    /// <summary>Phase 10 at a solo table, in seconds: chips to the dealer, to the boxes, to the players (FinishState3966.ts:63-249).</summary>
    public required double SoloFinishSeconds { get; init; }

    /// <summary>Phase 10 at a public table, in seconds.</summary>
    public required double PublicFinishSeconds { get; init; }

    /// <summary>The seconds phase 10 grows by when someone loses twice.</summary>
    public required double DoubleLossFinishSeconds { get; init; }

    /// <summary>Phase 0.</summary>
    public TimeSpan Start(bool solo) => solo ? SoloStart : PublicStart;

    /// <summary>Phase 5.</summary>
    public TimeSpan EndBetting(bool solo) => solo ? SoloEndBetting : PublicEndBetting;

    /// <summary>
    /// Phase 6 for <paramref name="hands"/> hands, the dealer's counted: the client deals two rounds, card k of hand i leaving at
    /// step × (i + k·N) and flying for a fixed time (Config3966.ts:255-270, CardManager3966.ts:494-527), plus a tail.
    /// </summary>
    public TimeSpan Deal(int hands, bool solo)
    {
        if (hands is < 2 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(hands), hands, "A deal is for 2 to 6 hands, the dealer's counted.");
        }

        var (step, flight) = solo ? (SoloDealStepSeconds, SoloDealFlightSeconds) : (PublicDealStepSeconds, PublicDealFlightSeconds);
        return TimeSpan.FromSeconds((step * ((2 * hands) - 1)) + flight + DealTailSeconds);
    }

    /// <summary>
    /// Phase 7 at a solo table at the longest, for <paramref name="hands"/> hands to play: each hand's whole turn, "chống non" drawing
    /// at its end (<see cref="AutoDrawLead"/> holds three cards of 2 s) and the move to the next hand. It ends as soon as the last hand
    /// is done, so this is only the bound the client is given on entering the phase.
    /// </summary>
    public TimeSpan SoloDrawMost(int hands)
    {
        if (hands is < 1 or > HandKey.SoloHands)
        {
            throw new ArgumentOutOfRangeException(nameof(hands), hands, $"A solo table plays 1 to {HandKey.SoloHands} hands.");
        }

        return (SoloTurn + AutoDrawLead + SoloAfterDraw) * hands;
    }

    /// <summary>The wait before the dealer's first step.</summary>
    public TimeSpan HostLead(bool solo) => solo ? SoloHostLead : PublicHostLead;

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
    public IReadOnlyList<TimeSpan> StepOffsets(DealerPlan plan, bool solo)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var offsets = new List<TimeSpan>(plan.Steps.Count);
        var at = HostLead(solo);
        foreach (var step in plan.Steps)
        {
            offsets.Add(at);
            at += StepLength(step.Kind);
        }

        return offsets;
    }

    /// <summary>Phase 8: the lead, every step, a margin. Without a plan (the dealer's natural, nothing to check) the lead and the margin.</summary>
    public TimeSpan Host(DealerPlan? plan, bool solo) =>
        HostLead(solo) + (plan?.Steps.Aggregate(TimeSpan.Zero, (sum, step) => sum + StepLength(step.Kind)) ?? TimeSpan.Zero) + HostMargin;

    /// <summary>Phase 10 — longer when someone loses twice.</summary>
    public TimeSpan Finish(bool solo, bool doubleLoss) =>
        TimeSpan.FromSeconds((solo ? SoloFinishSeconds : PublicFinishSeconds) + (doubleLoss ? DoubleLossFinishSeconds : 0));
}

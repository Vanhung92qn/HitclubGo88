namespace Games.XiDach;

/// <summary>
/// How long each phase lasts (owner 2026-11-06, Q13, docs/THIET-KE-XI-HOANG-GIA.md §4.3, §7). The client waits for the next phase
/// exactly <c>nt − svt + 1 s</c>, armed once on entering a phase, and drops every animation not yet started when the phase changes
/// (docs/HOP-DONG-XI-HOANG-GIA.md §7) — so a phase's end is always known when it starts, and long enough for what the client plays in it.
/// Pure: lengths only, no clock.
/// </summary>
public static class XiDachClock
{
    /// <summary>Phase 4 — the rules image: "Thời gian đặt cược (15s)"; a solo table's countdown (<c>bcs</c>) too.</summary>
    public static readonly TimeSpan Betting = TimeSpan.FromSeconds(15);

    /// <summary>Phase 7 at a public table: the 12.2 s of an untouched squeeze (CardManager3966.ts:968-1034), a decision, draws of 2–3 s.</summary>
    public static readonly TimeSpan Draw = TimeSpan.FromSeconds(25);

    /// <summary>Phase 7 never ends before this, even when every hand is done: the squeeze of the first two cards.</summary>
    public static readonly TimeSpan DrawEarliestEnd = TimeSpan.FromSeconds(12.5);

    /// <summary>Phase 7 ends early only this long after its last event: a draw plays 2–3 s, a stand 0.7 s (PlayingCardState3966.ts:187, 290).</summary>
    public static readonly TimeSpan DrawQuiet = TimeSpan.FromSeconds(3.5);

    /// <summary>"Chống non" draws this long before phase 7 ends: up to three cards of 2 s each (PlayingCardState3966.ts:187).</summary>
    public static readonly TimeSpan AutoDrawLead = TimeSpan.FromSeconds(6);

    /// <summary>Phase 7 when the dealer has a natural: nobody draws; the dealer and every hand are turned over and paid.</summary>
    public static readonly TimeSpan NaturalDraw = TimeSpan.FromSeconds(5);

    /// <summary>A solo hand's turn (<c>cpl</c>).</summary>
    public static readonly TimeSpan SoloTurn = TimeSpan.FromSeconds(15);

    /// <summary>A solo hand done by a card waits for its draw to play (2 s + 0.5 s, PlayingCardState3966.ts:187, 207-209).</summary>
    public static readonly TimeSpan SoloAfterDraw = TimeSpan.FromSeconds(2.5);

    /// <summary>A solo hand done by a stand moves on almost at once (0.01 s on the client, PlayingCardState3966.ts:791-807).</summary>
    public static readonly TimeSpan SoloAfterStand = TimeSpan.FromSeconds(0.5);

    /// <summary>Phase 9: "xét hết" holds 1 s and fades 1 s (PlayTurn3966.ts:106-114), then the last hands turn over.</summary>
    public static readonly TimeSpan Result = TimeSpan.FromSeconds(3.5);

    /// <summary>Phase 11: the table is cleared; no animation (EndState3966.ts:24-34).</summary>
    public static readonly TimeSpan End = TimeSpan.FromSeconds(1);

    /// <summary>The margin added after the dealer's last step.</summary>
    private static readonly TimeSpan HostMargin = TimeSpan.FromSeconds(1);

    /// <summary>Phase 0: the "ván mới" title of a public table holds 2 s (GameDirector3966.ts:1019-1027); a solo table shows none.</summary>
    public static TimeSpan Start(bool solo) => TimeSpan.FromSeconds(solo ? 1 : 2);

    /// <summary>Phase 5: no animation of its own (EndBettingState3966.ts:24-32).</summary>
    public static TimeSpan EndBetting(bool solo) => TimeSpan.FromSeconds(solo ? 0.5 : 1);

    /// <summary>
    /// Phase 6 for <paramref name="hands"/> hands, the dealer's counted: the client deals two rounds, card k of hand i leaving at
    /// step × (i + k·N) and flying for a fixed time (Config3966.ts:255-270, CardManager3966.ts:494-527), plus 0.5 s.
    /// </summary>
    public static TimeSpan Deal(int hands, bool solo)
    {
        if (hands is < 2 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(hands), hands, "A deal is for 2 to 6 hands, the dealer's counted.");
        }

        var (step, flight) = solo ? (0.15, 0.6) : (0.2, 0.7);
        return TimeSpan.FromSeconds((step * ((2 * hands) - 1)) + flight + 0.5);
    }

    /// <summary>
    /// Phase 7 at a solo table at the longest, for <paramref name="hands"/> hands to play: each hand's whole turn, "chống non" drawing
    /// at its end (<see cref="AutoDrawLead"/> holds three cards of 2 s) and the move to the next hand. It ends as soon as the last hand
    /// is done, so this is only the bound the client is given on entering the phase.
    /// </summary>
    public static TimeSpan SoloDrawMost(int hands)
    {
        if (hands is < 1 or > HandKey.SoloHands)
        {
            throw new ArgumentOutOfRangeException(nameof(hands), hands, $"A solo table plays 1 to {HandKey.SoloHands} hands.");
        }

        return (SoloTurn + AutoDrawLead + SoloAfterDraw) * hands;
    }

    /// <summary>The wait before the dealer's first step: 2 s at a public table, 1.3 s at a solo one (HostPlayState3966.ts:77-90).</summary>
    public static TimeSpan HostLead(bool solo) => TimeSpan.FromSeconds(solo ? 1.3 : 2);

    /// <summary>
    /// A dealer step's length (HostPlayState3966.ts, Config3966.ts:327-340): a reveal 0.75 s, a card 2 s, a check 3.3 s and the
    /// chips' 2.5 s; "check all" plays in phase 9.
    /// </summary>
    public static TimeSpan StepLength(DealerStepKind kind) => kind switch
    {
        DealerStepKind.Reveal => TimeSpan.FromSeconds(0.75),
        DealerStepKind.Draw => TimeSpan.FromSeconds(2),
        DealerStepKind.Check => TimeSpan.FromSeconds(3.3 + 2.5),
        DealerStepKind.CheckAll => TimeSpan.Zero,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a dealer step."),
    };

    /// <summary>When each step of <paramref name="plan"/> starts, from the start of phase 8.</summary>
    public static IReadOnlyList<TimeSpan> StepOffsets(DealerPlan plan, bool solo)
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
    public static TimeSpan Host(DealerPlan? plan, bool solo) =>
        HostLead(solo) + (plan?.Steps.Aggregate(TimeSpan.Zero, (sum, step) => sum + StepLength(step.Kind)) ?? TimeSpan.Zero) + HostMargin;

    /// <summary>Phase 10: chips to the dealer, to the boxes, to the players (FinishState3966.ts:63-249) — longer when someone loses twice.</summary>
    public static TimeSpan Finish(bool solo, bool doubleLoss) =>
        TimeSpan.FromSeconds((solo ? 3 : 5) + (doubleLoss ? 1.5 : 0));
}

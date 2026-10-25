namespace CardGame.Server.Games.TienLen;

/// <summary>
/// Which abilities the Tien Len brain is allowed to use.
///
/// ── WHY THESE ARE SWITCHES AND NOT JUST CODE ────────────────────────────────────────────
/// Tien Len bots play with house money, and because the ledgers are separate a losing bot mints
/// real money. So no ability ships because it sounds clever — it ships because the arena says it
/// earns more than the version without it.
///
/// Switches make that measurable one at a time. Run the arena with an ability off and on, same
/// seed, same opponents, and the difference in chips per round IS that ability's contribution.
/// Bundle five ideas into one commit and all you learn is whether the bundle helped, while a
/// change that quietly loses money hides behind the ones that gained.
///
/// 🔴 Anything that does not pay for itself gets deleted, not kept because it was work.
/// </summary>
public sealed record TienLenBrainOptions
{
    /// <summary>
    /// React to an opponent who is one card from going out, by taking the trick off them.
    ///
    /// 🔴 ONLY WORTH IT WHEN THE ROUND IS DOWN TO TWO PLAYERS, and the arena is what established
    /// that. Applied at every table size it was a disaster — 4 seats went from a 27.0% win rate to
    /// 19.0% and -499 chips a round, because with three opponents left somebody is nearly always
    /// close to finishing, so the bot spent its high cards constantly and had nothing for the end.
    /// Narrowed to the two-player endgame it is the single most valuable thing measured so far:
    /// +838 chips a round at 2 seats, +209 at 3.
    ///
    /// Two abilities that sounded just as sensible did NOT survive measurement and were deleted
    /// rather than kept because they were work:
    ///   • "count cards and lead one nothing can beat" — within noise, and in its first form it
    ///     was actively harmful, since the only unbeatable card early in a round is a two, so it
    ///     amounted to throwing the best card in the game to win one trick.
    ///   • "prefer a move that keeps the lead" — no measurable gain at any table size.
    /// Counting still exists, but as a private helper this ability uses, not as a switch of its
    /// own: it earns nothing alone.
    /// </summary>
    public bool BlockFinisher { get; init; }

    /// <summary>
    /// Choose the move that leaves the hand needing the FEWEST remaining turns, rather than the
    /// one that spends the cheapest cards.
    ///
    /// This is how a strong human actually values a hand: not by how high the cards are, but by
    /// how few turns it takes to be rid of them. It also makes the cost of breaking a set visible
    /// — pulling one card out of a pair converts a one-turn asset into two, so the bot can see
    /// that winning the trick made its hand worse.
    /// </summary>
    public bool MinimiseTurns { get; init; }

    /// <summary>
    /// When leading, shed the cards that will be hardest to get rid of later, rather than
    /// whatever is cheapest right now.
    ///
    /// Owner's framing: the lead is the most valuable thing you own, and it should be spent
    /// clearing junk — the low singletons that fit no combo and will otherwise still be in hand
    /// at the end. Turn counting alone treats "play the straight" and "play the lone 4" as equal
    /// when both leave the same number of turns; this breaks that tie toward the junk.
    /// </summary>
    public bool LeadGarbageFirst { get; init; }

    // ── DELETED AFTER MEASUREMENT ───────────────────────────────────────────────────────
    //
    // Recorded so nobody spends a second afternoon on them, and so the numbers are not lost:
    //
    //  • "Refuse to break a pair or triple" — clearly positive on its own (+116 to +222 a round),
    //    but once MinimiseTurns is on it adds nothing: 2 seats went 50.0% against 50.0% and a
    //    fraction worse on chips. That is exactly what should happen — breaking a pair costs a
    //    turn, so the general rule already sees it. A narrow special case that only duplicates a
    //    general one is code to maintain for no gain.
    //
    //  • "Endgame squeeze" — lead the unbeatable combo when nearly out (owner's idea #4). Mixed
    //    on its own: -64 chips a round at 2 seats, +129 at 3, +80 at 4. Scoping it to three or
    //    more players still in the round, the way BlockFinisher was scoped, turned it into a
    //    no-op — by the time a hand is down to three cards, three players rarely still hold any.
    //    Not harmful, just not worth the branch.
    //
    //  • "Bait before chopping" — hold the bomb back instead of chopping the first two (owner's
    //    idea #1). Lost at every table size, worst at 2 seats: -220 chips a round. Waiting for a
    //    better moment means passing, passing surrenders the lead, and the lead is worth more
    //    than the ambush. Correct instinct about human play, wrong about what it costs here.
    //
    //  • "Dump penalty cards when the round is lost" — settlement charges 3x the bet for a four
    //    of a kind left in hand, so spending it when the round is already gone should save money.
    //    Measured as noise (-40 to +116, inconsistent in sign), because the situation it needs —
    //    someone on their last card, a bomb still in hand, and the bomb not already being played
    //    as a block — almost never comes up. My own idea, deleted on the same rule as the others.
    //
    //  • "Avoid stranded cards" — penalise leaving low singletons, which only ever leave the
    //    hand on a lead and are therefore notional turns rather than real ones. A SHAPE idea, so
    //    it had the prior in its favour, and it still lost at every size: -22 at 2 seats, -19 at
    //    3, -130 at 4. Most likely because it is redundant: leading already sheds junk by way of
    //    LeadGarbageFirst, and when answering there is no freedom to dump anything — the move has
    //    to beat the table. Where it did differ from the existing cheapest-card tie-break, it
    //    differed for the worse.
    //
    //  • "Posture from the card-count gap" — rush when well ahead, hold when well behind
    //    (owner's hypothesis). Measured together first, at -763 chips a round at 2 seats, and
    //    that bundling was itself the mistake this file warns about; split into halves it was
    //    immediately clear which one did the damage:
    //        rush when ahead   2 seats  -79   3 seats  +87   4 seats  -44
    //        hold when behind  2 seats -675   3 seats -327   4 seats -452
    //    The holding half carried the loss on its own. Widening the gap threshold from four
    //    cards to six made the rushing half fire less and changed nothing: still one
    //    configuration in three.
    //
    //  • "Steal the lead cheaply" — the retry the note below asks for, now done. Moved to the
    //    ANSWERING branch where taking the lead is what is being bought, and demoted from an
    //    override to a tie-break among moves of equal structural cost. Both corrections were
    //    right in principle and it still did not clear the bar: +98 chips a round at 3 seats,
    //    -36 at 2 and -17 at 4. Widening the tie-break to tolerate one extra turn — the owner's
    //    literal example, playing the pair of nines you know holds instead of the pair of queens
    //    — made it slightly worse, not better.
    //    🔴 Along the way it exposed a real bug worth more than the feature: the comparison was
    //    INVERTED. A player who passes on a pair topping out at T holds nothing of that shape
    //    above T, so a move topping out at M is safe when M >= T. It was written T >= M, which
    //    asks whether they declined something STRONGER than the intended move and says nothing
    //    at all. The tell was the numbers: three configurations came out byte-identical to an
    //    unrelated switch. Results that look like nothing happened usually mean nothing happened.
    //    Why it stays marginal even when correct, and this is mechanism rather than excuse: at
    //    2 seats a pass ENDS the trick, so the read is never available while answering; at 4 all
    //    three opponents must have declined the same shape, which is rare. 3 seats is the only
    //    size where it can fire often. Scoping it to exactly that is the one untested variant,
    //    and it is left untested on purpose — picking the single configuration where a thing
    //    happened to win is how noise gets shipped as insight.
    //
    //  • "Read the passes and lead what nobody can answer" — the single worst result measured:
    //    14.6% against 28.5% at 4 seats, -847 chips a round. The READ is sound and entirely
    //    public: a player who passed on a pair of eights holds no pair above eight, all round.
    //    🔴 The mistake was WHERE it was applied. It was wired into the LEAD, where the bot
    //    already holds the lead — and an unbeatable combo is worth nothing there, because
    //    everyone passing leaves the lead exactly where it already was. All it achieved was
    //    overriding turn counting and garbage-shedding to spend good cards for no gain. The value
    //    of an unbeatable card is in TAKING the lead, never in keeping it.
    //    Worth retrying one day as a tie-break when ANSWERING, where taking the trick is the
    //    thing being bought. Not retried here, because a hypothesis deserves its own measurement
    //    rather than being smuggled in on the strength of the last one.
    //
    //  • "Pass on a trick that is not worth taking" — the project owner's own suggestion, and the
    //    instinct behind it is right: humans DO beat naive bots by holding back. But implemented
    //    as declining to play, it lost heavily at every table size: 2 seats 40.2% against 59.8%,
    //    -491 chips a round; 4 seats 18.4% against 27.2%. Passing surrenders the lead, and the
    //    lead is how a hand gets emptied.
    //    🔴 The instinct was not wrong — the mechanism was. "Holding back" pays when it means
    //    CHOOSING A MOVE THAT KEEPS THE HAND WHOLE, which is what MinimiseTurns does, and loses
    //    when it means refusing to move. Same idea, opposite outcome, and only measurement could
    //    tell the two apart.
    //
    // ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Everything off. The recorded baseline every later policy is measured against.</summary>
    public static TienLenBrainOptions Baseline { get; } = new();

    /// <summary>Everything that has earned its place, measured. See TienLenAbilityTests.</summary>
    public static TienLenBrainOptions All { get; } = new()
    {
        BlockFinisher = true,
        MinimiseTurns = true,
        LeadGarbageFirst = true,
    };
}

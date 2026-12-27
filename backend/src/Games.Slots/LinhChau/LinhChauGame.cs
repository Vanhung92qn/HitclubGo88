using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Games.Slots.LinhChau;

/// <summary>Where a session of Linh Châu Ất Tỵ stands: what it waits for.</summary>
public enum LinhChauPhase : short
{
    Finished = 0,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeGame = 1,
}

/// <summary>
/// What a player carries of a bet level from one session to the next: how high the Linh Châu pearl stands. The client is told it
/// as it joins (<c>eData</c> part <c>lt:&lt;level&gt;</c>, read by T565/Director9848.js:17-39) and draws the pearl at that level.
/// </summary>
/// <param name="Pearl">The pearl's level, 1 to <see cref="LinhChauPearl.Levels"/>.</param>
public sealed record LinhChauCarry(int Pearl);

/// <summary>
/// A session of Linh Châu Ất Tỵ as its frames tell it: the paid spin, the free round it may have lit, and what the pearl did.
/// </summary>
/// <param name="Matrix">The paid spin's cells, which stay the session's <c>normalGameMatrix</c> to its last frame.</param>
/// <param name="Wins">The paid spin's lines, before its multiplier.</param>
/// <param name="Pearl">Where the pearl stands after this step: the client's <c>triggerFreeLevel</c> (<c>tFl</c>), which it climbs to.</param>
/// <param name="MissedTrigger">The paid spin built up to the pearl and let it go: the client's <c>missTriggerFreeGame</c> (<c>mTf</c>). Scenery.</param>
/// <param name="FreeLeft">Free spins still to play, the client's <c>freeGameRemain</c>.</param>
/// <param name="FreeTotal">Free spins the round gave in all, the client's <c>freeGameTotal</c>. Always <see cref="LinhChauPearl.FreeSpins"/> or none: the round gives no more inside itself.</param>
/// <param name="FreeMatrix">The last free spin's cells, the client's <c>freeGameMatrix</c>; empty before the first one.</param>
/// <param name="FreeWins">The last free spin's lines, before its multipliers.</param>
/// <param name="Multipliers">What the pearl gave the step just played, in the order it gave them.</param>
/// <param name="Expanded">The step just played used the upgraded scroll of four: the client's <c>currentMultiplierList</c> (<c>eMl</c>), which closes the upgrade when the step also won.</param>
/// <param name="NextExpanded">
/// The next free spin plays the upgraded scroll: the client's <c>nextMultiplierList</c> (<c>neMl</c>), told on EVERY step that
/// leaves it on. Where the scroll was already on, the client plays its second roll rather than its first
/// (T565/DataStore9848.js:43-48 <c>isExpandedMultiplier</c>, T565/SlotGameDirector9848.js:926-940).
/// </param>
/// <param name="Tease">The pearl's teaser on the step just played; <see cref="LinhChauTease.None"/> on a paid spin.</param>
/// <param name="WonCoins">What the session has paid, in coins, the pool of a pop NOT counted: the store adds the pool to the wallet and to the frame's own total.</param>
/// <param name="Trees">How many money trees the last free spin showed.</param>
/// <param name="Popped">The session has popped the jackpot. The round plays on: the recorded round popped on its fifth free spin and played the other three.</param>
/// <param name="Forced">An operator ordered the jackpot: the round's FIRST free spin lays the three trees. Never told to a client.</param>
public sealed record LinhChauSession(
    int BetLevel,
    int ExtraLevel,
    LinhChauPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<PayLineWin> Wins,
    int Pearl,
    bool MissedTrigger,
    int FreeLeft,
    int FreeTotal,
    IReadOnlyList<short> FreeMatrix,
    IReadOnlyList<PayLineWin> FreeWins,
    IReadOnlyList<int> Multipliers,
    bool Expanded,
    bool NextExpanded,
    LinhChauTease Tease,
    long WonCoins,
    int Trees,
    bool Popped,
    bool Forced)
{
    /// <summary>The step just played earned the upgrade: it played the plain scroll, and the next free spin plays the upgraded one.</summary>
    public bool Earned => !Expanded && NextExpanded;
}

/// <summary>What one step showed. The frame is built from this alone.</summary>
/// <param name="Spin">The spin the step played: the paid one on <see cref="PlayCommand.NormalSpin"/>, a free one on <see cref="PlayCommand.FreeSpin"/>.</param>
public sealed record LinhChauShown(PlayCommand Command, LinhChauSpin Spin, LinhChauSession After);

/// <summary>The kinds of an operator's order for a paid spin of Linh Châu Ất Tỵ (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class LinhChauOrders
{
    /// <summary>The free round opens and its first free spin shows three money trees: the jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>The pearl lights: eight free spins, drawn as they come.</summary>
    public const short FreeGame = 2;

    /// <summary>A paid spin that pays nothing, lights nothing, and does not climb the pearl.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Linh Châu Ất Tỵ (gid 623, the client's bundle ktek_slot_9848, service "9848"): five reels of three on twenty fixed pay lines,
/// a Wild that stands for everything but the money tree, and above the reels the Linh Châu pearl, which gives a paid spin one
/// multiplier of ×2, ×5 or ×10 and may light eight free spins. Inside the round every free spin gets two or three multipliers,
/// SUMMED, upgraded to four after a free spin that shows a Wild and wins nothing; three money trees on reels 2, 3 and 4 pop the
/// one jackpot. Wilds on a paid spin that wins nothing climb the pearl, which raises the chance of the next round and is carried
/// from one session to the next, by bet level. The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The
/// wire: docs/cong/go88/HOP-DONG-LINH-CHAU.md; the rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-LINH-CHAU.md.
/// </summary>
public sealed class LinhChauGame : ICc30Slot
{
    public const short Gid = 623;

    /// <summary>
    /// The coins of the ten bet levels. One coin is a twentieth of a spin — the client calls it the one-line bet and stakes one
    /// on each of the twenty lines (9848_Info_7.png "Tổng cược = [Giá trị cược 1 dòng] × [Tổng số dòng]", and the same page
    /// lists these ten values) — so a spin costs 1,000 up to 1,000,000.
    /// <para>
    /// 🔴 <c>STEPS</c> of T565/Config9848.js:145-151 is DEAD: the server sends the ladder in <c>extendData.mBet</c> and the
    /// client rebuilds its own from it (T310/Director.js:298-332, which keys each entry by the FIRST character of its id). The
    /// ten levels are the ten the game itself knows: <c>DEFAULT_TRIAL_JACKPOT</c> (Config9848.js:158-169) names one pool each
    /// for 9848_1_GRAND to 9848_a_GRAND, and the recorded session was staked at <c>bId</c> "40", which took 10,000 from the
    /// wallet — level 4's coin of 500 on twenty lines.
    /// </para>
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [LinhChauSymbols.Lines], firstExtraKey: 0);

    /// <summary>
    /// The one jackpot, GRAND: a seed of 10,000 coins of the bet level, fed 1 % of every paid spin's bet. Both read off the
    /// recorded session, whose pop paid 5,000,100 at bet level 4 — 10,000 × 500 of seed, plus 1 % of the 10,000 the one spin
    /// before it staked (_frompack/TutorialDataVND_9848.json, and Config9848.js:158-169 lists the same 500,000 at level 1).
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9848";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>
    /// Trial play opens with the pearl at its first level at every bet level, which is where a level with no carry starts: the
    /// client draws the pearl from what it is told, and a trial spin climbs it as a real one would.
    /// </summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin. Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(LinhChauOrders.Jackpot, JackpotTier.Grand),
        new(LinhChauOrders.FreeGame, null),
        new(LinhChauOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: each level plays for its own pool, and each may be ordered to pop it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            LinhChauOrders.Jackpot => order.Tier == JackpotTier.Grand,
            LinhChauOrders.FreeGame or LinhChauOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>Where the pearl stands for a player at this bet level; its first level for one who has not played it.</summary>
    public static int PearlOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        if (carries.Of(betLevel) is not { } carry)
        {
            return LinhChauPearl.FirstLevel;
        }

        var pearl = (JsonSerializer.Deserialize<LinhChauCarry>(carry, Json)
            ?? throw new InvalidOperationException("A carry of Linh Châu Ất Tỵ that is empty.")).Pearl;
        return pearl is >= LinhChauPearl.FirstLevel and <= LinhChauPearl.Levels
            ? pearl
            : throw new InvalidOperationException($"A pearl at level {pearl}: it stands at 1 to {LinhChauPearl.Levels}.");
    }

    /// <summary>
    /// The paid spin that opens a session: the player's pearl of this bet level is read here, in the spin's own transaction, and
    /// the step writes it back — so a pearl climbed on cheap spins can never be spent on a dearer one.
    /// </summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Linh Châu Ất Tỵ.", nameof(bet));
        }

        var pearl = PearlOf(carries, bet.BetLevel);
        bool lights;
        var forced = false;
        LinhChauSpin spin;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            lights = order.Kind is LinhChauOrders.Jackpot or LinhChauOrders.FreeGame;
            forced = order.Kind == LinhChauOrders.Jackpot;
            spin = lights ? LinhChauSpin.Draw(random, free: false) : LinhChauSpin.DrawBlank(random);
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            lights = false;
            spin = LinhChauSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            // 🔴 The pearl is drawn before the grid and quite apart from it: what the reels show never lights the round, and a
            // Wild raises the chance of the NEXT round by climbing the pearl, never this one (9848_Info_1.png).
            lights = random.NextBelow(PayRates.Scale) < LinhChauPearl.TriggerBp[pearl - 1];
            spin = LinhChauSpin.Draw(random, free: false);
            source = OutcomeSource.Drawn;
        }

        var missed = !lights
            && source == OutcomeSource.Drawn
            && random.NextBelow(PayRates.Scale) < LinhChauPearl.MissTriggerBp;
        return Opened(bet, spin, pearl, lights, missed, forced, source);
    }

    /// <summary>
    /// The session a paid spin opens: what the store books and keeps for it, the pearl settled. Public for the tests of recorded
    /// sessions.
    /// </summary>
    /// <param name="pearl">Where the pearl stood as the spin began.</param>
    /// <param name="lights">The pearl lit the free round.</param>
    /// <param name="missed">The near-miss the client plays when it did not (scenery).</param>
    /// <param name="forced">An operator ordered the jackpot: the round's first free spin lays the three trees.</param>
    public static Cc30SlotStep Opened(CoinBet bet, LinhChauSpin spin, int pearl, bool lights, bool missed, bool forced, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Free)
        {
            throw new ArgumentException("A session opens on a paid spin.", nameof(spin));
        }

        if (pearl < LinhChauPearl.FirstLevel || pearl > LinhChauPearl.Levels)
        {
            throw new ArgumentOutOfRangeException(nameof(pearl), pearl, $"A pearl stands at 1 to {LinhChauPearl.Levels}.");
        }

        if (forced && !lights)
        {
            throw new ArgumentException("An ordered jackpot pops inside the round it opens.", nameof(forced));
        }

        // The round takes the pearl back to its first level (T565/NormalGameDirector9848.js:219 resetLevel(1)); otherwise a
        // paid spin that shows a Wild and wins nothing climbs it one, and it stops at the top.
        var after = lights
            ? LinhChauPearl.FirstLevel
            : spin.Wins.Count == 0 && spin.HasWild && pearl < LinhChauPearl.Levels ? pearl + 1 : pearl;
        var free = lights ? LinhChauPearl.FreeSpins : 0;
        var session = new LinhChauSession(
            bet.BetLevel,
            bet.ExtraLevel,
            free > 0 ? LinhChauPhase.FreeGame : LinhChauPhase.Finished,
            spin.Matrix,
            spin.Wins,
            after,
            missed,
            free,
            free,
            [],
            [],
            spin.Multipliers,
            false,
            false,
            LinhChauTease.None,
            spin.WonCoins,
            0,
            false,
            forced);
        return Step(bet.Pay(spin.WonCoins), null, session, new LinhChauShown(PlayCommand.NormalSpin, spin, session), source,
            after == pearl ? null : JsonSerializer.Serialize(new LinhChauCarry(after), Json));
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (session.Phase != LinhChauPhase.FreeGame || command != PlayCommand.FreeSpin)
        {
            return null;
        }

        var spin = session.Forced
            ? LinhChauSpin.DrawJackpot(random, session.NextExpanded)
            : LinhChauSpin.Draw(random, free: true, session.NextExpanded);
        return FreeSpun(session, spin, LinhChauPearl.DrawTease(random, spin.Multipliers));
    }

    /// <summary>
    /// One free spin of an open round: what the store books and keeps for it. The scroll upgrades on a free spin that shows a
    /// Wild and wins nothing, and closes on the next free spin that wins (9848_Info_3.png). Public for the tests of recorded
    /// sessions.
    /// </summary>
    public static Cc30SlotStep FreeSpun(LinhChauSession session, LinhChauSpin spin, LinhChauTease tease)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (session.Phase != LinhChauPhase.FreeGame || session.FreeLeft < 1)
        {
            throw new InvalidOperationException("A free spin of a session that has none left.");
        }

        if (!spin.Free)
        {
            throw new ArgumentException("A free spin of the round draws the free reels.", nameof(spin));
        }

        if (!LinhChauPearl.IsFreeCount(spin.Multipliers.Count, session.NextExpanded))
        {
            throw new ArgumentException(
                $"A free spin of the upgraded scroll carries {LinhChauPearl.ExpandedCount} multipliers, and one of the plain scroll two or three.",
                nameof(spin));
        }

        var bet = BetOf(session);
        var left = session.FreeLeft - 1;
        var won = spin.Wins.Count > 0;
        var after = session with
        {
            Phase = left > 0 ? LinhChauPhase.FreeGame : LinhChauPhase.Finished,
            FreeLeft = left,
            FreeMatrix = spin.Matrix,
            FreeWins = spin.Wins,
            Multipliers = spin.Multipliers,
            Expanded = session.NextExpanded,
            NextExpanded = !won && (session.NextExpanded || spin.HasWild),
            Tease = tease,
            WonCoins = checked(session.WonCoins + spin.WonCoins),
            Trees = spin.Trees,
            Popped = session.Popped || spin.PopsJackpot,

            // The order is spent on the spin it was laid on: the rest of the round is drawn.
            Forced = false,
        };
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(bet.Pay(spin.WonCoins), pop, after, new LinhChauShown(PlayCommand.FreeSpin, spin, after), OutcomeSource.Drawn, null);
    }

    /// <summary>The grid of the paid spin or of the free spin a step played, as an operator's page draws it.</summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        // No marks: the family's mark is a sub-symbol a cell wears while keeping its own, and this version has none — the money
        // tree is a symbol of its own and the grid already shows it.
        return new Cc30SlotGrid(Reels, Rows, step.Spin.Matrix, step.Spin.Lit(), [], step.Spin.Free);
    }

    /// <summary>The bet a session was staked at.</summary>
    public static CoinBet BetOf(LinhChauSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Linh Châu Ất Tỵ.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static LinhChauSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<LinhChauSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Linh Châu Ất Tỵ that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static LinhChauShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<LinhChauShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Linh Châu Ất Tỵ that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, LinhChauSession state, LinhChauShown shown, OutcomeSource source, string? carry) =>
        new(
            won,
            pop,
            state.Phase == LinhChauPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(state, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry);
}

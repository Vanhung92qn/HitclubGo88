using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Games.Slots.PitchRhythm;

/// <summary>Where a session of Nhịp Điệu Sân Cỏ stands: what it waits for.</summary>
public enum PitchRhythmPhase : short
{
    Finished = 0,

    /// <summary>Two Scatters: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,
}

/// <summary>What a player carries of a bet level from one session to the next: the points on the scatter bar (the client's <c>pCL</c>).</summary>
/// <param name="Bar">The points collected, 0 to <see cref="PitchRhythmSpin.BarFull"/> − 1; the fifth point spends the bar at once.</param>
public sealed record PitchRhythmCarry(int Bar);

/// <summary>
/// A session of Nhịp Điệu Sân Cỏ between its steps: the paid spin it opened with, and the free round in play.
/// </summary>
/// <param name="Paid">The paid spin: what a resumed session shows again.</param>
/// <param name="Bar">
/// The scatter bar as the paid spin's frame tells it (the client's <c>pCL</c>), 0 to <see cref="PitchRhythmSpin.BarFull"/>: the fifth
/// point IS shown, because the client lights the fifth ball, plays the bar full and clears the bar itself before the next spin stops
/// (docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md §4.7). What the player carries to the next session is that modulo the full bar
/// (<see cref="PitchRhythmCarry"/>), which is what the next spin starts counting from.
/// </param>
/// <param name="Levels">Where the Mascots stand in the free round; <see cref="MascotLevels.Start"/> as it opens.</param>
/// <param name="FreeWonCoins">What the free spins have paid so far, without the jackpot: the client's <c>fa</c>.</param>
/// <param name="Forced">An operator ordered the jackpot: every free spin of this round draws all three Mascots and both Scatters, so the three reach the top.</param>
/// <param name="LastFree">The free spin played last; null while the round has had none.</param>
public sealed record PitchRhythmSession(
    int BetLevel,
    int ExtraLevel,
    PitchRhythmPhase Phase,
    PitchRhythmSpin Paid,
    int Bar,
    int FreeLeft,
    int FreeTotal,
    MascotLevels Levels,
    long FreeWonCoins,
    bool Forced,
    PitchRhythmSpin? LastFree);

/// <summary>What one step shows: the spin it played and the session after it. The frame is built from this alone.</summary>
public sealed record PitchRhythmShown(PlayCommand Command, PitchRhythmSpin Spin, PitchRhythmSession After);

/// <summary>The kinds of an operator's order for a paid spin of Nhịp Điệu Sân Cỏ (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class PitchRhythmOrders
{
    /// <summary>
    /// The jackpot: the paid spin opens the free round, and every free spin of it draws all three Mascot Wilds and both
    /// Scatters, so the three stand at the top together on the second spin and pop. The player has to play the round out.
    /// </summary>
    public const short Jackpot = 1;

    /// <summary>Two Scatters: the free round opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and feeds nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Nhịp Điệu Sân Cỏ (gid 631, the client's bundle ktek_slotv3_9710, service "9710"): five reels of four, twenty fixed lines,
/// three Mascot Wilds that fill reels 1, 3 and 5 — Maple multiplies, Zayu pays a hot bonus in total bets, Clutch scatters sub
/// wilds — a scatter bar of five points in the paid game, seven free spins on two Scatters, and one jackpot a bet level that the
/// three Mascots pop when they stand at the top together. The rules alone: no clock, no I/O, no randomness of its own
/// (CLAUDE.md §8). The rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md; the wire comes with
/// the frames.
/// </summary>
public sealed class PitchRhythmGame : ICc30Slot
{
    public const short Gid = 631;

    /// <summary>
    /// The coins of the ten bet levels. One coin is a twentieth of a spin, so a spin costs 1,000 · 2,000 · 5,000 · 10,000 ·
    /// 20,000 · 50,000 · 100,000 · 200,000 · 500,000 · 1,000,000. The recorded frames prove the seventh: <c>bId</c> "70" with
    /// <c>iCa</c> 300,000 for Zayu's three total bets, and a three of the "Q" — one coin — paying 5,000 before its ×3.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [CoinsASpin], firstExtraKey: 0);

    /// <summary>
    /// One GRAND a bet level, each seeded at 10,000 coins of its own level and fed 1 % of the spins staked at it: the client
    /// reads ten keys, <c>9710_1_GRAND</c> … <c>9710_a_GRAND</c>, whose trial figures are 10,000 coins of their level to the
    /// coin (GameConfig9710.ts:76-85 DEFAULT_TRIAL_JACKPOT.VND). The family's default, one pool a level, is therefore kept.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9710";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>
    /// Trial play opens on an empty scatter bar at every bet level, which is where a level with no carry starts: the client
    /// draws the bar from what the frames tell it, and the first trial spin collects its first point as a real one would.
    /// </summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="PitchRhythmOrders"/>); every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(PitchRhythmOrders.Jackpot, JackpotTier.Grand),
        new(PitchRhythmOrders.FreeGame, null),
        new(PitchRhythmOrders.Nothing, null),
    ];

    /// <summary>The points a player carries on the scatter bar of a bet level; 0 for a level they have not played.</summary>
    public static int BarOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        if (carries.Of(betLevel) is not { } carry)
        {
            return 0;
        }

        var bar = (JsonSerializer.Deserialize<PitchRhythmCarry>(carry, Json) ?? throw new InvalidOperationException("A carry of Nhịp Điệu Sân Cỏ that is empty.")).Bar;
        return bar is >= 0 and < PitchRhythmSpin.BarFull
            ? bar
            : throw new InvalidOperationException($"A scatter bar of {bar} points: a bar holds 0 to {PitchRhythmSpin.BarFull - 1}, the fifth spending it at once.");
    }

    /// <summary>Every order fits every bet: each level plays for its own pool, and each may be ordered to pop it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            PitchRhythmOrders.Jackpot => order.Tier == JackpotTier.Grand,
            PitchRhythmOrders.FreeGame or PitchRhythmOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The grid of the paid spin or of a free spin: the twenty cells, the cells the lines paid on, and where Clutch's sub wilds landed.</summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        var spin = step.Spin;
        // No marks: the family's mark is a sub-symbol a cell wears while KEEPING its own (the Witcher's medallion), and this
        // version has nothing of the kind — Clutch's sub wilds REPLACE the cell they land on, so Matrix already shows them as
        // SubWild and a badge would only draw the same picture twice. Where they landed is spin.SubWilds, kept in the step.
        return new Cc30SlotGrid(Reels, Rows, spin.Matrix, Lines.Lit(spin.Wins), [], spin.Free);
    }

    /// <summary>
    /// The paid spin that opens a session: the player's scatter bar of this bet level is read here, in the spin's own
    /// transaction, and the step writes it back — so points collected cheaply can never be spent on a dearer spin.
    /// </summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Nhịp Điệu Sân Cỏ.", nameof(bet));
        }

        var bar = BarOf(carries, bet.BetLevel);
        PitchRhythmSpin spin;
        OutcomeSource source;
        var forced = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                PitchRhythmOrders.Jackpot or PitchRhythmOrders.FreeGame => PitchRhythmSpin.DrawFreeGame(random),
                _ => PitchRhythmSpin.DrawBlank(random),
            };
            forced = order.Kind == PitchRhythmOrders.Jackpot;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = PitchRhythmSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = PitchRhythmSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, bar, forced, source, random);
    }

    /// <summary>
    /// The session a paid spin opens, the scatter bar settled: a spin that opens the free round does not feed the bar — its
    /// Scatters went to the round — and a spin whose Scatter fills the bar spends it at once on a Mascot Wild the spin did not
    /// draw, which then works at the level that one Scatter gives it (Info_3.png). Public for the tests of recorded sessions.
    /// </summary>
    public static Cc30SlotStep Opened(CoinBet bet, PitchRhythmSpin spin, int bar, bool forced, OutcomeSource source, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        // A paid spin that feeds the bar shows one Scatter at most — two open the free round instead — so the bar the frame tells
        // reaches the fifth point and never passes it.
        var barShown = spin.OpensFreeGame ? bar : checked(bar + spin.Scatters);
        var spent = barShown >= PitchRhythmSpin.BarFull;
        if (spent && PitchRhythmReels.DrawGift(spin.Expanded, random) is { } gift)
        {
            spin = PitchRhythmSpin.ReadDrawn(PitchRhythmReels.Fill(spin.Expanded, gift), MascotLevels.Start, free: false, random);
        }

        var barAfter = spent ? barShown - PitchRhythmSpin.BarFull : barShown;

        var free = spin.OpensFreeGame ? PitchRhythmSpin.FreeSpins : 0;
        var session = new PitchRhythmSession(
            bet.BetLevel,
            bet.ExtraLevel,
            free > 0 ? PitchRhythmPhase.FreeGame : PitchRhythmPhase.Finished,
            spin,
            barShown,
            free,
            free,
            MascotLevels.Start,
            0,
            forced && free > 0,
            null);
        return Step(
            bet.Pay(spin.WonCoins),
            null,
            new PitchRhythmShown(PlayCommand.NormalSpin, spin, session),
            source,
            barAfter == bar ? null : JsonSerializer.Serialize(new PitchRhythmCarry(barAfter), Json),
            forced && free == 0);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (session.Phase != PitchRhythmPhase.FreeGame || command != PlayCommand.FreeSpin)
        {
            return null;
        }

        return FreeSpun(
            session,
            session.Forced ? PitchRhythmSpin.DrawFreeClimb(random, session.Levels) : PitchRhythmSpin.DrawFree(random, session.Levels));
    }

    /// <summary>
    /// A free spin's step on an open session: two Scatters add two spins, and the jackpot the three Mascots pop ends the round
    /// at once — whatever spins were left are dropped (Info_5.png). Public for the tests of recorded sessions.
    /// </summary>
    public static Cc30SlotStep FreeSpun(PitchRhythmSession session, PitchRhythmSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A free spin, not the paid one.", nameof(spin));
        }

        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Nhịp Điệu Sân Cỏ.");
        var left = session.FreeLeft - 1;
        var total = session.FreeTotal;
        if (spin.Retriggers)
        {
            left += PitchRhythmSpin.Retrigger;
            total += PitchRhythmSpin.Retrigger;
        }

        if (spin.PopsJackpot)
        {
            left = 0;
        }

        var after = session with
        {
            Phase = left > 0 ? PitchRhythmPhase.FreeGame : PitchRhythmPhase.Finished,
            FreeLeft = left,
            FreeTotal = total,
            Levels = spin.Levels,
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
            LastFree = spin,
        };
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(bet.Pay(spin.WonCoins), pop, new PitchRhythmShown(PlayCommand.FreeSpin, spin, after), OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static PitchRhythmSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<PitchRhythmSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Nhịp Điệu Sân Cỏ that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static PitchRhythmShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<PitchRhythmShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Nhịp Điệu Sân Cỏ that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, PitchRhythmShown shown, OutcomeSource source, string? carry = null, bool orderWaits = false) =>
        new(
            won,
            pop,
            shown.After.Phase == PitchRhythmPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry,
            orderWaits);
}

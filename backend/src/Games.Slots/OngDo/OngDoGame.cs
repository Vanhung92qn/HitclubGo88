using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.OngDo;

/// <summary>Where an Ông Đồ session stands: what it waits for.</summary>
public enum OngDoPhase : short
{
    Finished = 0,

    /// <summary>A free game: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,
}

/// <summary>
/// What a player carries of one bet level of Ông Đồ (<c>game.cc30_slot_carry</c>, docs/THIET-KE-SLOT-CC30.md §16.3): the level's
/// ribbon, which only that level's paid spins slide, and whatever the level's next paid spin owes an operator's order.
/// </summary>
/// <param name="Roll">The level's ribbon as its last paid spin, or the free game after it, left it.</param>
/// <param name="Primed">A free game the level's next paid spin opens; null for none.</param>
public sealed record OngDoCarry(BonusRoll Roll, OngDoPrimed? Primed)
{
    /// <summary>A level the player never played.</summary>
    public static OngDoCarry Starting { get; } = new(BonusRoll.Starting, null);
}

/// <summary>
/// What an order planted on a level (OD6, Cách A): no gold lay where the next spin's Scatter could take it, so the order sent one into
/// the ribbon at cell 6 — a cell nobody had seen. The level's next paid spin slides it over reel 5, whose Scatter takes it.
/// </summary>
/// <param name="Tier">The jackpot the free game pops; null for a free game alone.</param>
public sealed record OngDoPrimed(JackpotTier? Tier);

/// <summary>An Ông Đồ play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level: the level whose ribbon its paid spin slid.</param>
/// <param name="Rolls">Every bet level's paid ribbon after the step, level 1 first: what the frame's <c>abro</c> tells (§18.3).</param>
/// <param name="Matrix">The cells of the session's last spin: what a join that resumes the session shows on the reels.</param>
/// <param name="Free">The free game in play, or the one the step finished; null for a session that opened none.</param>
public sealed record OngDoSession(int BetLevel, OngDoPhase Phase, IReadOnlyList<BonusRoll> Rolls, IReadOnlyList<short> Matrix, OngDoFreeGame? Free);

/// <summary>What one step of an Ông Đồ session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Spin">The step's spin: the paid spin, or a free one.</param>
/// <param name="NextRoll">
/// <c>nxbro</c>: the free game's fresh ribbon, at the paid spin that opens it; the level's paid ribbon after it, at its last free
/// spin (OD5); null otherwise.
/// </param>
/// <param name="After">The session after the step: its paid ribbons, its free game.</param>
public sealed record OngDoShown(PlayCommand Command, OngDoSpin Spin, BonusRoll? NextRoll, OngDoSession After);

/// <summary>The kinds of an operator's order for an Ông Đồ paid spin (docs/THIET-KE-SLOT-CC30.md §16.2 OD6).</summary>
public static class OngDoOrders
{
    /// <summary>
    /// A free game; with a tier (MAJOR "Hũ Lộc", GRAND "Hũ Tài"), the free game pops it. A gold the next spin's Scatter can take
    /// (sliding over reel 1, 3 or 5) is taken at once; with none, the order sends one in, and the level's next spin takes it.
    /// </summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing and takes nothing.</summary>
    public const short Nothing = 2;
}

/// <summary>
/// Ông Đồ (gid 418, the client's ONGDO; bundle cc30-ongdo-9932, service "9932"): five reels of three, 243 ways, and the ribbon of
/// seven cells over the reels that slides a cell a spin — its words pay when a Scatter takes them, its golds open the free game, and
/// the words taken in one spin gather the two jackpots of each bet level. Each bet level has its own ribbon, carried from session to
/// session. Wire: docs/HOP-DONG-SLOT-CC30.md §18; rules as approved: docs/THIET-KE-SLOT-CC30.md §16.
/// </summary>
public sealed class OngDoGame : ICc30Slot
{
    public const short Gid = 418;

    /// <summary>
    /// The eight bets, by total: 1,000 … 1,000,000 (BETS, Config9932.ts:28-37); a coin is a fiftieth of the total (TOTAL_BET_CREDIT
    /// 50, Config9932.ts:42), and the one extra level, keyed 0, is the 50 coins (EXTRA_BETS {0: 1}, Config9932.ts:38-41).
    /// </summary>
    public static readonly BetLadder Ladder = new([20, 100, 200, 500, 1_000, 2_000, 5_000, 20_000], [50], firstExtraKey: 0);

    /// <summary>
    /// Hũ Lộc (MAJOR) and Hũ Tài (GRAND) of each bet: seeds of 200 and 2,000 bets (DEFAULT_TRIAL_JACKPOT, Config9932.ts:44-61), fed
    /// 0.5% and 1% of every paid spin's bet (TutorialData9932.json trialJpl: +1,250 and +2,500 a spin of 250,000).
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Major, 10_000, 50),
        (JackpotTier.Grand, 100_000, 100),
    ]);

    // The reels a paid spin's Scatter takes a cell over.
    private static readonly int[] OpenReels = [1, 3, 5];

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9932";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>
    /// The client's trial ribbons of every level (DEFAULT_TRIAL_BONUSROLL, Config9932.ts:193): what it shows as it enters trial play
    /// (UIManager9932.ts:113-123), and so what trial play starts from.
    /// </summary>
    public const string TrialRibbons =
        "10:X100;T100;T100;U100;U100;U100;U300,20:X100;T100;T100;U100;U100;U100;U300,30:X100;T100;T100;U100;U100;U100;U300,"
        + "40:X100;T100;T100;U100;U100;U100;U300,50:X100;T100;T100;U100;U100;U100;U300,60:X100;T100;T100;U100;U100;U100;U300,"
        + "70:Z100;F;T100;X200;Y500;Z200;U200,80:H;Y100;Z100;U100;Y300;Y100;V100";

    public Cc30SlotCarries TrialCarries { get; } = new(TrialRibbons.Split(',').ToDictionary(
        level => level[0] - '0',
        level => Write(new OngDoCarry(BonusRoll.Parse(level[(level.IndexOf(':', StringComparison.Ordinal) + 1)..]), null))));

    /// <summary>
    /// Whether an order can be laid on a paid spin of this bet: a kind of Ông Đồ, with a tier Ông Đồ pops — and not on a level whose next
    /// spin an order already promised a free game (the order waits for the spin after).
    /// </summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet, Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(carries);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet || CarryOf(carries, bet.BetLevel).Primed is not null)
        {
            return false;
        }

        return order.Kind switch
        {
            OngDoOrders.FreeGame => order.Tier is null or JackpotTier.Major or JackpotTier.Grand,
            OngDoOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>
    /// The paid spin of a bet level: it slides that level's ribbon (a cell drawn, or the gold an order sends in), stops the reels and
    /// reads them. What a level's next spin owes an order comes first, then an order, then the auto-lose, then the plain draw.
    /// </summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Ông Đồ.", nameof(bet));
        }

        var carry = CarryOf(carries, bet.BetLevel);
        var before = carry.Roll;
        OngDoSpin spin;
        OutcomeSource source;
        JackpotTier? jackpot = null;
        OngDoPrimed? primed = null;
        if (carry.Primed is { } promised)
        {
            // Before any order or the auto-lose: the gold the player was sent is taken, as the order promised (Fits holds orders back).
            if (levers.Order is not null)
            {
                throw new InvalidOperationException($"Bet level {bet.BetLevel} owes a free game: its next spin takes no order.");
            }

            if (!before[BonusRoll.Length - 1].IsGold)
            {
                throw new InvalidOperationException($"Bet level {bet.BetLevel} owes a free game, and its cell 6 is no gold: {before}.");
            }

            // The gold sent in at cell 6 slides over reel 5: its Scatter takes it.
            var roll = before.Slide(OngDoSpin.DrawEntering(free: false, random));
            spin = OngDoSpin.Read(OngDoSpin.DrawCells(free: false, [5], random), roll, free: false);
            source = OutcomeSource.Forced;
            jackpot = promised.Tier;
        }
        else if (levers.Order is { } order)
        {
            if (!Fits(order, bet, carries))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            if (order.Kind == OngDoOrders.Nothing)
            {
                spin = OngDoSpin.DrawBlank(before.Slide(OngDoSpin.DrawEntering(free: false, random)), free: false, random);
            }
            else
            {
                // Cells 2, 4 and 6 slide over reels 1, 3 and 5: a gold among them, seen already, is taken at once.
                int[] golds = [.. OpenReels.Where(reel => before[reel + 1].IsGold)];
                if (golds.Length > 0)
                {
                    var roll = before.Slide(OngDoSpin.DrawEntering(free: false, random));
                    var reel = golds[random.NextBelow(golds.Length)];
                    spin = OngDoSpin.Read(OngDoSpin.DrawCells(free: false, [reel], random), roll, free: false);
                    jackpot = order.Tier;
                }
                else
                {
                    var gold = Glyphs.Golds[random.NextBelow(Glyphs.Golds.Count)];
                    var roll = before.Slide(BonusCell.Gold(gold));
                    spin = OngDoSpin.Read(OngDoSpin.DrawCells(free: false, null, random), roll, free: false);
                    primed = new OngDoPrimed(order.Tier);
                }
            }
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = OngDoSpin.DrawBlank(before.Slide(OngDoSpin.DrawEntering(free: false, random)), free: false, random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = OngDoSpin.Draw(before, free: false, random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, RollsOf(carries), spin, jackpot, primed, source, random);
    }

    /// <summary>
    /// The session a paid spin opens: the free game its golds open (fresh, or with an order's jackpot in it), and what the level
    /// carries on. Public for the tests of the recorded sessions.
    /// </summary>
    /// <param name="rolls">Every bet level's paid ribbon before the spin, level 1 first.</param>
    /// <param name="jackpot">The jackpot an order has the free game pop; null for a free game as drawn.</param>
    /// <param name="primed">What the level's next spin owes the order this spin planted; null for nothing.</param>
    public static Cc30SlotStep Opened(
        CoinBet bet, IReadOnlyList<BonusRoll> rolls, OngDoSpin spin, JackpotTier? jackpot, OngDoPrimed? primed, OutcomeSource source, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(rolls);
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Free || rolls.Count != Ladder.Coins.Count)
        {
            throw new ArgumentException("A paid spin, and every bet level's ribbon.");
        }

        if (jackpot is not null && spin.Golds == 0)
        {
            throw new InvalidOperationException("An order's jackpot comes with the free game.");
        }

        OngDoFreeGame? free = null;
        if (spin.Golds > 0)
        {
            free = jackpot is { } tier ? FreeGame.OpenWith(spin.FreeSpinsWon, tier, random) : FreeGame.Open(spin.FreeSpinsWon, random);
        }

        var after = new OngDoSession(bet.BetLevel, free is null ? OngDoPhase.Finished : OngDoPhase.FreeGame, With(rolls, bet.BetLevel, spin.Roll), spin.Matrix, free);
        var shown = new OngDoShown(PlayCommand.NormalSpin, spin, free?.Roll, after);
        return Step(bet.Pay(spin.WonCoins), spin.Jackpot, shown, source, new OngDoCarry(spin.Roll, primed));
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (session.Phase != OngDoPhase.FreeGame || command != PlayCommand.FreeSpin || argument != 0)
        {
            return null;
        }

        return Played(session, FreeGame.Spin(session.Free!, random), random);
    }

    /// <summary>
    /// The step a free spin makes of the session. At its last spin the level's paid ribbon is a fresh one (OD5), drawn here, which the
    /// level carries on. Public for the tests of the recorded sessions.
    /// </summary>
    public static Cc30SlotStep Played(OngDoSession session, FreeSpinPlayed played, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(played);
        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Ông Đồ.");
        var rolls = session.Rolls;
        BonusRoll? next = null;
        OngDoCarry? carry = null;
        if (played.After.Left == 0)
        {
            next = OngDoSpin.DrawRoll(free: false, random);
            rolls = With(rolls, session.BetLevel, next);
            carry = new OngDoCarry(next, null);
        }

        var after = new OngDoSession(session.BetLevel, next is null ? OngDoPhase.FreeGame : OngDoPhase.Finished, rolls, played.Spin.Matrix, played.After);
        var shown = new OngDoShown(PlayCommand.FreeSpin, played.Spin, next, after);
        return Step(bet.Pay(played.Spin.WonCoins), played.Spin.Jackpot, shown, OutcomeSource.Drawn, carry);
    }

    /// <summary>What a player carries of a bet level: the level as it starts when they carry nothing of it.</summary>
    public static OngDoCarry CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return carries.Of(betLevel) is { } carry
            ? JsonSerializer.Deserialize<OngDoCarry>(carry, Json) ?? throw new InvalidOperationException($"Bet level {betLevel} carries nothing readable.")
            : OngDoCarry.Starting;
    }

    /// <summary>Every bet level's paid ribbon, level 1 first.</summary>
    public static IReadOnlyList<BonusRoll> RollsOf(Cc30SlotCarries carries) =>
        [.. Enumerable.Range(1, Ladder.Coins.Count).Select(level => CarryOf(carries, level).Roll)];

    /// <summary>What a level carries, as a step's <see cref="Cc30SlotStep.Carry"/> holds it.</summary>
    public static string Write(OngDoCarry carry) => JsonSerializer.Serialize(carry, Json);

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static OngDoSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<OngDoSession>(state, Json) ?? throw new InvalidOperationException("An Ông Đồ session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static OngDoShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<OngDoShown>(shown, Json) ?? throw new InvalidOperationException("An Ông Đồ step that shows nothing.");
    }

    private static BonusRoll[] With(IReadOnlyList<BonusRoll> rolls, int betLevel, BonusRoll roll)
    {
        var all = rolls.ToArray();
        all[betLevel - 1] = roll;
        return all;
    }

    private static Cc30SlotStep Step(long won, JackpotTier? jackpot, OngDoShown shown, OutcomeSource source, OngDoCarry? carry) =>
        new(
            won,
            jackpot is { } tier ? new JackpotPop(tier, 0) : null,
            shown.After.Phase == OngDoPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry is null ? null : Write(carry));
}

using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Games.Slots.GuardianLions;

/// <summary>Where a session of Sư Tử Hộ Vệ stands: what it waits for.</summary>
public enum GuardianLionsPhase : short
{
    Finished = 0,

    /// <summary>The last spin paid and the board can still grow: waiting for a respin (<c>rg</c>).</summary>
    Respin = 1,

    /// <summary>The lion collected five Scatters or more: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// A session of Sư Tử Hộ Vệ between its steps.
/// </summary>
/// <param name="Last">The spin played last: what a resumed session shows again.</param>
/// <param name="RowSize">How many rows the NEXT respin shows; the board grows by one on each.</param>
/// <param name="Collected">
/// What the lion on the left holds (the client's <c>tScC</c>): every Scatter the paid chain showed while it runs, and then,
/// from the free round's first spin, every Scatter of the round — the lion is emptied as the round opens.
/// </param>
/// <param name="FreeOwed">A spin of the paid chain showed five Scatters or more, so the free round opens when the chain ends.</param>
/// <param name="FreeWonCoins">What the free spins have paid so far, without the jackpot: the client's <c>fa</c>.</param>
/// <param name="Popped">The lion has poured the GRAND out; it collects no more Scatters and the round plays its remaining spins.</param>
/// <param name="Forced">An operator ordered the jackpot: every free spin of this round draws Scatters until the lion is full.</param>
/// <param name="Silent">
/// Auto-lose took this bought spin (<see cref="GuardianLionsGame.BoughtLevel"/>): the round it paid for opens and plays, but
/// every free spin of it shows nothing — no pay, no Scatter, so no spin added and no GRAND. 🔴 Server-side only: it is written
/// in the session's state, and no frame of the client carries it, because the client must see an ordinary round.
/// </param>
public sealed record GuardianLionsSession(
    int BetLevel,
    int ExtraLevel,
    GuardianLionsPhase Phase,
    GuardianLionsSpin Last,
    int RowSize,
    int Collected,
    bool FreeOwed,
    int FreeLeft,
    int FreeTotal,
    long FreeWonCoins,
    bool Popped,
    bool Forced,
    bool Silent = false);

/// <summary>What one step shows: the spin it played and the session after it. The frame is built from this alone.</summary>
public sealed record GuardianLionsShown(PlayCommand Command, GuardianLionsSpin Spin, GuardianLionsSession After);

/// <summary>The kinds of an operator's order for a paid spin of Sư Tử Hộ Vệ (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class GuardianLionsOrders
{
    /// <summary>The jackpot: the paid spin opens the free round, and every free spin of it draws Scatters until the lion holds twenty and pours the GRAND out.</summary>
    public const short Jackpot = 1;

    /// <summary>Five Scatters: the free round opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and collects nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Sư Tử Hộ Vệ (gid 634, the client's bundle ktek_slotv3_9775, service "9775"): six reels of eight, of which the paid spin
/// shows the bottom four and forty lines; neighbouring reels merge into GigaBlox blocks that show one symbol; a paying spin
/// wins a respin that grows the board by a row and the lines by fifteen, up to eight rows and a hundred lines; five Scatters
/// open a free round of as many spins as the lion collected, where every spin wears a panel multiplier that climbs 2 · 3 · 5 ·
/// 10 with the Scatters collected; and twenty Scatters pour out the GRAND of the bet level. The rules alone: no clock, no I/O,
/// no randomness of its own (CLAUDE.md §8). The rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md; the wire comes with the frames.
/// </summary>
public sealed class GuardianLionsGame : ICc30Slot
{
    public const short Gid = 634;

    /// <summary>
    /// The coins of the thirteen bet levels — the client reads thirteen jackpot keys, <c>9775_1_GRAND</c> … <c>9775_d_GRAND</c>
    /// (hitclub.capturedLobby.json <c>mucCuocJackpots</c> carries "a" … "d" among them). One coin is a fortieth of a spin, so a
    /// spin costs 1,000 · 2,000 · 3,000 · 5,000 · 10,000 · 20,000 · 30,000 · 50,000 · 100,000 · 200,000 · 300,000 · 500,000 ·
    /// 1,000,000. The recorded frames prove the fourth: <c>bId</c> "40" with a board turned entirely Wild paying 25,000,000,
    /// which is 100 lines × 200 coins × ×10 at a coin of 125 (_frompack/TutorialData9775_VND.json, frame 15).
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [25, 50, 75, 125, 250, 500, 750, 1_250, 2_500, 5_000, 7_500, 12_500, 25_000], [CoinsASpin, BoughtCoins], firstExtraKey: 0);

    /// <summary>
    /// The extra level of a BOUGHT spin, the one the Buy Feature button stakes: the client keys the ordinary spin "0"
    /// (GameConfig9775.ts:573 DEFAULT_EXTRA_BET) and the purchase "1" (T259/BuyFeatureConfig.ts PREFIX_EXTRA_BET), and sends an
    /// ordinary spin command whose <c>bId</c> joins the two keys - "41" at the fourth bet level (L:5375-5393
    /// makeScriptBuyFeatureSpin, :9838 sendBuyFeatureSpin is triggerSpinRequest). There is no command of its own.
    /// </summary>
    public const int BoughtLevel = 1;

    /// <summary>
    /// What a bought spin costs: 360 coins, nine ordinary spins. A bought spin opens the free round the game opens by itself
    /// (<see cref="GuardianLionsSpin.DrawBought"/>), and that round, with the paid spin's own lines and the respins it earns,
    /// returns 333.5 coins and pops the GRAND once in 8,300 purchases; at 360 coins staked, of which a hundredth feeds the
    /// pool, the purchase returns 95.0 % (docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md section 5,
    /// GuardianLionsRtpTests.A_bought_round_returns_94_5_to_95_5_percent).
    /// </summary>
    public const int BoughtCoins = 9 * CoinsASpin;

    /// <summary>
    /// One GRAND a bet level, each seeded at a thousand spins of its own level and fed one per cent of what is staked at it.
    /// The recordings prove both numbers: <c>bId</c> "40" seeds 5,000,000 against a spin of 5,000 VND and 2,000 against the same
    /// level's 2.00 USD — 40,000 coins either way — and the recorded trial pool of that one level stands at 5,000,050, fifty over
    /// its seed, because the session's own spin of 5,000 has fed it (TutorialData9775_VND.json, <c>tJ</c>).
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 1_000 * CoinsASpin, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9775";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>A session of this version carries nothing to the next: the lion is emptied with the round it belongs to.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="GuardianLionsOrders"/>); every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(GuardianLionsOrders.Jackpot, JackpotTier.Grand),
        new(GuardianLionsOrders.FreeGame, null),
        new(GuardianLionsOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: each level plays for its own pool, and each may be ordered to pop it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            GuardianLionsOrders.Jackpot => order.Tier == JackpotTier.Grand,
            GuardianLionsOrders.FreeGame => order.Tier is null,

            // A bought spin has paid for the round before it is drawn, so an order that would take it away does not fit one.
            // It waits for an ordinary spin instead of being spent on a spin that cannot carry it out (ICc30Slot.Fits).
            GuardianLionsOrders.Nothing => order.Tier is null && bet.ExtraLevel != BoughtLevel,
            _ => false,
        };
    }

    /// <summary>
    /// The board the step showed, and only that: the bottom rows the player saw, not the eight the wire carries. A short board
    /// is a grid of its own height, so an operator's page draws the four rows of a paid spin and the eight of a free spin
    /// without ever showing a row the player could not see.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var spin = ReadShown(shown).Spin;
        var rowSize = spin.RowSize;
        var first = FirstSeenRow(rowSize);
        var seen = new short[Reels * rowSize];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < rowSize; row++)
            {
                seen[(reel * rowSize) + row] = spin.Cells[(reel * Rows) + first + row];
            }
        }

        return new Cc30SlotGrid(Reels, rowSize, seen, [.. LinesOf(rowSize).Lit(spin.Wins).Select(Moved)], [.. spin.Badges.Select(Moved)], spin.Free);

        int Moved(int cell) => ((cell / Rows) * rowSize) + (cell % Rows) - first;
    }

    /// <summary>The paid spin that opens a session: four rows, forty lines, and the chain of respins it may earn.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Sư Tử Hộ Vệ.", nameof(bet));
        }

        GuardianLionsSpin spin;
        OutcomeSource source;
        var forced = false;
        var silent = false;
        var bought = bet.ExtraLevel == BoughtLevel;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                GuardianLionsOrders.Jackpot or GuardianLionsOrders.FreeGame => GuardianLionsSpin.DrawFreeGame(random),
                _ => GuardianLionsSpin.DrawBlank(random),
            };
            forced = order.Kind == GuardianLionsOrders.Jackpot;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            // Auto-lose reads a bought spin too, but it cannot take away the round the spin has already paid for: the round
            // opens and the session is SILENT, so every free spin of it shows nothing. An ordinary spin is simply blank.
            spin = bought ? GuardianLionsSpin.DrawBought(random) : GuardianLionsSpin.DrawBlank(random);
            silent = bought;
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = bought ? GuardianLionsSpin.DrawBought(random) : GuardianLionsSpin.Draw(random, ShortBoard);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, forced, source, silent);
    }

    /// <summary>The session a paid spin opens. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, GuardianLionsSpin spin, bool forced, OutcomeSource source, bool silent = false)
    {
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Free || spin.RowSize != ShortBoard)
        {
            throw new ArgumentException("A paid spin shows the short board.", nameof(spin));
        }

        var session = Chained(
            new GuardianLionsSession(bet.BetLevel, bet.ExtraLevel, GuardianLionsPhase.Finished, spin, ShortBoard, 0, false, 0, 0, 0, false, forced, silent),
            spin);
        return Step(bet.Pay(spin.WonCoins), null, new GuardianLionsShown(PlayCommand.NormalSpin, spin, session), source, forced && session.Phase == GuardianLionsPhase.Finished);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Sư Tử Hộ Vệ.");
        if (session.Phase == GuardianLionsPhase.Respin && command == PlayCommand.Respin)
        {
            // A silent round is silent throughout: its respin shows nothing, which ends the chain, and the free round it
            // bought then plays its spins out showing nothing either.
            var spin = session.Silent
                ? GuardianLionsSpin.DrawBlank(random, session.RowSize)
                : GuardianLionsSpin.Draw(random, session.RowSize);
            var after = Chained(session, spin);
            return Step(bet.Pay(spin.WonCoins), null, new GuardianLionsShown(PlayCommand.Respin, spin, after), OutcomeSource.Drawn);
        }

        if (session.Phase == GuardianLionsPhase.FreeGame && command == PlayCommand.FreeSpin)
        {
            return FreeSpun(session, DrawFree(session, random));
        }

        return null;
    }

    /// <summary>
    /// A free spin's draw of a session: an ordered jackpot draws until the lion takes at least one more Scatter, so the round
    /// cannot end before the lion is full — every such spin adds a free spin as well as a Scatter.
    /// </summary>
    public static GuardianLionsSpin DrawFree(GuardianLionsSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        if (session.Silent)
        {
            return GuardianLionsSpin.DrawFreeBlank(random, session.Collected);
        }

        if (!session.Forced || session.Popped)
        {
            return GuardianLionsSpin.DrawFree(random, session.Collected);
        }

        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = GuardianLionsSpin.DrawFree(random, session.Collected, scatters: true);
            if (spin.Scatters > 0)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No free spin of Sư Tử Hộ Vệ that shows a Scatter in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>A free spin's step on an open session: its Scatters add that many spins and fill the lion, which pours the GRAND out at twenty. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeSpun(GuardianLionsSession session, GuardianLionsSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A free spin, not a spin of the paid chain.", nameof(spin));
        }

        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Sư Tử Hộ Vệ.");
        var collected = checked(session.Collected + spin.Scatters);
        var left = session.FreeLeft - 1 + spin.Scatters;
        var pops = !session.Popped && collected >= GuardianLionsSpin.ScattersForJackpot;
        var after = session with
        {
            Phase = left > 0 ? GuardianLionsPhase.FreeGame : GuardianLionsPhase.Finished,
            Last = spin,
            Collected = collected,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + spin.Scatters,
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
            Popped = session.Popped || pops,
        };
        return Step(
            bet.Pay(spin.WonCoins),
            pops ? new JackpotPop(JackpotTier.Grand, 0) : null,
            new GuardianLionsShown(PlayCommand.FreeSpin, spin, after),
            OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static GuardianLionsSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<GuardianLionsSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Sư Tử Hộ Vệ that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static GuardianLionsShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<GuardianLionsShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Sư Tử Hộ Vệ that shows nothing.");
    }

    /// <summary>
    /// The session after a spin of the paid chain: the lion takes this spin's Scatters, a paying spin that can still grow the
    /// board earns one more respin, and when the chain ends the free round opens on every Scatter the lion took — the lion is
    /// then emptied, because the round fills it again towards the GRAND (Info_4.png, Info_6.png).
    /// </summary>
    private static GuardianLionsSession Chained(GuardianLionsSession session, GuardianLionsSpin spin)
    {
        var collected = checked(session.Collected + spin.Scatters);
        var owed = session.FreeOwed || spin.Scatters >= GuardianLionsSpin.ScattersForFreeGame;
        if (spin.EarnsRespin)
        {
            return session with
            {
                Phase = GuardianLionsPhase.Respin,
                Last = spin,
                RowSize = spin.RowSize + 1,
                Collected = collected,
                FreeOwed = owed,
            };
        }

        return session with
        {
            Phase = owed ? GuardianLionsPhase.FreeGame : GuardianLionsPhase.Finished,
            Last = spin,
            RowSize = spin.RowSize,
            Collected = owed ? 0 : collected,
            FreeOwed = owed,
            FreeLeft = owed ? collected : 0,
            FreeTotal = owed ? collected : 0,
        };
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, GuardianLionsShown shown, OutcomeSource source, bool orderWaits = false) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                GuardianLionsPhase.Respin => PlayCommand.Respin,
                GuardianLionsPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            null,
            orderWaits);
}

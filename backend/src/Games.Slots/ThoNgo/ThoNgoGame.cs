using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.ThoNgo;

/// <summary>Where a session of Thỏ Ngố stands: what it waits for.</summary>
public enum ThoNgoPhase : short
{
    Finished = 0,

    /// <summary>Three Scatters: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,
}

/// <summary>
/// What a player carries of a bet level from one session to the next: the paid game's gift boxes, WILD columns and sticky
/// mooncakes (the client's <c>gp</c> field of the join, which it keeps per <c>betId</c>).
/// </summary>
/// <param name="Board">The paid game's board as the session left it.</param>
/// <param name="Cells">
/// The grid the paid spin stopped on, which the client draws the carried columns and mooncakes from: it reads its stored
/// <c>matrix</c> for the cells that show a wild and pairs each with the spins it has left
/// (BaseDirectorModule9697.ts:162 → GameDataStore9697.getWildInfos). Without it a player coming back to the level sees a bare
/// grid under a box they watched fill.
/// </param>
/// <param name="Multipliers">
/// What each reel's WILD column multiplied by on that grid, 0 for a reel with none: the number the client reads after the "K"
/// of a cell. Kept beside the cells because it belongs to the spin, not to <paramref name="Board"/> — a column that expired
/// with that spin is still on the grid the player last saw.
/// </param>
public sealed record ThoNgoCarry(ThoNgoBoard Board, IReadOnlyList<short> Cells, IReadOnlyList<int> Multipliers);

/// <summary>A session of Thỏ Ngố between its steps: the paid spin it opened with, and the free round in play.</summary>
/// <param name="Paid">The paid spin: what a resumed session shows again, and whose <see cref="ThoNgoSpin.After"/> is the paid game's board.</param>
/// <param name="LuckyReel">The reel of the free round's Lucky Box (the client's <c>grp</c>); −1 while no round is open.</param>
/// <param name="FreeWon">What the free spins have paid into the wallet so far, the jackpot apart: the client's <c>fa</c>.</param>
/// <param name="Maxed">The free round reached ten thousand total bets and ended on the spot (Info_3.png).</param>
/// <param name="Forced">An operator ordered the jackpot: every free spin of this round throws its mooncakes at the Lucky Box until it fills.</param>
/// <param name="Free">The free round's own board, which starts with an empty gift box under every reel.</param>
/// <param name="LastFree">The free spin played last; null while the round has had none.</param>
public sealed record ThoNgoSession(
    int BetLevel,
    int ExtraLevel,
    ThoNgoPhase Phase,
    ThoNgoSpin Paid,
    int FreeLeft,
    int FreeTotal,
    int LuckyReel,
    long FreeWon,
    bool Maxed,
    bool Forced,
    ThoNgoBoard Free,
    ThoNgoSpin? LastFree);

/// <summary>What one step shows: the spin it played, what of it reached the wallet, and the session after it.</summary>
/// <param name="Credited">What this step paid in, the jackpot apart: the spin's win, cut to what was left under the free round's ceiling (the client's <c>lmW</c> when it cuts).</param>
public sealed record ThoNgoShown(PlayCommand Command, ThoNgoSpin Spin, long Credited, ThoNgoSession After);

/// <summary>The kinds of an operator's order for a paid spin of Thỏ Ngố (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class ThoNgoOrders
{
    /// <summary>
    /// The jackpot: the paid spin opens the free round, and every free spin of it throws the rabbit's mooncakes at the Lucky
    /// Box, which therefore fills on the first of them and pops. The player has to play the round out.
    /// </summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free round opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that throws nothing and lands no Scatter.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Thỏ Ngố — "Bánh Vàng Của Thỏ Ngố" (gid 632, the client's bundle ktek_slotv3_9697, service "9697"): five reels of four,
/// twenty-five fixed lines, a rabbit that throws up to six mooncake WILDs a spin, gift boxes under the reels that fill with
/// the mooncakes sliding off the grid and turn their reel into a WILD column, six free spins on three Scatters, and one
/// jackpot a bet level that the free round's Lucky Box pops when it fills. The rules alone: no clock, no I/O, no randomness of
/// its own (CLAUDE.md §8). The rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-THO-NGO.md; the wire comes with the
/// frames (docs/cong/go88/HOP-DONG-THO-NGO.md).
/// </summary>
public sealed class ThoNgoGame : ICc30Slot
{
    public const short Gid = 632;

    /// <summary>
    /// The coins of the ten bet levels. One coin is a twenty-fifth of a spin, so a spin costs 1,000 · 2,000 · 5,000 · 10,000 ·
    /// 20,000 · 50,000 · 100,000 · 200,000 · 500,000 · 1,000,000. The recorded frames prove the seventh: <c>bId</c> "70" with
    /// a three of the "9" — two coins — paying 8,000, and a Thập Cẩm mooncake paying 50,000 for half of a 100,000 spin.
    /// Every coin is even, which is what makes that half a whole number of the smallest coin.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [40, 80, 200, 400, 800, 2_000, 4_000, 8_000, 20_000, 40_000], [CoinsASpin], firstExtraKey: 0);

    /// <summary>
    /// One GRAND a bet level, each seeded at 12,500 coins of its own level — five hundred total bets — and fed 1 % of the spins
    /// staked at it: the client reads ten keys, <c>9697_1_GRAND</c> … <c>9697_a_GRAND</c>, whose trial figures are 12,500 coins
    /// of their level to the coin (GameConfig9697.ts DEFAULT_TRIAL_JACKPOT.VND, 500,000 at level 1 … 500,000,000 at level 10).
    /// The recorded trial frame proves the share as well: nine pools sit exactly on their seed while <c>9697_7_GRAND</c> reads
    /// 50,001,000, which is the seed and 1 % of the one 100,000 spin that had been played.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 12_500, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9697";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>
    /// Trial play opens with no gift box at any bet level, which is where a level with no carry starts: the recorded trial
    /// session's first frame tells no box at all, and its first spin draws them as a real one would.
    /// </summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="ThoNgoOrders"/>); every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(ThoNgoOrders.Jackpot, JackpotTier.Grand),
        new(ThoNgoOrders.FreeGame, null),
        new(ThoNgoOrders.Nothing, null),
    ];

    /// <summary>The paid game's board the player carries at a bet level; an empty one for a level they have not played.</summary>
    public static ThoNgoBoard BoardOf(Cc30SlotCarries carries, int betLevel) => CarryOf(carries, betLevel)?.Board ?? ThoNgoBoard.Empty;

    /// <summary>What the player carries at a bet level, grid and all; null for a level they have not played.</summary>
    public static ThoNgoCarry? CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        if (carries.Of(betLevel) is not { } carry)
        {
            return null;
        }

        return JsonSerializer.Deserialize<ThoNgoCarry>(carry, Json) ?? throw new InvalidOperationException("A carry of Thỏ Ngố that is empty.");
    }

    /// <summary>Every order fits every bet: each level plays for its own pool, and each may be ordered to pop it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            ThoNgoOrders.Jackpot => order.Tier == JackpotTier.Grand,
            ThoNgoOrders.FreeGame or ThoNgoOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The grid of the paid spin or of a free spin: the twenty cells and the cells the lines paid on.</summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var spin = ReadShown(shown).Spin;
        // No marks: the family's mark is a sub-symbol a cell wears while KEEPING its own (the Witcher's medallion), and a
        // mooncake REPLACES the cell it lands on, so Matrix already shows it. What a cell is worth as a multiplier is not a
        // symbol and has no code of its own; the page draws the grid, and the step's own JSON keeps the rest.
        return new Cc30SlotGrid(Reels, Rows, spin.Matrix, Lit(spin.Wins), [], spin.Free);
    }

    /// <summary>
    /// The paid spin that opens a session: the player's gift boxes of this bet level are read here, in the spin's own
    /// transaction, and the step writes them back — so a box filled at a cheap level can never be cashed at a dear one.
    /// </summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Thỏ Ngố.", nameof(bet));
        }

        var board = BoardOf(carries, bet.BetLevel);
        ThoNgoSpin spin;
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
                ThoNgoOrders.Jackpot or ThoNgoOrders.FreeGame =>
                    ThoNgoSpin.Draw(bet, board, free: false, luckyReel: -1, random, scattersAll: true),
                _ => ThoNgoSpin.DrawNothing(bet, board, free: false, luckyReel: -1, random),
            };
            forced = order.Kind == ThoNgoOrders.Jackpot;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = ThoNgoSpin.DrawNothing(bet, board, free: false, luckyReel: -1, random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = ThoNgoSpin.Draw(bet, board, free: false, luckyReel: -1, random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, board, spin, forced, source, spin.OpensFreeGame ? random.NextBelow(Reels) : -1);
    }

    /// <summary>
    /// The session a paid spin opens: the free round's Lucky Box is drawn as the round opens (Info_4.png), and the paid game's
    /// board is written back to the player's carry. Public for the tests of recorded sessions.
    /// </summary>
    /// <param name="before">The paid game's board the spin started from, so an unchanged one is not written again.</param>
    /// <param name="luckyReel">The reel the round's Lucky Box falls on; −1 when the spin opens no round.</param>
    public static Cc30SlotStep Opened(CoinBet bet, ThoNgoBoard before, ThoNgoSpin spin, bool forced, OutcomeSource source, int luckyReel)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Free)
        {
            throw new ArgumentException("The paid spin, not a free one.", nameof(spin));
        }

        if (spin.OpensFreeGame != luckyReel >= 0)
        {
            throw new ArgumentException("A free round has a Lucky Box, and a spin that opens none has no reel to put one on.", nameof(luckyReel));
        }

        var free = spin.FreeSpinsGiven;
        var session = new ThoNgoSession(
            bet.BetLevel,
            bet.ExtraLevel,
            free > 0 ? ThoNgoPhase.FreeGame : ThoNgoPhase.Finished,
            spin,
            free,
            free,
            luckyReel,
            0,
            false,
            forced && free > 0,
            ThoNgoBoard.FreeRound,
            null);
        var carry = before.IsEmpty && spin.After.IsEmpty
            ? null
            : JsonSerializer.Serialize(new ThoNgoCarry(spin.After, spin.Matrix, spin.Slide.Multipliers), Json);
        return Step(spin.WonMoney, null, new ThoNgoShown(PlayCommand.NormalSpin, spin, spin.WonMoney, session), source, carry, forced && free == 0);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (session.Phase != ThoNgoPhase.FreeGame || command != PlayCommand.FreeSpin)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Thỏ Ngố.");
        return FreeSpun(
            session,
            ThoNgoSpin.Draw(
                bet,
                session.Free,
                free: true,
                session.LuckyReel,
                random,
                fillReel: session.Forced ? session.LuckyReel : -1));
    }

    /// <summary>
    /// A free spin's step on an open session: each WILD column that fills adds a free spin, the Lucky Box's pops the jackpot,
    /// and the round ends the moment what it has paid reaches ten thousand total bets — the jackpot left out of that count,
    /// and the spin that reaches it paid only up to the ceiling (Info_3.png). Public for the tests of recorded sessions.
    /// </summary>
    public static Cc30SlotStep FreeSpun(ThoNgoSession session, ThoNgoSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A free spin, not the paid one.", nameof(spin));
        }

        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Thỏ Ngố.");
        var ceiling = checked((long)ThoNgoSpin.MaxWinTotalBets * bet.TotalBet);
        var credited = Math.Min(spin.WonMoney, ceiling - session.FreeWon);
        var won = checked(session.FreeWon + credited);
        var maxed = won >= ceiling;

        var given = spin.FreeSpinsGiven;
        var left = maxed ? 0 : session.FreeLeft - 1 + given;
        var after = session with
        {
            Phase = left > 0 ? ThoNgoPhase.FreeGame : ThoNgoPhase.Finished,
            FreeLeft = left,
            // The spins a column gave are counted even where the ceiling ends the round before they are played: the recorded
            // last frame tells three of them given and a total of eleven, with none left.
            FreeTotal = session.FreeTotal + given,
            FreeWon = won,
            Maxed = maxed,
            Free = spin.After,
            LastFree = spin,
        };
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(credited, pop, new ThoNgoShown(PlayCommand.FreeSpin, spin, credited, after), OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static ThoNgoSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<ThoNgoSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Thỏ Ngố that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static ThoNgoShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<ThoNgoShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Thỏ Ngố that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, ThoNgoShown shown, OutcomeSource source, string? carry = null, bool orderWaits = false) =>
        new(
            won,
            pop,
            shown.After.Phase == ThoNgoPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry,
            orderWaits);
}

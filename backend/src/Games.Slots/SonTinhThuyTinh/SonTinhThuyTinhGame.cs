using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Games.Slots.SonTinhThuyTinh;

/// <summary>Where a session of Sơn Tinh Thuỷ Tinh stands: what it waits for.</summary>
public enum SonTinhThuyTinhPhase : short
{
    Finished = 0,

    /// <summary>A mini game is open: waiting for a pick (<c>mg</c>). It comes before the free game when one spin opens both.</summary>
    MiniGame = 1,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// A session of Sơn Tinh Thuỷ Tinh as its frames tell it. Everything here may be shown: the chests the player has not opened are
/// not here but in <see cref="SonTinhThuyTinhState"/>, which never leaves the store.
/// </summary>
/// <param name="Matrix">The paid spin's cells, which stay the session's <c>matrix</c> to its last frame.</param>
/// <param name="Wins">The paid spin's lines, the session's <c>payLines</c>.</param>
/// <param name="FreeLeft">Free spins still to play, the client's <c>freeSpinRemain</c>.</param>
/// <param name="FreeTotal">Free spins the session has given in all, retriggers counted: the client's <c>freeSpinCount</c>, which its closing cutscene tells.</param>
/// <param name="FreeMatrix">The last free spin's cells, the client's <c>matrixFreeSpin</c>; empty before the first one.</param>
/// <param name="FreeWins">The last free spin's lines.</param>
/// <param name="Revealed">
/// What each of the fifteen chests has shown, in the client's own order, the client's <c>miniGameMatrix</c>: 0 for a chest
/// nobody has opened, and 0 for every chest while no mini game has opened. A chest the player has not opened is never a number
/// here, in a frame, in the history or on an operator's page.
/// </param>
/// <param name="MiniLeft">Picks still to make, the client's <c>miniGameRemain</c>.</param>
/// <param name="MiniCount">How many mini games the session has opened, the client's <c>miniGameCount</c>.</param>
/// <param name="WonCoins">What the session has paid, in coins, the pool of a pop NOT counted: the store adds the pool to the wallet and to the frame's <c>winAmount</c>.</param>
/// <param name="PoppedLine">The line that popped the jackpot, 1-based; 0 while the session has not popped.</param>
public sealed record SonTinhThuyTinhSession(
    int BetLevel,
    int ExtraLevel,
    SonTinhThuyTinhPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<PayLineWin> Wins,
    int FreeLeft,
    int FreeTotal,
    IReadOnlyList<short> FreeMatrix,
    IReadOnlyList<PayLineWin> FreeWins,
    IReadOnlyList<int> Revealed,
    int MiniLeft,
    int MiniCount,
    long WonCoins,
    int PoppedLine);

/// <summary>
/// 🔴 What the store keeps of a session and never shows: the session itself, and the fifteen chests as they were drawn. The
/// chests are drawn and written down the moment a mini game opens, so a pick cannot be steered afterwards; only the chests the
/// player has opened reach <see cref="SonTinhThuyTinhSession.Revealed"/>, which is all that a frame, the history or an
/// operator's page ever reads.
/// </summary>
/// <param name="Boxes">What each of the fifteen chests holds, in coins; empty while no mini game has opened.</param>
public sealed record SonTinhThuyTinhState(SonTinhThuyTinhSession Session, IReadOnlyList<int> Boxes);

/// <summary>What one step showed. The frame is built from this alone, so nothing a player may not see is in it.</summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/>.</param>
/// <param name="Picked">The chest a pick opened, 0-based, on <see cref="PlayCommand.MiniGame"/>; null otherwise.</param>
/// <param name="PickedCoins">What that chest held, in coins.</param>
public sealed record SonTinhThuyTinhShown(
    PlayCommand Command, SonTinhThuyTinhSpin? Spin, SonTinhThuyTinhSpin? Free, int? Picked, int PickedCoins, SonTinhThuyTinhSession After);

/// <summary>The kinds of an operator's order for a paid spin of Sơn Tinh Thuỷ Tinh (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class SonTinhThuyTinhOrders
{
    /// <summary>Five Wilds on a pay line: the jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens.</summary>
    public const short FreeGame = 2;

    /// <summary>Three Bonuses: the mini game opens.</summary>
    public const short MiniGame = 3;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 4;
}

/// <summary>
/// Sơn Tinh Thuỷ Tinh (gid 625, the client's bundle ktek_slot_9999, service "9999"): five reels of three on twenty fixed pay
/// lines, a big Wild over the whole of reels 2 and 4, free spins the Scatters open and that may open more, a mini game of
/// fifteen chests the Bonuses open, and one jackpot that five Wilds on a pay line pop. The first of the cc30 family to pay by
/// fixed lines rather than ways. The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire:
/// docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md; the rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-SON-TINH-THUY-TINH.md.
/// </summary>
public sealed class SonTinhThuyTinhGame : ICc30Slot
{
    public const short Gid = 625;

    /// <summary>
    /// The coins of the six bet levels. One coin is a twentieth of a spin — the client calls it <c>betValuePerLine</c> and
    /// stakes one on each of the twenty lines (Sprites/info1.png: "DÒNG 20 · CƯỢC 50 · TỔNG 1K") — so a spin costs 500, 1,000,
    /// 5,000, 10,000, 50,000 or 500,000.
    /// <para>
    /// 🔴 <c>BET_IDS "10-20-30-40-50"</c> and <c>STEPS</c> of T537/Config9999b.js:14-30 are DEAD: the server sends the ladder in
    /// <c>extendData.mBet</c> and the client rebuilds its own from it (T245/MoneyDataStore.js createDefaultBet,
    /// T244/BaseHistory.js:82-87 setDynamicBet, T310/Director.js:325-332, which keys each entry by the FIRST character of its
    /// id). The six levels are the six the game itself knows: <c>DEFAULT_TRIAL_JACKPOT</c> (Config9999b.js:127-134) lists
    /// 25, 50, 250, 500, 2,500 and 25,000, and the recorded frames' <c>trialJpl</c> lists one pool for each of those six.
    /// </para>
    /// </summary>
    public static readonly BetLadder Ladder = new([25, 50, 250, 500, 2_500, 25_000], [20], firstExtraKey: 0);

    /// <summary>
    /// The one jackpot, "HŨ XU": a seed of 10,000 coins of the bet level, fed 1 % of every paid spin's bet. Both read off the
    /// recorded frames — <c>STTT_JACKPOT_2500</c> stood at 25,000,500 after one spin of 50,000 at that level (10,000 × 2,500
    /// seed, plus 1 %), and the pop put <c>STTT_JACKPOT_25000</c> back to 250,000,000 = 10,000 × 25,000.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9999";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Sơn Tinh Thuỷ Tinh carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin. Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(SonTinhThuyTinhOrders.Jackpot, JackpotTier.Grand),
        new(SonTinhThuyTinhOrders.FreeGame, null),
        new(SonTinhThuyTinhOrders.MiniGame, null),
        new(SonTinhThuyTinhOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: the game has one jackpot, and every bet level plays for its own pool of it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            SonTinhThuyTinhOrders.Jackpot => order.Tier == JackpotTier.Grand,
            SonTinhThuyTinhOrders.FreeGame or SonTinhThuyTinhOrders.MiniGame or SonTinhThuyTinhOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): this version reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Sơn Tinh Thuỷ Tinh.", nameof(bet));
        }

        SonTinhThuyTinhSpin spin;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                SonTinhThuyTinhOrders.Jackpot => SonTinhThuyTinhSpin.DrawJackpot(random),
                SonTinhThuyTinhOrders.FreeGame => SonTinhThuyTinhSpin.DrawFreeGame(random),
                SonTinhThuyTinhOrders.MiniGame => SonTinhThuyTinhSpin.DrawMiniGame(random),
                _ => SonTinhThuyTinhSpin.DrawBlank(random),
            };
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = SonTinhThuyTinhSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = SonTinhThuyTinhSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        // The chests are drawn here, with the spin that opens their mini game, and written down in the step's own transaction.
        return Opened(bet, spin, spin.OpensMiniGame ? SonTinhThuyTinhReels.DrawBoxes(random) : [], source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    /// <param name="boxes">The fifteen chests, where the spin opens a mini game; empty where it does not.</param>
    public static Cc30SlotStep Opened(CoinBet bet, SonTinhThuyTinhSpin spin, IReadOnlyList<int> boxes, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(boxes);
        if (spin.OpensMiniGame != (boxes.Count == SonTinhThuyTinhMiniGame.Boxes))
        {
            throw new ArgumentException("A spin that opens the mini game draws its fifteen chests, and one that does not draws none.", nameof(boxes));
        }

        var free = spin.FreeSpins;
        var session = new SonTinhThuyTinhSession(
            bet.BetLevel,
            bet.ExtraLevel,
            spin.OpensMiniGame ? SonTinhThuyTinhPhase.MiniGame : free > 0 ? SonTinhThuyTinhPhase.FreeGame : SonTinhThuyTinhPhase.Finished,
            spin.Matrix,
            spin.Wins,
            free,
            free,
            [],
            [],
            spin.OpensMiniGame ? new int[SonTinhThuyTinhMiniGame.Boxes] : [],
            spin.OpensMiniGame ? SonTinhThuyTinhMiniGame.Picks : 0,
            spin.OpensMiniGame ? 1 : 0,
            spin.WonCoins,
            spin.JackpotLine);
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(
            bet.Pay(spin.WonCoins),
            pop,
            new SonTinhThuyTinhState(session, boxes),
            new SonTinhThuyTinhShown(PlayCommand.NormalSpin, spin, null, null, 0, session),
            source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var held = Read(state);
        return (held.Session.Phase, command) switch
        {
            (SonTinhThuyTinhPhase.MiniGame, PlayCommand.MiniGame) => Picked(held, argument),
            (SonTinhThuyTinhPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpun(held, random),
            _ => null,
        };
    }

    /// <summary>One pick of the open mini game; null for a chest that is not one of the fifteen, or one already opened.</summary>
    public static Cc30SlotStep? Picked(SonTinhThuyTinhState held, int box)
    {
        ArgumentNullException.ThrowIfNull(held);
        var session = held.Session;
        if (box < 0 || box >= SonTinhThuyTinhMiniGame.Boxes || session.Revealed[box] != 0)
        {
            return null;
        }

        var bet = BetOf(session);
        var coins = held.Boxes[box];
        var revealed = session.Revealed.ToArray();
        revealed[box] = coins;
        var left = session.MiniLeft - 1;
        var after = session with
        {
            Phase = left > 0 ? SonTinhThuyTinhPhase.MiniGame
                : session.FreeLeft > 0 ? SonTinhThuyTinhPhase.FreeGame
                : SonTinhThuyTinhPhase.Finished,
            Revealed = revealed,
            MiniLeft = left,
            WonCoins = checked(session.WonCoins + coins),
        };
        return Step(
            bet.Pay(coins),
            null,
            held with { Session = after },
            new SonTinhThuyTinhShown(PlayCommand.MiniGame, null, null, box, coins, after),
            OutcomeSource.Drawn);
    }

    /// <summary>One free spin of an open session, drawn: its chests too, where it opens a mini game.</summary>
    public static Cc30SlotStep FreeSpun(SonTinhThuyTinhState held, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var spin = SonTinhThuyTinhSpin.Draw(random);
        return FreeSpun(held, spin, spin.OpensMiniGame ? SonTinhThuyTinhReels.DrawBoxes(random) : []);
    }

    /// <summary>
    /// One free spin of an open session: what the store books and keeps for it. Public for the tests of recorded sessions.
    /// </summary>
    /// <param name="boxes">The fifteen chests to use where this free spin opens a mini game; ignored where it does not.</param>
    public static Cc30SlotStep FreeSpun(SonTinhThuyTinhState held, SonTinhThuyTinhSpin spin, IReadOnlyList<int> boxes)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(boxes);
        var session = held.Session;
        if (session.Phase != SonTinhThuyTinhPhase.FreeGame || session.FreeLeft < 1)
        {
            throw new InvalidOperationException("A free spin of a session that has none left.");
        }

        if (spin.OpensMiniGame != (boxes.Count == SonTinhThuyTinhMiniGame.Boxes))
        {
            throw new ArgumentException("A free spin that opens the mini game draws its fifteen chests, and one that does not draws none.", nameof(boxes));
        }

        var bet = BetOf(session);

        // The spin just played is gone; a spin of three Scatters gives its own on top, which the client reads off freeSpinRemain rising.
        var left = session.FreeLeft - 1 + spin.FreeSpins;
        var opens = spin.OpensMiniGame;
        var after = session with
        {
            Phase = opens ? SonTinhThuyTinhPhase.MiniGame : left > 0 ? SonTinhThuyTinhPhase.FreeGame : SonTinhThuyTinhPhase.Finished,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + spin.FreeSpins,
            FreeMatrix = spin.Matrix,
            FreeWins = spin.Wins,
            Revealed = opens ? new int[SonTinhThuyTinhMiniGame.Boxes] : session.Revealed,
            MiniLeft = opens ? SonTinhThuyTinhMiniGame.Picks : session.MiniLeft,
            MiniCount = opens ? session.MiniCount + 1 : session.MiniCount,
            WonCoins = checked(session.WonCoins + spin.WonCoins),
            PoppedLine = spin.PopsJackpot ? spin.JackpotLine : session.PoppedLine,
        };
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(
            bet.Pay(spin.WonCoins),
            pop,
            new SonTinhThuyTinhState(after, opens ? boxes : held.Boxes),
            new SonTinhThuyTinhShown(PlayCommand.FreeSpin, null, spin, null, 0, after),
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// The grid a step showed, as an operator's page draws it. A pick of the mini game shows no grid, and no chest the player
    /// has not opened is ever read back from here: the chests are not in a <see cref="Cc30SlotStep.Shown"/> at all.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        var spin = step.Spin ?? step.Free;
        return spin is null ? null : new Cc30SlotGrid(Reels, Rows, spin.Matrix, spin.Lit(), [], step.Free is not null);
    }

    /// <summary>The bet a session was staked at.</summary>
    public static CoinBet BetOf(SonTinhThuyTinhSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Sơn Tinh Thuỷ Tinh.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static SonTinhThuyTinhState Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<SonTinhThuyTinhState>(state, Json)
            ?? throw new InvalidOperationException("A session of Sơn Tinh Thuỷ Tinh that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static SonTinhThuyTinhShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<SonTinhThuyTinhShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Sơn Tinh Thuỷ Tinh that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, SonTinhThuyTinhState state, SonTinhThuyTinhShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                SonTinhThuyTinhPhase.MiniGame => PlayCommand.MiniGame,
                SonTinhThuyTinhPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(state, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}

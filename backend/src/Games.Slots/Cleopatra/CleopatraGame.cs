using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Games.Slots.Cleopatra;

/// <summary>Where a session of Bí Mật Cleopatra stands: what it waits for.</summary>
public enum CleopatraPhase : short
{
    Finished = 0,

    /// <summary>The bonus board is open: waiting for a respin (<c>mg</c>). It comes before the free game when one spin opens both.</summary>
    BonusGame = 1,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// One round of the gamble (<c>gg</c>), which is a session of its own: the player stakes what their last session won and picks
/// a hand, and the round is over the moment it is answered — a win pays twice the stake into the wallet, a loss keeps it.
/// </summary>
/// <param name="Stake">What the round staked: exactly what the session before it paid.</param>
/// <param name="Option">The hand the player picked: 1 left, 2 right (T513/CustomType9988.ts OPTION).</param>
/// <param name="Won">Whether the hand held the win.</param>
/// <param name="RoundsLeft">Rounds the player may still gamble after this one, the client's <c>gambleSpin</c>: 0 after a loss.</param>
public sealed record CleopatraGambleRound(long Stake, int Option, bool Won, int RoundsLeft)
{
    /// <summary>What the round pays into the wallet: twice the stake, or nothing.</summary>
    public long Paid => Won ? checked(Stake * 2) : 0;
}

/// <summary>
/// A session of Bí Mật Cleopatra as its frames tell it, and as the store keeps it between two steps: everything here may be
/// shown. The bonus board holds no secret — the client draws every cell of it — so this version keeps nothing the player may
/// not see.
/// </summary>
/// <param name="Matrix">The paid spin's cells, which stay the session's <c>normalGameMatrix</c> to its last frame.</param>
/// <param name="Wins">The paid spin's ways, the session's <c>normalGamePayLines</c>.</param>
/// <param name="FreeMatrix">The last free spin's cells, the client's <c>freeGameMatrix</c>; empty before the first one.</param>
/// <param name="FreeWins">The last free spin's ways.</param>
/// <param name="FreeLeft">Free spins still to play, the client's <c>freeGameRemain</c>.</param>
/// <param name="FreeTotal">Free spins the session gave: ten, or none. No free spin opens more.</param>
/// <param name="Multiplier">What the last free spin multiplied by: its number in the free game, 1 to 10.</param>
/// <param name="FreeWonCoins">What the free spins' ways paid, in coins, the pool of a pop NOT counted: the client's <c>freeGameWinAmount</c>.</param>
/// <param name="Laid">The scarabs the PAID spin laid, each worth what it drew: the client's <c>extendData.bonusListInNormal</c>, which stands unchanged to the session's last frame.</param>
/// <param name="Board">The bonus board as it stands: <paramref name="Laid"/> until a respin changes it.</param>
/// <param name="BonusLeft">Respins still to make, the client's <c>bonusGameRemain</c>: back to three whenever one lands a symbol.</param>
/// <param name="WonCoins">What the session has paid, in coins, the pool of a pop NOT counted. Always 0 for a gamble round, whose money is its own.</param>
/// <param name="Popped">Whether a free spin of this session has popped the jackpot.</param>
/// <param name="PopsNext">An operator's jackpot order, carried to the free spin that carries it out.</param>
/// <param name="Gamble">The gamble round this session is; null for a session a paid spin opened.</param>
public sealed record CleopatraSession(
    int BetLevel,
    int ExtraLevel,
    CleopatraPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<WayWin> Wins,
    IReadOnlyList<short> FreeMatrix,
    IReadOnlyList<WayWin> FreeWins,
    int FreeLeft,
    int FreeTotal,
    int Multiplier,
    long FreeWonCoins,
    CleopatraBoard Laid,
    CleopatraBoard Board,
    int BonusLeft,
    long WonCoins,
    bool Popped,
    bool PopsNext,
    CleopatraGambleRound? Gamble);

/// <summary>What one step showed. The frame is built from this alone.</summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/>.</param>
/// <param name="Respin">The bonus respin, on <see cref="PlayCommand.MiniGame"/>.</param>
/// <param name="Opened">The scarabs the paid spin laid, on <see cref="PlayCommand.NormalSpin"/>; null on every other step.</param>
/// <param name="BonusPaidCoins">What the bonus board paid, in coins, on the respin that ended it; 0 on every other step.</param>
/// <param name="Round">The gamble round, on <see cref="PlayCommand.GambleSpin"/>.</param>
public sealed record CleopatraShown(
    PlayCommand Command,
    CleopatraSpin? Spin,
    CleopatraSpin? Free,
    CleopatraRespin? Respin,
    CleopatraBoard? Opened,
    long BonusPaidCoins,
    CleopatraGambleRound? Round,
    CleopatraSession After);

/// <summary>The kinds of an operator's order for a paid spin of Bí Mật Cleopatra (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class CleopatraOrders
{
    /// <summary>The free game opens, and its first free spin shows the wild on all five reels: the jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens.</summary>
    public const short FreeGame = 2;

    /// <summary>Five scarabs: the bonus game opens.</summary>
    public const short BonusGame = 3;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 4;
}

/// <summary>
/// Bí Mật Cleopatra (gid 630, the client's bundle ktek_slot_9988, service "9988"): five reels of three over 243 ways, ten free
/// spins the Scatters open whose multiplier climbs 1 to 10, a hold-and-respin bonus the scarabs open, one jackpot that the wild
/// pops when it shows on all five reels of a free spin, and a gamble of up to five rounds on what a session won. The rules
/// alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire:
/// docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md; the rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md.
/// </summary>
public sealed class CleopatraGame : ICc30Slot, ICc30SlotGamble
{
    public const short Gid = 630;

    /// <summary>
    /// The coins of the five bet levels. One coin is a twentieth of a spin (T511/Config9988.js:87 TOTAL_BET_CREDIT 20, and
    /// T519/SlotTablePaylineInfo9988.js calculateBetDenom divides the step by it), so a spin costs 500, 1,000, 5,000, 10,000 or
    /// 100,000 — the five of T511/Config9988.js:88-94 STEPS, and the five pools of DEFAULT_TRIAL_JACKPOT:127-133.
    /// <para>
    /// The one extra level is keyed "0" (T511/Config9988.js:85 EXTRA_BET_STEPS [0]), so a <c>betId</c> is "10" to "50" — which
    /// is also why BET_IDS:40 "10-20-30-40-50-60-70-80" is DEAD past its first five entries: the server sends the ladder in
    /// <c>extendData.mBet</c> and the client rebuilds its own from it (T245/MoneyDataStore.js:11 createDefaultBet). Only
    /// T244/JackpotHistory.js:36 reads BET_IDS, to label the jackpot history's rows.
    /// </para>
    /// </summary>
    public static readonly BetLadder Ladder = new([25, 50, 250, 500, 5_000], [20], firstExtraKey: 0);

    /// <summary>
    /// The one jackpot, GRAND (T511/Config9988.js:84 JP_NAMES), one pool a bet level: a seed of 10,000 coins of that level, fed
    /// 1 % of every paid spin's bet. Both read off the recorded frames — <c>AICAP_JP_4_GRAND</c> went 5,000,100 to 5,000,200
    /// over a spin of 10,000, and the pop put <c>AICAP_JP_5_GRAND</c> back to 50,000,000 = 10,000 × 5,000.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    /// <summary>How many rounds a player may gamble a win over (T511/Config9988.js:95 GAMBLE_TOTAL_PLAY_TIMES).</summary>
    public const int GambleRounds = 5;

    /// <summary>The hands the gamble offers (T513/CustomType9988.ts OPTION): 1 left, 2 right.</summary>
    public const int LeftHand = 1;

    public const int RightHand = 2;

    /// <summary>The most money a frame may carry: the client is JavaScript (CLAUDE.md §3.2 rule 13).</summary>
    public const long MostAmount = 9_007_199_254_740_991;

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9988";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Bí Mật Cleopatra carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin. Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(CleopatraOrders.Jackpot, JackpotTier.Grand),
        new(CleopatraOrders.FreeGame, null),
        new(CleopatraOrders.BonusGame, null),
        new(CleopatraOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: the game has one jackpot, and every bet level plays for its own pool of it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            CleopatraOrders.Jackpot => order.Tier == JackpotTier.Grand,
            CleopatraOrders.FreeGame or CleopatraOrders.BonusGame or CleopatraOrders.Nothing => order.Tier is null,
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
            throw new ArgumentException("Not a bet of Bí Mật Cleopatra.", nameof(bet));
        }

        CleopatraSpin spin;
        OutcomeSource source;
        var popsNext = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                CleopatraOrders.Jackpot or CleopatraOrders.FreeGame => CleopatraSpin.DrawFreeGame(random),
                CleopatraOrders.BonusGame => CleopatraSpin.DrawBonusGame(random),
                _ => CleopatraSpin.DrawBlank(random),
            };

            // The wild is only ever in the free game, so the jackpot cannot pop on the paid spin itself: the order opens the
            // free game and rides on to the free spin that carries it out.
            popsNext = order.Kind == CleopatraOrders.Jackpot;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = CleopatraSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = CleopatraSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        // 🔴 EVERY scarab of a paid spin is worth what it draws here, whether or not five of them open the bonus game: the
        // client paints the number on the scarab of the normal grid too (the recorded paid spin of ONE scarab carries
        // "bonus": ["8;68"] and "totalBonusCredit": 68, TDATA step 4). Drawn with the spin that laid them, and written down in
        // the step's own transaction.
        return Opened(bet, spin, CleopatraBonus.Open(spin.Matrix, random), popsNext, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    /// <param name="board">The scarabs the spin laid, each worth what it drew (<see cref="CleopatraBonus.Open"/>); blank where the spin laid none.</param>
    /// <param name="popsNext">Whether an operator's jackpot order rides on to the first free spin.</param>
    public static Cc30SlotStep Opened(CoinBet bet, CleopatraSpin spin, CleopatraBoard board, bool popsNext, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(board);
        if (spin.Free)
        {
            throw new ArgumentException("A paid spin opens a session, not a free spin.", nameof(spin));
        }

        if (board.Scarabs != spin.Scarabs || board.Filled != spin.Scarabs)
        {
            throw new ArgumentException("The board of a paid spin holds its scarabs and nothing else.", nameof(board));
        }

        var free = spin.FreeSpins;
        var session = new CleopatraSession(
            bet.BetLevel,
            bet.ExtraLevel,
            spin.OpensBonus ? CleopatraPhase.BonusGame : free > 0 ? CleopatraPhase.FreeGame : CleopatraPhase.Finished,
            spin.Matrix,
            spin.Wins,
            [],
            [],
            free,
            free,
            0,
            0,
            board,
            board,
            spin.OpensBonus ? CleopatraBonus.Respins : 0,
            spin.WonCoins,
            false,
            popsNext,
            null);
        return Step(
            bet.Pay(spin.WonCoins),
            null,
            session,
            new CleopatraShown(PlayCommand.NormalSpin, spin, null, null, board, 0, null, session),
            source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return (session.Phase, command) switch
        {
            (CleopatraPhase.BonusGame, PlayCommand.MiniGame) => Respun(session, CleopatraBonus.Spin(session.Board, random)),
            (CleopatraPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpun(
                session, CleopatraSpin.DrawFree(random, MultiplierOf(session), session.PopsNext)),
            _ => null,
        };
    }

    /// <summary>What the next free spin of this session multiplies by: its number in the free game, 1 to 10.</summary>
    public static int MultiplierOf(CleopatraSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.FreeTotal - session.FreeLeft + 1;
    }

    /// <summary>
    /// One free spin of an open session: what the store books and keeps for it. Public for the tests of recorded sessions.
    /// </summary>
    public static Cc30SlotStep FreeSpun(CleopatraSession session, CleopatraSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (session.Phase != CleopatraPhase.FreeGame || session.FreeLeft < 1)
        {
            throw new InvalidOperationException("A free spin of a session that has none left.");
        }

        if (!spin.Free || spin.Multiplier != MultiplierOf(session))
        {
            throw new ArgumentException("A free spin of this session's number.", nameof(spin));
        }

        var bet = BetOf(session);
        var left = session.FreeLeft - 1;
        var after = session with
        {
            Phase = left > 0 ? CleopatraPhase.FreeGame : CleopatraPhase.Finished,
            FreeMatrix = spin.Matrix,
            FreeWins = spin.Wins,
            FreeLeft = left,
            Multiplier = spin.Multiplier,
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
            WonCoins = checked(session.WonCoins + spin.WonCoins),
            Popped = session.Popped || spin.PopsJackpot,

            // An operator's jackpot order is carried out once: the free spin that popped spends it.
            PopsNext = session.PopsNext && !spin.PopsJackpot,
        };
        return Step(
            bet.Pay(spin.WonCoins),
            spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            after,
            new CleopatraShown(PlayCommand.FreeSpin, null, spin, null, null, 0, null, after),
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// One respin of the open bonus board: what the store books and keeps for it. Public for the tests of recorded sessions.
    /// The board pays nothing until the respin that ends it, which pays all of it at once.
    /// </summary>
    public static Cc30SlotStep Respun(CleopatraSession session, CleopatraRespin respin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(respin);
        if (session.Phase != CleopatraPhase.BonusGame || session.BonusLeft < 1)
        {
            throw new InvalidOperationException("A respin of a session whose bonus board is not open.");
        }

        var bet = BetOf(session);
        var left = respin.Caught > 0 ? CleopatraBonus.Respins : session.BonusLeft - 1;
        var ends = left < 1 || respin.Board.Full;
        var paid = ends ? respin.Board.Total : 0;
        var after = session with
        {
            Phase = !ends ? CleopatraPhase.BonusGame : session.FreeLeft > 0 ? CleopatraPhase.FreeGame : CleopatraPhase.Finished,
            Board = respin.Board,
            BonusLeft = ends ? 0 : left,
            WonCoins = checked(session.WonCoins + paid),
        };
        return Step(
            bet.Pay(paid),
            null,
            after,
            new CleopatraShown(PlayCommand.MiniGame, null, null, respin, null, paid, null, after),
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// One round of the gamble (<c>gg</c>), which is a whole session of its own: it opens and finishes in the same
    /// transaction, so what the player holds is always in the wallet and nothing is ever left waiting (lead, 2026-12-27).
    /// Null for a round this version does not offer: a stake it cannot double inside the JavaScript-safe range, a hand that is
    /// neither, or a player who has used all five rounds.
    /// </summary>
    /// <param name="bet">The bet of the session the stake came from: the gamble is booked at the same level.</param>
    /// <param name="stake">What the round stakes: exactly what the session before it paid. The store holds it to that.</param>
    /// <param name="previous">The <see cref="Cc30SlotStep.State"/> of that session's last step: its gamble rounds carry on from there.</param>
    /// <param name="option">The hand the player picked: <see cref="LeftHand"/> or <see cref="RightHand"/>.</param>
    public static Cc30SlotStep? Gamble(CoinBet bet, long stake, string previous, Cc30SlotLevers levers, int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (levers.Order is not null)
        {
            throw new ArgumentException("An operator's order is for a paid spin; a gamble round never spends one.", nameof(levers));
        }

        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Bí Mật Cleopatra.", nameof(bet));
        }

        if ((option != LeftHand && option != RightHand) || stake < 1 || stake > MostAmount / 2)
        {
            return null;
        }

        var before = Read(previous);
        var rounds = before.Gamble is { } round ? round.RoundsLeft : GambleRounds;
        if (rounds < 1)
        {
            return null;
        }

        // Half the hands win, and a win keeps twice the stake: the gamble pays back all it takes, over any number of rounds.
        // The game's auto-lose reaches the gamble too (lead, 2026-12-27), and says so in the step's outcome.
        var lost = levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp;
        var won = !lost && random.NextBelow(2) == 0;
        var played = new CleopatraGambleRound(stake, option, won, won ? rounds - 1 : 0);
        var session = new CleopatraSession(
            bet.BetLevel,
            bet.ExtraLevel,
            CleopatraPhase.Finished,
            [],
            [],
            [],
            [],
            0,
            0,
            0,
            0,
            CleopatraBoard.Blank,
            CleopatraBoard.Blank,
            0,
            0,
            false,
            false,
            played);
        return Step(
            played.Paid,
            null,
            session,
            new CleopatraShown(PlayCommand.GambleSpin, null, null, null, null, 0, played, session),
            lost ? OutcomeSource.AutoLose : OutcomeSource.Drawn);
    }

    /// <summary>
    /// What a finished session leaves to gamble: what it paid, where that is worth gambling and the player has a round left.
    /// 0 for a session that leaves none. The store reads it under the player's account lock, so a win can never be doubled twice.
    /// <para>
    /// 🔴 The stake is also at least the session's coin, which is what <c>ck_cc30_slot_session_bet</c> asks of the row the round
    /// writes (<c>total_bet >= coin</c>, V280). Every win of this game is three coins or more, so the test never fires on a real
    /// session; it is here so that a version of the rules that one day pays less is refused the gamble rather than the database.
    /// </para>
    /// </summary>
    public static long GambleStakeOf(CleopatraSession session, long won)
    {
        ArgumentNullException.ThrowIfNull(session);
        var rounds = session.Gamble is { } round ? round.RoundsLeft : GambleRounds;
        return session.Phase == CleopatraPhase.Finished && rounds > 0
               && won >= BetOf(session).Coin && won <= MostAmount / 2
            ? won
            : 0;
    }

    /// <inheritdoc />
    long ICc30SlotGamble.StakeOf(string state, long won) => GambleStakeOf(Read(state), won);

    /// <inheritdoc />
    Cc30SlotStep? ICc30SlotGamble.Gamble(CoinBet bet, long stake, string previous, Cc30SlotLevers levers, int chosen, IRandomSource random) =>
        Gamble(bet, stake, previous, levers, chosen, random);

    /// <summary>
    /// The grid a step showed, as an operator's page draws it. A respin of the bonus board shows the board as it landed, with
    /// the cells it landed lit and every Ra marked; a gamble round shows no grid.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        if (step.Respin is { } respin)
        {
            return new Cc30SlotGrid(
                Reels, Rows, respin.Landed.Cells, respin.Landing, [.. respin.Landed.Holding(Ra).Select(held => held.Cell)], false);
        }

        var spin = step.Spin ?? step.Free;
        return spin is null ? null : new Cc30SlotGrid(Reels, Rows, spin.Matrix, spin.Lit(), [], spin.Free);
    }

    /// <summary>The bet a session was staked at.</summary>
    public static CoinBet BetOf(CleopatraSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Bí Mật Cleopatra.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static CleopatraSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<CleopatraSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Bí Mật Cleopatra that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static CleopatraShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<CleopatraShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Bí Mật Cleopatra that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, CleopatraSession session, CleopatraShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            session.Phase switch
            {
                CleopatraPhase.BonusGame => PlayCommand.MiniGame,
                CleopatraPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(session, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}

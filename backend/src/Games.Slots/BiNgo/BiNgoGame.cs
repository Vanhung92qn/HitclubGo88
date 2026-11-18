using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.BiNgo;

/// <summary>Where a Bí Ngô session stands: what it waits for.</summary>
public enum BiNgoPhase : short
{
    Finished = 0,

    /// <summary>The paid game's Wilds held for a respin (<c>rg</c>).</summary>
    Respin = 1,

    /// <summary>A free game: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// What a player carries of one bet level of Bí Ngô (<c>game.cc30_slot_carry</c>, docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2 BN5): the
/// level's moon, 0 to 3 between sessions — the fourth step opens the free game, which brings it back to 0.
/// </summary>
public sealed record BiNgoCarry(int Moon)
{
    /// <summary>A level the player never played.</summary>
    public static BiNgoCarry Starting { get; } = new(0);
}

/// <summary>A free game between its spins (BN6).</summary>
/// <param name="Left">Spins left to play (<c>fRe</c>).</param>
/// <param name="Total">Spins the game has had in all (<c>fta</c>): its 8, and 2 for each reel the Wilds filled.</param>
/// <param name="Played">Spins played.</param>
/// <param name="Matrix">The last spin's grid, whose Wilds stay to the game's end; every cell of no Wild before the first spin.</param>
/// <param name="FullReels">The reels the Wilds filled so far, a bit each (reel 1 the lowest): each adds its 2 spins once.</param>
/// <param name="WonCoins">What the game's spins paid so far, in line bets (<c>fa</c>).</param>
/// <param name="JackpotAt">The spin an order's jackpot pops at, from 1; null for a game as drawn.</param>
public sealed record BiNgoFree(int Left, int Total, int Played, IReadOnlyList<BiNgoCell> Matrix, int FullReels, long WonCoins, int? JackpotAt);

/// <summary>A Bí Ngô play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level: the level whose moon its Scatters push.</param>
/// <param name="Moon">The level's moon as the frames tell it (<c>tFp</c>): 4 while the free game it opened plays.</param>
/// <param name="Matrix">The paid game's last grid: the Wilds a respin holds, and what a join that resumes the session shows (<c>nMx</c>).</param>
/// <param name="Free">The free game in play, or the one the step finished; null for a session that opened none.</param>
/// <param name="JackpotOrdered">An order's jackpot waits for the free game this session's respins end in.</param>
public sealed record BiNgoSession(int BetLevel, BiNgoPhase Phase, int Moon, IReadOnlyList<BiNgoCell> Matrix, BiNgoFree? Free, bool JackpotOrdered = false);

/// <summary>What one step of a Bí Ngô session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="FreeSpinsWon">Spins the step won: 8 at the step that opens the free game (<c>fg</c>), 2 a reel the Wilds filled in it.</param>
/// <param name="FullReels">The reels the step's Wilds filled first (<c>nFRi</c>), ascending.</param>
/// <param name="Jackpot">The step popped the level's GRAND: every cell of a free spin a Wild.</param>
/// <param name="After">The session after the step.</param>
public sealed record BiNgoShown(PlayCommand Command, BiNgoSpin Spin, int FreeSpinsWon, IReadOnlyList<int> FullReels, bool Jackpot, BiNgoSession After);

/// <summary>The kinds of an operator's order for a Bí Ngô paid spin (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2 BN7).</summary>
public static class BiNgoOrders
{
    /// <summary>
    /// A free game; with the GRAND tier, the free game fills its grid with Wilds at a spin drawn among its first eight. The spin lays
    /// two Scatters that push the moon: the moon the player sees is never changed, only pushed — from 0 or 1 the moon is not full
    /// after one spin, and the order waits for the player's next paid spin, which lays two more.
    /// </summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing and takes nothing.</summary>
    public const short Nothing = 2;

    /// <summary>A spin that drops a Wild: its respins follow.</summary>
    public const short Respin = 3;
}

/// <summary>
/// Bí Ngô Ma Quái (gid 429; bundle cc30-haunted-pumpkins-9801, service "9801"): five reels of three, fifteen lines, and a Wild that
/// holds the grid for respins while each one brings a new Wild; the Scatters push a moon of each bet level, whose fourth step opens
/// eight free spins of Wilds that stay, turn their neighbours and fill reels for two more spins each — a grid of Wilds pops the
/// level's GRAND. Wire: docs/HOP-DONG-SLOT-CC30-RESPIN.md §2; rules as approved: docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2, §7.
/// </summary>
public sealed class BiNgoGame : ICc30Slot
{
    public const short Gid = 429;

    /// <summary>The moon's steps: its fourth opens the free game (BNIMG 2; GameModeUIObject9801.ts:103).</summary>
    public const int FullMoon = 4;

    /// <summary>The free game's spins (BNIMG 2; BNT v 1 fg 8).</summary>
    public const int FreeSpins = 8;

    /// <summary>The spins a reel the free game's Wilds fill adds (BNIMG 3; BNT v 4 fg 2).</summary>
    public const int SpinsAReel = 2;

    /// <summary>
    /// The ten bets, by total: 1,500 … 1,500,000 (BETS, Config9801.ts:27-38), keyed 1 to 9 and "a"; a coin is the line bet, a
    /// fifteenth of the total (BNIMG 7), and the one extra level, keyed 0, is the fifteen lines (EXTRA_BETS {0: 1}).
    /// </summary>
    public static readonly BetLadder Ladder = new([100, 200, 400, 1_000, 2_000, 4_000, 10_000, 20_000, 40_000, 100_000], [15], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet: a seed of 10,000 line bets (DEFAULT_TRIAL_JACKPOT 1e8 at level 7, Config9801.ts:44-55), fed 1% of every
    /// paid spin's bet (TutorialData9801.json trialJpl: +1,500 a spin of 150,000). R3.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly BiNgoOdds _odds;

    public BiNgoGame()
        : this(BiNgoOdds.Approved)
    {
    }

    /// <summary>A game by other odds: the tests' reckoning of the return.</summary>
    public BiNgoGame(BiNgoOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        _odds = odds;
    }

    public string ServiceId => "9801";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Trial play starts every moon at 0, as the client shows it (DataStore9801.ts:126-129).</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return order.Kind switch
        {
            BiNgoOrders.FreeGame => order.Tier is null or JackpotTier.Grand,
            BiNgoOrders.Nothing or BiNgoOrders.Respin => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin of a bet level, which pushes that level's moon: an order first, then the auto-lose, then the plain draw.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Bí Ngô.", nameof(bet));
        }

        var moon = CarryOf(carries, bet.BetLevel).Moon;
        var source = OutcomeSource.Drawn;
        var laid = BiNgoLaid.None;
        var orderWaits = false;
        var jackpot = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            switch (order.Kind)
            {
                case BiNgoOrders.Nothing:
                    laid = new BiNgoLaid(new Dictionary<int, BiNgoCell>(), Blank: true);
                    break;
                case BiNgoOrders.Respin:
                    laid = new BiNgoLaid(new Dictionary<int, BiNgoCell> { [random.NextBelow(BiNgoSymbols.Cells)] = new(BiNgoSymbol.Wild) }, Blank: false);
                    break;
                default:
                    // From a moon of 0 or 1 two pushes do not fill it: the order waits for the player's next paid spin. That spin drops no
                    // Wild, so no respin of it pushes the moon on to a free game the order did not make, the order still waiting.
                    orderWaits = moon + 2 < FullMoon;
                    laid = TwoPushes(random, noWilds: orderWaits);
                    jackpot = order.Tier == JackpotTier.Grand && !orderWaits;
                    break;
            }
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            laid = new BiNgoLaid(new Dictionary<int, BiNgoCell>(), Blank: true);
            source = OutcomeSource.AutoLose;
        }

        var spin = Paid(laid, random);
        return PaidGame(bet, PlayCommand.NormalSpin, moon, spin, source, orderWaits, jackpot, random);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (argument != 0)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Bí Ngô.");
        return (session.Phase, command) switch
        {
            (BiNgoPhase.Respin, PlayCommand.Respin) => PaidGame(
                bet, PlayCommand.Respin, session.Moon, BiNgoDraw.Grid(session.Matrix, free: false, _odds, random), OutcomeSource.Drawn, false, session.JackpotOrdered, random),
            (BiNgoPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpin(bet, session, random),
            _ => null,
        };
    }

    /// <summary>
    /// A step of the paid game — its paid spin, or a respin of it (BN1, BN2, BN5): the lines pay, the Scatters push the level's moon,
    /// and while the step brought a Wild the grid is held for another respin (the paid spin: any Wild). Once none is, a full moon opens
    /// the free game. Public for the tests of the recorded session.
    /// </summary>
    /// <param name="moon">The level's moon before the step.</param>
    /// <param name="jackpot">The free game this chain opens pops the GRAND (an order's).</param>
    public static Cc30SlotStep PaidGame(CoinBet bet, PlayCommand command, int moon, BiNgoSpin spin, OutcomeSource source, bool orderWaits, bool jackpot, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        var after = Math.Min(FullMoon, moon + spin.Pushes);
        var again = !spin.IsFull && (command == PlayCommand.NormalSpin ? spin.Wilds > 0 : spin.NewWilds > 0);
        BiNgoSession session;
        var spinsWon = 0;
        int? carried = after != moon ? after : null;
        if (again)
        {
            session = new BiNgoSession(bet.BetLevel, BiNgoPhase.Respin, after, spin.Matrix, null, jackpot);
        }
        else if (after == FullMoon)
        {
            var empty = Enumerable.Repeat(new BiNgoCell(BiNgoSymbol.Ten), BiNgoSymbols.Cells).ToArray();
            var free = new BiNgoFree(FreeSpins, FreeSpins, 0, empty, 0, 0, jackpot ? 1 + random.NextBelow(FreeSpins) : null);
            session = new BiNgoSession(bet.BetLevel, BiNgoPhase.FreeGame, FullMoon, spin.Matrix, free);
            spinsWon = FreeSpins;
            carried = 0;
        }
        else
        {
            session = new BiNgoSession(bet.BetLevel, BiNgoPhase.Finished, after, spin.Matrix, null);
        }

        var shown = new BiNgoShown(command, spin, spinsWon, [], false, session);
        return Step(bet.Pay(spin.WonCoins), false, shown, source, carried is { } moonAfter ? new BiNgoCarry(moonAfter) : null, orderWaits);
    }

    /// <summary>
    /// A free spin (BN6): the game's Wilds stay; a reel they fill adds two spins, once; a grid of Wilds pops the GRAND, pays it
    /// alone and ends the game (BNT v 14). Public for the tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep FreeSpun(CoinBet bet, BiNgoSession session, BiNgoSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        var free = session.Free ?? throw new InvalidOperationException("A free spin of a session with no free game.");
        BiNgoFree after;
        IReadOnlyList<int> filled = [];
        var spinsWon = 0;
        if (spin.IsFull)
        {
            after = free with { Left = 0, Played = free.Played + 1, Matrix = spin.Matrix };
        }
        else
        {
            filled = [.. Enumerable.Range(0, BiNgoSymbols.Columns).Where(reel => (free.FullReels & (1 << reel)) == 0 && Filled(spin.Matrix, reel))];
            spinsWon = SpinsAReel * filled.Count;
            after = free with
            {
                Left = free.Left - 1 + spinsWon,
                Total = free.Total + spinsWon,
                Played = free.Played + 1,
                Matrix = spin.Matrix,
                FullReels = filled.Aggregate(free.FullReels, (reels, reel) => reels | (1 << reel)),
                WonCoins = checked(free.WonCoins + spin.WonCoins),
            };
        }

        var next = session with { Phase = after.Left > 0 ? BiNgoPhase.FreeGame : BiNgoPhase.Finished, Free = after };
        var shown = new BiNgoShown(PlayCommand.FreeSpin, spin, spinsWon, filled, spin.IsFull, next);
        return Step(bet.Pay(spin.WonCoins), spin.IsFull, shown, OutcomeSource.Drawn, null);
    }

    /// <summary>What a player carries of a bet level: the level as it starts when they carry nothing of it.</summary>
    public static BiNgoCarry CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return carries.Of(betLevel) is { } carry
            ? JsonSerializer.Deserialize<BiNgoCarry>(carry, Json) ?? throw new InvalidOperationException($"Bet level {betLevel} carries nothing readable.")
            : BiNgoCarry.Starting;
    }

    /// <summary>Every bet level's moon, level 1 first: what the join's <c>eData</c> tells (<c>gp:</c>).</summary>
    public static IReadOnlyList<int> MoonsOf(Cc30SlotCarries carries) =>
        [.. Enumerable.Range(1, Ladder.Coins.Count).Select(level => CarryOf(carries, level).Moon)];

    /// <summary>What a level carries, as a step's <see cref="Cc30SlotStep.Carry"/> holds it.</summary>
    public static string Write(BiNgoCarry carry) => JsonSerializer.Serialize(carry, Json);

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static BiNgoSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<BiNgoSession>(state, Json) ?? throw new InvalidOperationException("A Bí Ngô session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static BiNgoShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<BiNgoShown>(shown, Json) ?? throw new InvalidOperationException("A Bí Ngô step that shows nothing.");
    }

    private Cc30SlotStep FreeSpin(CoinBet bet, BiNgoSession session, IRandomSource random)
    {
        var free = session.Free!;
        var spin = free.JackpotAt == free.Played + 1
            ? BiNgoDraw.Full(free.Matrix, _odds, random)
            : BiNgoDraw.Grid(free.Matrix, free: true, _odds, random);
        if (spin.IsFull && spin.Lines.Count > 0)
        {
            // A grid of Wilds as drawn pays its jackpot alone, as the ordered one does.
            spin = BiNgoSpin.Read(spin.Before ?? spin.Matrix, spin.Matrix, free.Matrix.Count(cell => cell.IsWild), lines: false);
        }

        return FreeSpun(bet, session, spin);
    }

    // A paid spin by what is laid on it: one that must pay nothing is drawn again until its lines pay nothing.
    private BiNgoSpin Paid(BiNgoLaid laid, IRandomSource random)
    {
        while (true)
        {
            var spin = BiNgoDraw.Grid(null, free: false, _odds, random, laid);
            if (!laid.Blank || spin.Lines.Count == 0)
            {
                return spin;
            }
        }
    }

    // Two Scatters that push the moon, on two reels drawn, a row drawn on each.
    private static BiNgoLaid TwoPushes(IRandomSource random, bool noWilds)
    {
        var first = random.NextBelow(BiNgoSymbols.Columns);
        var second = (first + 1 + random.NextBelow(BiNgoSymbols.Columns - 1)) % BiNgoSymbols.Columns;
        return new BiNgoLaid(
            new Dictionary<int, BiNgoCell>
            {
                [(first * BiNgoSymbols.Rows) + random.NextBelow(BiNgoSymbols.Rows)] = new(BiNgoSymbol.Scatter, 1),
                [(second * BiNgoSymbols.Rows) + random.NextBelow(BiNgoSymbols.Rows)] = new(BiNgoSymbol.Scatter, 1),
            },
            Blank: false,
            noWilds);
    }

    private static bool Filled(IReadOnlyList<BiNgoCell> grid, int reel) =>
        Enumerable.Range(reel * BiNgoSymbols.Rows, BiNgoSymbols.Rows).All(cell => grid[cell].IsWild);

    private static Cc30SlotStep Step(long won, bool jackpot, BiNgoShown shown, OutcomeSource source, BiNgoCarry? carry, bool orderWaits = false) =>
        new(
            won,
            jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            shown.After.Phase switch
            {
                BiNgoPhase.Respin => PlayCommand.Respin,
                BiNgoPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry is null ? null : Write(carry),
            orderWaits);
}

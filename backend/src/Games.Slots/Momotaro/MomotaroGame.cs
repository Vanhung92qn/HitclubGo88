using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.Momotaro.MomotaroSymbol;

namespace Games.Slots.Momotaro;

/// <summary>Where a Momotaro session stands: what it waits for.</summary>
public enum MomotaroPhase : short
{
    Finished = 0,

    /// <summary>A dog's respin (<c>rg</c>) of the paid game, or of a free spin.</summary>
    Respin = 1,

    /// <summary>The free game against the Oni King: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>
/// What a player carries of one bet level of Momotaro (<c>game.cc30_slot_carry</c>, MO3): the Oni slain toward the King's castle, 0 to 9 between
/// sessions — the tenth opens the free game, which brings it back to 0.
/// </summary>
public sealed record MomotaroCarry(int Progress)
{
    public static MomotaroCarry Starting { get; } = new(0);
}

/// <summary>The free game between its steps (MO4).</summary>
/// <param name="Left">Free spins left (<c>fRe</c>): a respin spends none.</param>
/// <param name="Total">Free spins the game was given (<c>fta</c>): 5, and 3 each time the King's hearts fall to a mark.</param>
/// <param name="Played">Free spins played.</param>
/// <param name="King">Where the Oni King stands.</param>
/// <param name="Hearts">Its hearts (<c>oKH</c>), 10 to 0.</param>
/// <param name="Struck">The blows the last free step struck it (<c>dOKH</c>): what a join resuming the respin that step's dog holds tells (FGD:45-55).</param>
/// <param name="Soldiers">The Oni it summoned that still stand, held from spin to spin.</param>
/// <param name="Marks">The marks of its hearts already rewarded with 3 spins: 1 at 5 or under, 2 at 2 or under.</param>
/// <param name="WonCoins">What the free spins paid, their respins left out (<c>fa</c>), in line bets.</param>
/// <param name="TotalCoins">What the free game paid, its respins in (<c>tfa</c>).</param>
/// <param name="SpinCoins">What the free spin in play paid with its respin (<c>cfa</c>).</param>
/// <param name="Jackpot">An order's GRAND: every free spin lays Momotaro and the monkey's Wild beside the King until it falls.</param>
public sealed record MomotaroFree(
    int Left, int Total, int Played, MomotaroKing King, int Hearts, int Struck, IReadOnlyList<int> Soldiers, int Marks, long WonCoins, long TotalCoins, long SpinCoins, bool Jackpot);

/// <summary>A Momotaro play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level: the level whose bar its slain Oni fill.</param>
/// <param name="Progress">The level's bar as the frames tell it (<c>oP</c>): 10 while the free game it opened plays.</param>
/// <param name="Matrix">The last step's grid: what a respin holds (Momotaro, the Oni standing, the King), and what a join that resumes shows.</param>
/// <param name="NormalMatrix">The paid game's last grid (<c>nMx</c>): what a join resuming the free game shows on the paid table before it enters (MGW:55-59).</param>
/// <param name="Free">The free game in play, or the one the step finished.</param>
/// <param name="Respins">The respins the session was given (<c>rta</c>).</param>
/// <param name="NormalCoins">What the paid game paid, its respin in (<c>cna</c>).</param>
/// <param name="JackpotOrdered">The free game this session opens is an order's GRAND.</param>
public sealed record MomotaroSession(
    int BetLevel, MomotaroPhase Phase, int Progress, IReadOnlyList<MomotaroSymbol> Matrix, IReadOnlyList<MomotaroSymbol> NormalMatrix, MomotaroFree? Free, int Respins, long NormalCoins, bool JackpotOrdered);

/// <summary>What one step of a Momotaro session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Deeds">The grid as drawn and as the skills left it, and what each figure did.</param>
/// <param name="LineCoins">What the step's lines paid, in line bets (<c>wa</c>).</param>
/// <param name="KingMultiplier">The Oni King's multiplier after the step (<c>oKM</c>); 0 in the paid game.</param>
/// <param name="FreeSpinsWon">The free spins the step won: 5 when the bar fills, 3 a mark of the King's hearts.</param>
/// <param name="KingBefore">Where the King stood before the step's jump (<c>oKMD</c> is the jump); null in the paid game and on a respin.</param>
/// <param name="Jackpot">The King fell: the level's GRAND.</param>
/// <param name="After">The session after the step.</param>
public sealed record MomotaroShown(
    PlayCommand Command, MomotaroDeeds Deeds, long LineCoins, int KingMultiplier, int FreeSpinsWon, MomotaroKing? KingBefore, bool Jackpot, MomotaroSession After)
{
    /// <summary>The step is the free game's — a free spin or its respin: the King's multiplier is 2 at least there, and the paid game has none.</summary>
    public bool OfFreeGame => KingMultiplier > 0;
}

/// <summary>The kinds of an operator's order for a Momotaro paid spin (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.4 MO5).</summary>
public static class MomotaroOrders
{
    /// <summary>
    /// The free game: the spin lays Momotaro with Oni in his cross, as many as the bar lacks (four at most) — the bar the player sees is never
    /// changed, only filled; one not full after the spin waits for the next paid spin of the level. With the GRAND tier, every free spin of the
    /// game it opens lays Momotaro and the monkey's Wild beside the King, until it falls.
    /// </summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing, slays nothing, and draws no dog.</summary>
    public const short Nothing = 2;

    /// <summary>A spin that draws a dog: its respin follows.</summary>
    public const short Dog = 3;
}

/// <summary>
/// Momotaro (gid 432; bundle cc30-momotaro-9812, service "9812"): six reels of four and twenty-five lines; Momotaro slashes the Oni of his cross
/// and turns his animals Wild, the monkey turns or slays what is in its reach, the pheasant multiplies its rows, the dog draws the grid again but
/// for Momotaro and the Oni; ten Oni slain at one bet level open five free spins against the Oni King, whose fall pops the level's GRAND. Wire:
/// docs/HOP-DONG-SLOT-CC30-RESPIN.md §4; rules as approved: docs/THIET-KE-SLOT-CC30-RESPIN.md §3.4, §9.
/// </summary>
public sealed class MomotaroGame : ICc30Slot
{
    public const short Gid = 432;

    /// <summary>The bar's steps: its tenth opens the free game (MOIMG 2; ONI_STEPS; eData op:10).</summary>
    public const int FullBar = 10;

    /// <summary>The free game's spins (MOIMG 2; MOT v 1 fg 5).</summary>
    public const int FreeSpins = 5;

    /// <summary>The spins a mark of the King's hearts adds (MOIMG 3; MOT v 5, v 8 fg 3).</summary>
    public const int SpinsAMark = 3;

    /// <summary>The Oni King's hearts (eData okh:10).</summary>
    public const int Hearts = 10;

    /// <summary>The most Oni one ordered spin lays: the cells of Momotaro's cross.</summary>
    private const int CrossCells = 4;

    /// <summary>
    /// The ten bets (MOIMG 6: "Cược: 40 | 80 | 200 | 400 | 800 | 2,000 | 4,000 | 8,000 | 20,000 | 40,000"): a coin is a line bet, twenty-five a
    /// spin — totals of 1,000 … 1,000,000, keyed 1 to 9 and "a"; one extra level, keyed 0 (EXTRA_BETS {0: 1}, MOCFG:35-38).
    /// </summary>
    public static readonly BetLadder Ladder = new([40, 80, 200, 400, 800, 2_000, 4_000, 8_000, 20_000, 40_000], [MomotaroSymbols.LineCount], firstExtraKey: 0);

    /// <summary>
    /// The GRAND of each bet: a seed of 800 total bets (DEFAULT_TRIAL_JACKPOT, MOCFG:41-52), fed 1% of every paid spin's bet (MOT trialJpl:
    /// 400,000,000 to 400,005,000 at a spin of 500,000). R3.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 800 * MomotaroSymbols.LineCount, 100)]);

    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly MomotaroOdds _odds;

    public MomotaroGame()
        : this(MomotaroOdds.Approved)
    {
    }

    public MomotaroGame(MomotaroOdds odds)
    {
        ArgumentNullException.ThrowIfNull(odds);
        _odds = odds;
    }

    public string ServiceId => "9812";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>
    /// Trial play starts every bar at 0: the client sets level 9's to 9 only for its own tutorial, which ends in the free game and brings it back
    /// to 0 (UI9:112-121, BET9:81-91; SGW9:196-198).
    /// </summary>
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
            MomotaroOrders.FreeGame => order.Tier is null or JackpotTier.Grand,
            MomotaroOrders.Nothing or MomotaroOrders.Dog => order.Tier is null,
            _ => false,
        };
    }

    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Momotaro.", nameof(bet));
        }

        var progress = CarryOf(carries, bet.BetLevel).Progress;
        var source = OutcomeSource.Drawn;
        var laid = MomotaroLaid.None;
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
                case MomotaroOrders.Nothing:
                    laid = MomotaroLaid.Empty;
                    break;
                case MomotaroOrders.Dog:
                    laid = MomotaroLaid.WithDog;
                    break;
                default:
                    // The bar the player sees is filled, never set: Oni in Momotaro's cross, as many as it lacks, four at most. Not full after the
                    // spin, the order waits — and the spin draws no dog, so no respin of it fills the bar into a free game the order did not make.
                    var oni = Math.Min(FullBar - progress, CrossCells);
                    orderWaits = progress + oni < FullBar;
                    laid = MomotaroLaid.Slaying(oni);
                    jackpot = order.Tier == JackpotTier.Grand && !orderWaits;
                    break;
            }
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            laid = MomotaroLaid.Empty;
            source = OutcomeSource.AutoLose;
        }

        var choices = new DrawnChoices(_odds, random);
        while (true)
        {
            var drawn = MomotaroDraw.Paid(laid, _odds.Paid, random);
            var deeds = MomotaroSkills.Apply(drawn, choices);
            if (!laid.Blank || (MomotaroSymbols.LinesOf(deeds.Grid, deeds.Multipliers, 0).Count == 0 && deeds.Slain == 0 && !deeds.HasDog))
            {
                return PaidGame(bet, PlayCommand.NormalSpin, NewSession(bet, progress, jackpot), deeds, source, orderWaits);
            }
        }
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (argument != 0)
        {
            return null;
        }

        var bet = Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Momotaro.");
        var choices = new DrawnChoices(_odds, random);
        return (session.Phase, command, session.Free) switch
        {
            (MomotaroPhase.Respin, PlayCommand.Respin, null) =>
                PaidGame(bet, PlayCommand.Respin, session, MomotaroSkills.Apply(MomotaroDraw.Respin(session.Matrix, _odds.Paid, random), choices), OutcomeSource.Drawn, false),
            (MomotaroPhase.Respin, PlayCommand.Respin, { } free) =>
                FreeStep(bet, PlayCommand.Respin, session, MomotaroSkills.Apply(MomotaroDraw.Respin(session.Matrix, _odds.Free, random), choices), null),
            (MomotaroPhase.FreeGame, PlayCommand.FreeSpin, { } free) => FreeSpin(bet, session, free, choices, random),
            _ => null,
        };
    }

    /// <summary>A session of a paid spin at this level, as it stands before the spin.</summary>
    public static MomotaroSession NewSession(CoinBet bet, int progress, bool jackpotOrdered) =>
        new(bet.BetLevel, MomotaroPhase.Finished, progress, [], [], null, 0, 0, jackpotOrdered);

    /// <summary>
    /// A step of the paid game — its paid spin, or the dog's respin of it (MO1, MO3): the lines pay, the slain Oni fill the level's bar, a dog on
    /// the paid spin holds the grid for a respin, and once none does a full bar opens the free game. Public for the tests of the recording.
    /// </summary>
    public static Cc30SlotStep PaidGame(CoinBet bet, PlayCommand command, MomotaroSession before, MomotaroDeeds deeds, OutcomeSource source, bool orderWaits)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(deeds);
        var lines = Coins(MomotaroSymbols.LinesOf(deeds.Grid, deeds.Multipliers, 0));
        var progress = Math.Min(FullBar, before.Progress + deeds.Slain);
        var normal = checked(before.NormalCoins + lines);
        MomotaroSession after;
        var spinsWon = 0;
        int? carried = progress != before.Progress ? progress : null;
        if (command == PlayCommand.NormalSpin && deeds.HasDog)
        {
            after = before with { Phase = MomotaroPhase.Respin, Progress = progress, Matrix = deeds.Grid, NormalMatrix = deeds.Grid, Respins = before.Respins + 1, NormalCoins = normal };
        }
        else if (progress == FullBar)
        {
            var free = new MomotaroFree(FreeSpins, FreeSpins, 0, MomotaroKing.Starting, Hearts, 0, [], 0, 0, 0, 0, before.JackpotOrdered);
            after = before with { Phase = MomotaroPhase.FreeGame, Progress = FullBar, Matrix = deeds.Grid, NormalMatrix = deeds.Grid, Free = free, NormalCoins = normal };
            spinsWon = FreeSpins;
            carried = 0;
        }
        else
        {
            after = before with { Phase = MomotaroPhase.Finished, Progress = progress, Matrix = deeds.Grid, NormalMatrix = deeds.Grid, NormalCoins = normal };
        }

        var shown = new MomotaroShown(command, deeds, lines, 0, spinsWon, null, false, after);
        return Step(bet, shown, source, carried is { } bar ? new MomotaroCarry(bar) : null, orderWaits);
    }

    /// <summary>
    /// A step of the free game — a free spin, or the dog's respin of one (MO4): the blows on the Oni King cost its hearts, each mark of them crossed
    /// (5, 2) adds three spins, its multiplier follows its hearts (×2 · ×5 · ×10), the Oni still standing are held, and its fall pops the GRAND and
    /// ends the game at once. A respin spends no free spin and the King does not move. Public for the tests of the recording.
    /// </summary>
    /// <param name="kingBefore">Where the King stood before this free spin's jump; null for a respin.</param>
    public static Cc30SlotStep FreeStep(CoinBet bet, PlayCommand command, MomotaroSession before, MomotaroDeeds deeds, MomotaroKing? kingBefore)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(deeds);
        var free = before.Free ?? throw new InvalidOperationException("A free step of a session with no free game.");
        var hearts = Math.Max(0, free.Hearts - deeds.Damage);
        var kingTimes = KingMultiplier(hearts);
        var lines = Coins(MomotaroSymbols.LinesOf(deeds.Grid, deeds.Multipliers, kingTimes));
        var marks = free.Marks;
        var spinsWon = 0;
        var jackpot = hearts == 0;

        // The King's fall ends the game at once: a mark its last blows cross adds no spins, none being left to play.
        if (!jackpot)
        {
            foreach (var (mark, at) in new[] { (1, 5), (2, 2) })
            {
                if ((marks & mark) == 0 && hearts <= at)
                {
                    marks |= mark;
                    spinsWon += SpinsAMark;
                }
            }
        }

        var spun = command == PlayCommand.FreeSpin;
        var left = jackpot ? 0 : free.Left - (spun ? 1 : 0) + spinsWon;
        var king = KingOf(deeds.Grid) ?? free.King;
        var played = free with
        {
            Left = left,
            Total = free.Total + spinsWon,
            Played = free.Played + (spun ? 1 : 0),
            King = king,
            Hearts = hearts,
            Struck = deeds.Damage,
            Soldiers = [.. Enumerable.Range(0, deeds.Grid.Count).Where(cell => deeds.Grid[cell] == Oni)],
            Marks = marks,
            WonCoins = checked(free.WonCoins + (spun ? lines : 0)),
            TotalCoins = checked(free.TotalCoins + lines),
            SpinCoins = spun ? lines : checked(free.SpinCoins + lines),
        };
        var phase = jackpot ? MomotaroPhase.Finished
            : spun && deeds.HasDog ? MomotaroPhase.Respin
            : left > 0 ? MomotaroPhase.FreeGame : MomotaroPhase.Finished;
        var after = before with
        {
            Phase = phase,
            Matrix = deeds.Grid,
            Free = played,
            Respins = phase == MomotaroPhase.Respin ? before.Respins + 1 : before.Respins,
        };
        var shown = new MomotaroShown(command, deeds, lines, kingTimes, spinsWon, kingBefore, jackpot, after);
        return Step(bet, shown, OutcomeSource.Drawn, null);
    }

    /// <summary>The Oni King's multiplier by its hearts (MOIMG 3): ×2 at 10–6, ×5 at 5–3, ×10 at 2–0.</summary>
    public static int KingMultiplier(int hearts) => hearts >= 6 ? 2 : hearts >= 3 ? 5 : 10;

    /// <summary>Where the King's block lies on a grid: its first cell by reel; null for a grid with none.</summary>
    public static MomotaroKing? KingOf(IReadOnlyList<MomotaroSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var first = Enumerable.Range(0, grid.Count).FirstOrDefault(cell => grid[cell] == OniKing, -1);
        return first < 0 ? null : new MomotaroKing(MomotaroSymbols.ReelOf(first), MomotaroSymbols.RowOf(first));
    }

    public static MomotaroCarry CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return carries.Of(betLevel) is { } carry
            ? JsonSerializer.Deserialize<MomotaroCarry>(carry, Json) ?? throw new InvalidOperationException($"Bet level {betLevel} carries nothing readable.")
            : MomotaroCarry.Starting;
    }

    /// <summary>Every bet level's bar, level 1 first: what the join's <c>eData</c> tells (<c>gp:</c>).</summary>
    public static IReadOnlyList<int> BarsOf(Cc30SlotCarries carries) =>
        [.. Enumerable.Range(1, Ladder.Coins.Count).Select(level => CarryOf(carries, level).Progress)];

    public static string Write(MomotaroCarry carry) => JsonSerializer.Serialize(carry, Json);

    public static MomotaroSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<MomotaroSession>(state, Json) ?? throw new InvalidOperationException("A Momotaro session that is empty.");
    }

    public static MomotaroShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<MomotaroShown>(shown, Json) ?? throw new InvalidOperationException("A Momotaro step that shows nothing.");
    }

    private Cc30SlotStep FreeSpin(CoinBet bet, MomotaroSession session, MomotaroFree free, IMomotaroChoices choices, IRandomSource random)
    {
        // The King jumps (not on its first spin: it starts where it stands, MOT v 2 "0;0"), then summons below 6 hearts, then the rest is drawn.
        var king = free.Played == 0 ? free.King : MomotaroDraw.Jump(free.King, free.Soldiers, random);
        var drawn = MomotaroDraw.Free(king, free.Soldiers, free.Hearts < 6, free.Jackpot, _odds, random);
        return FreeStep(bet, PlayCommand.FreeSpin, session, MomotaroSkills.Apply(drawn, choices), free.King);
    }

    private static long Coins(IReadOnlyList<LinePay> lines) => lines.Sum(line => line.Value);

    private static Cc30SlotStep Step(CoinBet bet, MomotaroShown shown, OutcomeSource source, MomotaroCarry? carry, bool orderWaits = false) =>
        new(
            bet.Pay(shown.LineCoins),
            shown.Jackpot ? new JackpotPop(JackpotTier.Grand, 0) : null,
            shown.After.Phase switch
            {
                MomotaroPhase.Respin => PlayCommand.Respin,
                MomotaroPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry is null ? null : Write(carry),
            orderWaits);

    /// <summary>The skills' draws, by the odds.</summary>
    private sealed class DrawnChoices(MomotaroOdds odds, IRandomSource random) : IMomotaroChoices
    {
        public MomotaroSide MonkeySide(int cell) => random.NextBelow(2) == 0 ? MomotaroSide.Left : MomotaroSide.Right;

        public MomotaroSymbol MonkeyKind(int cell) => random.NextBelow(2) == 0 ? Peach : Armor;

        public bool MonkeyTurns(int cell, int target) => random.NextBelow(PayRates.Scale) < odds.MonkeyTurnsBp;

        public MomotaroSide PheasantSide(int cell) => random.NextBelow(2) == 0 ? MomotaroSide.Left : MomotaroSide.Right;

        public int PheasantSecondRow(int cell, IReadOnlyList<int> rows) => rows[random.NextBelow(rows.Count)];
    }
}

/// <summary>What an order or the auto-lose lays on a paid spin before the rest is drawn.</summary>
/// <param name="Oni">Momotaro with so many Oni in his cross; null for a spin as drawn.</param>
/// <param name="Dog">The spin shows a dog.</param>
/// <param name="NoDog">The spin shows no dog.</param>
/// <param name="Blank">The spin pays nothing, slays nothing, shows no dog: drawn again until so.</param>
internal sealed record MomotaroLaid(int? Oni, bool Dog, bool NoDog, bool Blank)
{
    public static MomotaroLaid None { get; } = new(null, false, false, false);

    public static MomotaroLaid Empty { get; } = new(null, false, true, true);

    public static MomotaroLaid WithDog { get; } = new(null, true, false, false);

    public static MomotaroLaid Slaying(int oni) => new(oni, false, true, false);
}

/// <summary>Momotaro's draws: a paid spin's grid, a free spin's, what a respin draws again, and the King's jump.</summary>
internal static class MomotaroDraw
{
    public static MomotaroSymbol[] Paid(MomotaroLaid laid, MomotaroGridOdds odds, IRandomSource random)
    {
        var grid = new MomotaroSymbol?[MomotaroSymbols.Cells];
        if (laid.Oni is { } oni)
        {
            // Momotaro where his cross holds them all: a corner's has two cells, an edge's three.
            var room = Enumerable.Range(0, grid.Length).Where(cell => MomotaroSkills.Cross(cell).Count >= oni).ToList();
            var hero = room[random.NextBelow(room.Count)];
            grid[hero] = Hero;
            var cross = MomotaroSkills.Cross(hero).ToList();
            for (var at = 0; at < oni && cross.Count > 0; at++)
            {
                var pick = random.NextBelow(cross.Count);
                grid[cross[pick]] = Oni;
                cross.RemoveAt(pick);
            }
        }

        if (laid.Dog)
        {
            Place(grid, Dog, random);
        }

        Figures(grid, odds, dogs: !laid.NoDog && !laid.Dog, oni: laid.Oni is null, random);
        return Fill(grid, odds, random);
    }

    /// <summary>A respin: Momotaro, the Oni standing and the King stay where they are (CHC:660); every other cell is drawn again, no dog among them (MO1).</summary>
    public static MomotaroSymbol[] Respin(IReadOnlyList<MomotaroSymbol> held, MomotaroGridOdds odds, IRandomSource random)
    {
        var grid = held.Select(symbol => symbol is Hero or Oni or OniKing ? symbol : (MomotaroSymbol?)null).ToArray();
        Figures(grid, odds, dogs: false, oni: false, random);
        return Fill(grid, odds, random);
    }

    /// <summary>
    /// A free spin: the King where it now stands, its soldiers held, below 6 hearts one or two summoned; then the figures and the plain symbols.
    /// An order's GRAND lays Momotaro beside the King and the monkey (his Wild) about it.
    /// </summary>
    public static MomotaroSymbol[] Free(MomotaroKing king, IReadOnlyList<int> soldiers, bool summons, bool jackpot, MomotaroOdds odds, IRandomSource random)
    {
        var grid = new MomotaroSymbol?[MomotaroSymbols.Cells];
        foreach (var cell in king.Cells)
        {
            grid[cell] = OniKing;
        }

        foreach (var cell in soldiers)
        {
            grid[cell] = Oni;
        }

        if (summons)
        {
            var count = Draw(odds.Summoned, random);
            for (var at = 0; at < count; at++)
            {
                Place(grid, Oni, random);
            }
        }

        if (jackpot)
        {
            Place(grid, Hero, random, cell => MomotaroSkills.Cross(cell).Any(target => grid[target] == OniKing));
            Place(grid, Monkey, random, cell => MomotaroSkills.MonkeyReach(cell, MomotaroSide.Full).Any(target => grid[target] == OniKing));
        }

        Figures(grid, odds.Free, dogs: true, oni: false, random);
        return Fill(grid, odds.Free, random);
    }

    /// <summary>The King's jump (MOIMG 3: "di chuyển đến vị trí ngẫu nhiên"): anywhere its block fits but on a soldier; where it stands if none.</summary>
    public static MomotaroKing Jump(MomotaroKing from, IReadOnlyList<int> soldiers, IRandomSource random)
    {
        var places = MomotaroKing.Places.Where(place => !place.Cells.Any(soldiers.Contains)).ToList();
        return places.Count == 0 ? from : places[random.NextBelow(places.Count)];
    }

    // Each figure by its chance, on a free cell, none twice; the paid game's Oni by their count.
    private static void Figures(MomotaroSymbol?[] grid, MomotaroGridOdds odds, bool dogs, bool oni, IRandomSource random)
    {
        foreach (var (figure, bp) in new[] { (Hero, odds.HeroBp), (Dog, dogs ? odds.DogBp : 0), (Monkey, odds.MonkeyBp), (Pheasant, odds.PheasantBp) })
        {
            if (bp > 0 && !grid.Contains(figure) && random.NextBelow(PayRates.Scale) < bp)
            {
                Place(grid, figure, random);
            }
        }

        if (oni)
        {
            var count = Draw(odds.OniCounts, random);
            for (var at = 0; at < count; at++)
            {
                Place(grid, Oni, random);
            }
        }
    }

    private static MomotaroSymbol[] Fill(MomotaroSymbol?[] grid, MomotaroGridOdds odds, IRandomSource random) =>
        [.. grid.Select(symbol => symbol ?? (MomotaroSymbol)odds.Plain.Draw(random))];

    private static void Place(MomotaroSymbol?[] grid, MomotaroSymbol symbol, IRandomSource random, Func<int, bool>? where = null)
    {
        var free = Enumerable.Range(0, grid.Length).Where(cell => grid[cell] is null && (where is null || where(cell))).ToList();
        if (free.Count > 0)
        {
            grid[free[random.NextBelow(free.Count)]] = symbol;
        }
    }

    private static int Draw(IReadOnlyList<int> weights, IRandomSource random)
    {
        var pick = random.NextBelow(weights.Sum());
        for (var at = 0; at < weights.Count; at++)
        {
            pick -= weights[at];
            if (pick < 0)
            {
                return at;
            }
        }

        throw new InvalidOperationException("Weights that sum to nothing.");
    }
}

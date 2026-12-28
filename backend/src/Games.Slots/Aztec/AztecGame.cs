using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.Aztec;

/// <summary>Where a session of Kho Báu Aztec stands: what it waits for.</summary>
public enum AztecPhase : short
{
    Finished = 0,

    /// <summary>The board paid, so it bursts and falls: waiting for the next step of the cascade (<c>rg</c>).</summary>
    Cascade = 1,

    /// <summary>The cascade is over and free spins are left: waiting for a free spin (<c>fg</c>).</summary>
    FreeSpin = 2,
}

/// <summary>The spin types the client knows (T777/C6_AZTEC_Domain.ts <c>SpinType</c>), which go on the wire unchanged.</summary>
public static class AztecSpinTypes
{
    public const short NormalSpin = 1;
    public const short NormalCascade = 4;
    public const short FreeSpin = 21;
    public const short FreeCascade = 22;
}

/// <summary>The kinds of an operator's order for a paid spin of Kho Báu Aztec (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class AztecOrders
{
    /// <summary>The free round: the spin's board is laid with the four Scatters it costs, so the round opens.</summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing: its board is drawn until one pays nothing and buys no round, so the session ends at once.</summary>
    public const short Nothing = 2;
}

/// <summary>What one step of a session showed. The frame the client is sent is built from this and nothing else.</summary>
/// <param name="SpinType">1 a paid spin, 4 its cascade, 21 a free spin, 22 its cascade (<see cref="AztecSpinTypes"/>).</param>
/// <param name="Main">The board's thirty main cells, row 0 at the BOTTOM (<see cref="AztecBoard"/>).</param>
/// <param name="Top">The four cells of the top row.</param>
/// <param name="Boxes">The tall symbols on this board (the wire's <c>extra_box</c>).</param>
/// <param name="BoxesBefore">The tall symbols on the board BEFORE it (the wire's <c>extra_box_before</c>); empty for a spin's opening board.</param>
/// <param name="Transforms">What each box turned into between those two boards (the wire's <c>respin_state.symbol_state_transition</c>).</param>
/// <param name="Wins">What the board paid, by symbol, the step's multiplier included.</param>
/// <param name="Replaced">The main cells of THIS board that burst before the next step; empty when the cascade ends here.</param>
/// <param name="TopReplaced">The cells of the top row that burst before the next step.</param>
/// <param name="Multiplier">What this step was paid at.</param>
/// <param name="Ways">The board's ways.</param>
/// <param name="WaysPerReel">How many symbols each reel showed, left to right.</param>
/// <param name="WonCoins">What this step paid, in coins.</param>
/// <param name="Scatters">How many Scatters stood on it; 0 for a cascade's board, which is never counted.</param>
/// <param name="Awarded">The free spins this step awarded; 0 when it awarded none.</param>
/// <param name="ExtraFromScatter">How many of <paramref name="Awarded"/> came from the Scatters over the fourth.</param>
public sealed record AztecStage(
    short SpinType,
    IReadOnlyList<short> Main,
    IReadOnlyList<short> Top,
    IReadOnlyList<AztecBox> Boxes,
    IReadOnlyList<AztecBox> BoxesBefore,
    IReadOnlyList<AztecTransform> Transforms,
    IReadOnlyList<AztecWin> Wins,
    IReadOnlyList<int> Replaced,
    IReadOnlyList<int> TopReplaced,
    int Multiplier,
    int Ways,
    IReadOnlyList<int> WaysPerReel,
    long WonCoins,
    int Scatters,
    int Awarded,
    int ExtraFromScatter);

/// <summary>
/// A session of Kho Báu Aztec between its steps. 🔴 <paramref name="Main"/>, <paramref name="Top"/> and
/// <paramref name="Boxes"/> are the board the NEXT step will show — a cascade settles its next board the moment it knows what
/// burst, so that the step after it only has to read it — and <paramref name="BoxesBefore"/> with
/// <paramref name="Transforms"/> are what that step must tell the client about the board before it.
/// </summary>
/// <param name="Free">The free round is in play: the step just played was a free spin or one of its cascade's.</param>
/// <param name="FreeLeft">Free spins bought and not yet played.</param>
/// <param name="FreeTotal">The free spins the round has bought in all, retriggers included.</param>
/// <param name="Multiplier">What the next step is paid at.</param>
/// <param name="Cascades">How many steps the cascade in play has run, the spin's own board counted as the first.</param>
/// <param name="SpinWonCoins">What the spin in play has paid with its whole cascade, in coins.</param>
/// <param name="FreeWonCoins">What the free round has paid, in coins.</param>
/// <param name="WonCoins">What the session has paid in all, in coins.</param>
/// <param name="Starved">
/// The auto-lose caught the BOUGHT spin that opened this session. 🔴 The round still opens — it is what the player paid
/// <see cref="AztecGame.BuyPrice"/> spins for, and a switch that took the purchase outright would be theft rather than a
/// losing streak — but every board of it is drawn until it pays nothing, so the whole session pays nothing. It lives in the
/// session's own state and no frame the client is sent carries it.
/// </param>
public sealed record AztecSession(
    int BetLevel,
    int ExtraLevel,
    AztecPhase Phase,
    IReadOnlyList<short> Main,
    IReadOnlyList<short> Top,
    IReadOnlyList<AztecBox> Boxes,
    IReadOnlyList<AztecBox> BoxesBefore,
    IReadOnlyList<AztecTransform> Transforms,
    bool Free,
    int FreeLeft,
    int FreeTotal,
    int Multiplier,
    int Cascades,
    long SpinWonCoins,
    long FreeWonCoins,
    long WonCoins,
    bool Starved);

/// <summary>What one step shows: the step it played and the session after it.</summary>
public sealed record AztecShown(PlayCommand Command, AztecStage Stage, AztecSession After);

/// <summary>
/// Kho Báu Aztec (gid 635, the client's <c>gps_aztec</c>, scenes C6_AZTEC_Loading → C6_AZTEC_Game): six reels of five with a
/// top row of four over the middle four, 2,025 to 32,400 ways, tall symbols two to four cells high that turn gold and then
/// Wild as they win, a cascade that bursts what paid and lets the rest fall, a multiplier that climbs with every win of a
/// spin, and ten free spins for four Scatters — in which the multiplier climbs by two and is kept for the whole round. It has
/// NO jackpot: the lobby tile <c>gp-slot-aztec</c> names no pool at either portal, so it keeps no pool row and pops nothing.
/// It DOES have a buy button, at a price the client fixes (<see cref="BuyPrice"/>).
/// <para>
/// The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The rules and the choice of odds:
/// docs/cong/go88/THIET-KE-SLOT-AZTEC.md; the wire: docs/cong/go88/HOP-DONG-AZTEC.md.
/// </para>
/// </summary>
public sealed class AztecGame : ICc30Slot
{
    public const short Gid = 635;

    /// <summary>How many coins an ordinary spin costs, which makes one coin a twentieth of the bet — the wire's <c>coin_size</c>.</summary>
    public const int CoinsASpin = 20;

    /// <summary>
    /// What a bought free round costs in ordinary spins. 🔴 Measured nowhere: the CLIENT fixes it, showing the player
    /// <c>50 × bet</c> and refusing the purchase against that number (T785/C6_AZTEC_PopupFeatureBuy.ts:43, :56), so the
    /// server charges exactly that and the odds are chosen to make it a fair price (docs/cong/go88/THIET-KE-SLOT-AZTEC.md §5).
    /// </summary>
    public const int BuyPrice = 50;

    /// <summary>What a bought free round costs, in coins.</summary>
    public const int BuyCoins = CoinsASpin * BuyPrice;

    /// <summary>The extra level of an ordinary spin.</summary>
    public const int PlainExtraLevel = 1;

    /// <summary>The extra level of a bought free round: what the client's <c>feature_buy: 1</c> becomes.</summary>
    public const int BuyExtraLevel = 2;

    /// <summary>
    /// The coins of the ten bet levels; one coin is a twentieth of a spin, so a spin costs 1,000 · 2,000 · 5,000 · 10,000 ·
    /// 20,000 · 50,000 · 100,000 · 200,000 · 500,000 · 1,000,000 (the lead's, 2026-12-28). The client's default is 10,000,
    /// which is bet level 4.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [CoinsASpin, BuyCoins], firstExtraKey: PlainExtraLevel);

    /// <summary>The bet level the client opens on, whose spin costs 10,000.</summary>
    public const int DefaultBetLevel = 4;

    // Internal storage, not the wire: the version's own JSON, which only this class and its frames read back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "gps_aztec";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    /// <summary>
    /// None. The captured lobby gives the tile <c>gp-slot-aztec</c> no jackpot of any kind at either portal, and the client
    /// carries no jackpot class: a version with no pool keeps no <c>game.cc30_slot_pool</c> row and takes no line on the
    /// lobby's jackpot board.
    /// </summary>
    public JackpotLadder Jackpots => JackpotLadder.None;

    /// <summary>
    /// Nothing. A session carries nothing to the next: the board, the multiplier and the free round are the paid spin's own
    /// and start again with it.
    /// </summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="AztecOrders"/>); both fit every PLAIN bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(AztecOrders.FreeGame, null),
        new(AztecOrders.Nothing, null),
    ];

    /// <summary>
    /// Both orders fit every plain bet: no plain bet of this version plays differently from another. 🔴 Neither fits a BOUGHT
    /// spin (<see cref="BuyExtraLevel"/>): the free round is what the player has just paid <see cref="BuyPrice"/> spins for,
    /// so "pay nothing" would take the purchase and "free round" is what the spin does anyway. An order that does not fit is
    /// not swallowed — the family leaves it waiting for a spin it fits — so it is still there for the next plain spin.
    ///
    /// 🔴 This is about ORDERS, not the auto-lose, which does reach a bought spin (see <see cref="Spin"/> and
    /// <see cref="AztecSession.Starved"/>): an order names one spin and a bought one is not it, while the auto-lose is a rate
    /// over every spin the player takes, and one a buy button could step over would be a brake that does not hold.
    /// </summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet
            && bet.ExtraLevel == PlainExtraLevel
            && order.Tier is null
            && order.Kind is AztecOrders.FreeGame or AztecOrders.Nothing;
    }

    /// <summary>
    /// The board a step showed, turned the way an operator's page draws it: six reels of SIX rows, row 0 being the top row —
    /// which only the middle four reels have, the outer two filling it with <see cref="Cc30SlotGrid.NoCell"/> — and rows 1 to
    /// 5 the five main rows from the top down. The marks are every cell a tall box covers, so the page can frame them.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var stage = ReadShown(shown).Stage;
        const int rows = AztecBoard.Rows + 1;
        var cells = new short[AztecBoard.Reels * rows];
        for (var reel = 0; reel < AztecBoard.Reels; reel++)
        {
            cells[(reel * rows) + 0] = AztecBoard.HasTop(reel)
                ? stage.Top[reel - AztecBoard.FirstBoxReel]
                : Cc30SlotGrid.NoCell;
            for (var row = 0; row < AztecBoard.Rows; row++)
            {
                cells[(reel * rows) + 1 + (AztecBoard.Rows - 1 - row)] = stage.Main[AztecBoard.At(reel, row)];
            }
        }

        var lit = new SortedSet<int>();
        foreach (var win in stage.Wins)
        {
            foreach (var at in win.Cells)
            {
                lit.Add(Drawn(at / AztecBoard.Rows, at % AztecBoard.Rows, rows));
            }

            foreach (var top in win.TopCells)
            {
                lit.Add(((top + AztecBoard.FirstBoxReel) * rows) + 0);
            }
        }

        var marks = new SortedSet<int>();
        foreach (var box in stage.Boxes)
        {
            for (var row = box.Bottom; row < box.Bottom + box.Height; row++)
            {
                marks.Add(Drawn(box.Reel, row, rows));
            }
        }

        return new Cc30SlotGrid(AztecBoard.Reels, rows, cells, [.. lit], [.. marks], stage.SpinType is AztecSpinTypes.FreeSpin or AztecSpinTypes.FreeCascade);

        static int Drawn(int reel, int row, int rows) => (reel * rows) + 1 + (AztecBoard.Rows - 1 - row);
    }

    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Kho Báu Aztec.", nameof(bet));
        }

        var bought = bet.ExtraLevel == BuyExtraLevel;
        var kind = (short)0;
        OutcomeSource source;
        if (bought)
        {
            if (levers.Order is not null)
            {
                // Fits says no order fits a bought bet, so the store never reads one onto this spin. One here means a caller
                // went round the store: refuse rather than quietly drop the operator's order (CLAUDE.md §3.2 rule 16).
                throw new InvalidOperationException("No order fits a bought spin of Kho Báu Aztec; it waits for a plain one.");
            }

            if (Caught(levers, random))
            {
                kind = AztecOrders.Nothing;
                source = OutcomeSource.AutoLose;
            }
            else
            {
                source = OutcomeSource.Drawn;
            }
        }
        else if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            kind = order.Kind;
            source = OutcomeSource.Forced;
        }
        else if (Caught(levers, random))
        {
            kind = AztecOrders.Nothing;
            source = OutcomeSource.AutoLose;
        }
        else
        {
            source = OutcomeSource.Drawn;
        }

        // 🔴 A bought spin opens the round whatever else happens to it, the auto-lose included: the Scatters are laid on its
        // board so the board tells the player the truth about the round they paid for.
        var plant = bought || kind == AztecOrders.FreeGame ? AztecOdds.ScattersForFree : 0;
        var starved = bought && kind == AztecOrders.Nothing;
        var board = kind == AztecOrders.Nothing
            ? AztecFill.Losing(random, false, plant)
            : AztecFill.Opening(random, false, plant);
        var opened = new AztecSession(
            bet.BetLevel, bet.ExtraLevel, AztecPhase.Cascade,
            board.Main, board.Top, board.Boxes, [], [],
            false, 0, 0, AztecOdds.BaseMultiplier, 0, 0, 0, 0, starved);
        return Played(bet, opened, PlayCommand.NormalSpin, AztecSpinTypes.NormalSpin, true, source, random);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Kho Báu Aztec.");
        switch (session.Phase)
        {
            case AztecPhase.Cascade when command == PlayCommand.Respin:
                // The board, the boxes it turned and what the step before it burst are all settled already: this step only
                // shows them (see AztecSession).
                return Played(
                    bet, session, command, session.Free ? AztecSpinTypes.FreeCascade : AztecSpinTypes.NormalCascade,
                    false, session.Starved ? OutcomeSource.AutoLose : OutcomeSource.Drawn, random);

            case AztecPhase.FreeSpin when command == PlayCommand.FreeSpin:
            {
                // 🔴 A starved session bought its round under an auto-lose: it keeps every spin it paid for and not one of
                // them pays or retriggers, so its boards are drawn until they pay nothing.
                var board = session.Starved ? AztecFill.Losing(random, true) : AztecFill.Opening(random, true);
                var spinning = session with
                {
                    Phase = AztecPhase.Cascade,
                    Main = board.Main,
                    Top = board.Top,
                    Boxes = board.Boxes,
                    BoxesBefore = [],
                    Transforms = [],
                    Free = true,
                    FreeLeft = session.FreeLeft - 1,
                    // The round starts at two and KEEPS what it climbs to: only the first spin of a round sets it.
                    Multiplier = session.Free ? session.Multiplier : AztecOdds.FreeMultiplier,
                    Cascades = 0,
                    SpinWonCoins = 0,
                };
                return Played(
                    bet, spinning, command, AztecSpinTypes.FreeSpin, true,
                    session.Starved ? OutcomeSource.AutoLose : OutcomeSource.Drawn, random);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// One step on the board the session holds: what it shows, what it pays, what bursts on it, and what the session waits
    /// for next — another step of the cascade while the board paid, a free spin once the cascade is over and Scatters have
    /// bought one, and nothing when neither.
    /// </summary>
    private static Cc30SlotStep Played(
        CoinBet bet, AztecSession before, PlayCommand command, short spinType, bool opening, OutcomeSource source, IRandomSource random)
    {
        var board = new AztecBoard(before.Main, before.Top, before.Boxes);
        var multiplier = before.Multiplier;
        var wins = AztecWays.Read(board, multiplier);
        var coins = AztecWays.Coins(wins);

        // 🔴 The session's ceiling. A step that would carry it past is paid only up to it and ends the session, free spins
        // left or not; what each symbol is SHOWN to have paid is cut back with it, so the frame and the books agree.
        var room = AztecOdds.MostSessionCoins - before.WonCoins;
        if (coins > room)
        {
            wins = Trimmed(wins, coins, room);
            coins = AztecWays.Coins(wins);
        }

        var capped = before.WonCoins + coins >= AztecOdds.MostSessionCoins;
        var scatters = opening ? board.Scatters() : 0;
        var extra = scatters > AztecOdds.ScattersForFree ? (scatters - AztecOdds.ScattersForFree) * AztecOdds.ExtraSpinsPerScatter : 0;
        var awarded = scatters >= AztecOdds.ScattersForFree ? AztecOdds.FreeSpins + extra : 0;

        var cascades = before.Cascades + 1;
        var again = coins > 0 && !capped && cascades < AztecOdds.MostCascades;
        var cascade = again ? AztecFill.Next(board, wins, before.Free, random) : null;
        var freeLeft = before.FreeLeft + awarded;
        var phase = again ? AztecPhase.Cascade : freeLeft > 0 && !capped ? AztecPhase.FreeSpin : AztecPhase.Finished;
        var step = (short)(coins > 0 ? (before.Free ? AztecOdds.FreeMultiplierStep : AztecOdds.BaseMultiplierStep) : 0);
        var after = before with
        {
            Phase = phase,
            Main = cascade?.Board.Main ?? board.Main,
            Top = cascade?.Board.Top ?? board.Top,
            Boxes = cascade?.Board.Boxes ?? board.Boxes,
            BoxesBefore = cascade is null ? [] : board.Boxes,
            Transforms = cascade?.Transforms ?? [],
            FreeLeft = phase == AztecPhase.Finished ? 0 : freeLeft,
            FreeTotal = before.FreeTotal + awarded,
            Multiplier = Math.Min(multiplier + step, AztecOdds.MostMultiplier),
            Cascades = cascades,
            SpinWonCoins = checked(before.SpinWonCoins + coins),
            FreeWonCoins = before.Free ? checked(before.FreeWonCoins + coins) : before.FreeWonCoins,
            WonCoins = checked(before.WonCoins + coins),
        };
        var stage = new AztecStage(
            spinType,
            board.Main,
            board.Top,
            board.Boxes,
            before.BoxesBefore,
            before.Transforms,
            wins,
            cascade?.Replaced ?? [],
            cascade?.TopReplaced ?? [],
            multiplier,
            AztecWays.Count(board),
            AztecWays.PerReel(board),
            coins,
            scatters,
            awarded,
            awarded > 0 ? extra : 0);
        return new Cc30SlotStep(
            bet.Pay(coins),
            null,
            phase switch
            {
                AztecPhase.Cascade => PlayCommand.Respin,
                AztecPhase.FreeSpin => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(new AztecShown(command, stage, after), Json),
            source);
    }

    /// <summary>Whether the auto-lose caught this spin.</summary>
    private static bool Caught(Cc30SlotLevers levers, IRandomSource random) =>
        levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp;

    /// <summary>
    /// The wins cut back to what the session has room for, each by its share and the last coin to the richest, so that what
    /// the symbols are shown to have paid adds up to exactly what is booked.
    /// </summary>
    private static IReadOnlyList<AztecWin> Trimmed(IReadOnlyList<AztecWin> wins, long coins, long room)
    {
        if (room <= 0)
        {
            return [];
        }

        var trimmed = new List<AztecWin>(wins.Count);
        var given = 0L;
        foreach (var win in wins)
        {
            var share = checked(win.Coins * room) / coins;
            given += share;
            trimmed.Add(win with { Coins = share });
        }

        if (given < room && trimmed.Count > 0)
        {
            trimmed[0] = trimmed[0] with { Coins = trimmed[0].Coins + (room - given) };
        }

        return [.. trimmed.Where(win => win.Coins > 0)];
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static AztecSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<AztecSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Kho Báu Aztec that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static AztecShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<AztecShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Kho Báu Aztec that shows nothing.");
    }
}

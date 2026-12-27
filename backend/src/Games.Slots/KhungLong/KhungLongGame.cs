using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Games.Slots.KhungLong;

/// <summary>Where a session of Khủng Long stands: what it waits for.</summary>
public enum KhungLongPhase : short
{
    Finished = 0,

    /// <summary>The cascade goes on: waiting for a respin (<c>rg</c>).</summary>
    Respin = 1,

    /// <summary>The cascade is over and free spins are left: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>A special symbol a full flower bar laid on the board, and the cell it went on (the wire's <c>sRwd</c>).</summary>
public sealed record KhungLongReward(short Symbol, int At);

/// <summary>What one step of a session showed.</summary>
/// <param name="Free">Whether the step belongs to the free round: the client's <c>ss</c> tells the four apart.</param>
/// <param name="Size">The board's side, 5 to 7.</param>
/// <param name="Spun">The board as it was filled, before a dinosaur touched it (the wire's <c>mx</c>).</param>
/// <param name="Final">The board the step left (the wire's <c>mx1</c>).</param>
/// <param name="Moves">The script: who walked where, what fired, what the board looked like after each turn.</param>
/// <param name="Pays">What the food collected in the step paid.</param>
/// <param name="MultiplierCoins">What the multipliers collected in it paid, in coins.</param>
/// <param name="WonCoins">What the step paid in all, in coins.</param>
/// <param name="Rewards">The special symbols a full flower bar laid on <paramref name="Spun"/> before the step ran.</param>
/// <param name="Eaten">Every cell the step cleared, ascending: what an operator's page lights.</param>
/// <param name="FreeAwarded">The free spins the step's end awarded; 0 when it awarded none.</param>
public sealed record KhungLongStage(
    bool Free,
    int Size,
    IReadOnlyList<short> Spun,
    IReadOnlyList<short> Final,
    IReadOnlyList<KhungLongMove> Moves,
    IReadOnlyList<KhungLongPay> Pays,
    long MultiplierCoins,
    long WonCoins,
    IReadOnlyList<KhungLongReward> Rewards,
    IReadOnlyList<int> Eaten,
    int FreeAwarded);

/// <summary>
/// A session of Khủng Long between its steps: the board it stands on, both bars, the free round, and what it has paid.
/// Everything here is the ONE paid spin's: the next paid spin opens a session of five reels of five at level one again.
/// </summary>
/// <param name="Bar">The flower bar, 0 to <see cref="KhungLongOdds.BarFull"/> and over: it is shown full, and spent on the step after.</param>
/// <param name="Scatters">The Scatters collected and not yet spent on a free round.</param>
/// <param name="Respins">Every respin the session has taken, over all its spins (the wire's <c>rta</c>).</param>
/// <param name="SpinWonCoins">What the spin in play has paid with its whole cascade, in coins (the wire's <c>cwa</c>).</param>
/// <param name="FreeWonCoins">What the free round has paid, in coins (the wire's <c>fa</c>).</param>
/// <param name="WonCoins">What the session has paid in all, in coins (the wire's <c>wat</c>).</param>
/// <param name="RewardWaiting">The bar filled and its symbols are not on the board yet: the next step lays them.</param>
/// <param name="InFree">The free round is in play, its last cascade included.</param>
/// <param name="Awarded">
/// The flower bar has already given its symbols on the spin in play. 🔴 It gives them ONCE a spin: the symbols it scatters are
/// eaten where they land, and what they feed goes back on the bar, so a bar free to fill and give again inside one cascade
/// feeds itself — the measured sessions ran to the brake. "Ở cuối mỗi vòng quay" is also what the rule page says
/// (Sprites/9809_Content_SymbolCollectionProgress.png).
/// </param>
/// <param name="MealsLeft">
/// How many more of this spin's steps are fed. The length of a cascade is drawn before its first board is built
/// (<see cref="KhungLongOdds.StepWeights"/>); when this reaches nothing the next board is filled with food no dinosaur beside
/// it hunts, nothing is eaten on it, and the cascade ends there.
/// </param>
/// <param name="Showed">
/// An erupting volcano is standing on a board the player has seen whole, so the next step is the one that blows it. 🔴 The
/// client runs the eruption itself, and only off a board it was sent with NO cleared cell on it and a flower bar under full
/// (T461/GameDataStore9809.ts:62-67 guards _getExplodeInfo with <c>!mx1.includes("E")</c> and <c>bcnt &lt; 30</c>). Blowing the
/// volcano on the very next step would never give it one: the cells would simply be gone and the board a size larger, with no
/// eruption played. So a volcano eaten costs ONE quiet step - fall, fill, nobody eats - and the step after that blows it, which
/// is what the recording shows as well (REC steps 10, 11 and 12; docs/cong/go88/HOP-DONG-KHUNG-LONG.md §7).
/// </param>
/// <param name="Forced">
/// An operator ordered the free round on the spin in play and it is not open yet. 🔴 The three Scatters are laid in meals so
/// the board tells the truth, but a dinosaur of another colour whose own meal touches one eats it first on about one spin in a
/// hundred, and that Scatter is gone: the order would silently not fire. So the order is kept here and the round is opened at
/// the cascade's end whatever was collected. Nothing else sets it: a drawn free round and a retrigger ride on the Scatters.
/// </param>
public sealed record KhungLongSession(
    int BetLevel,
    int ExtraLevel,
    KhungLongPhase Phase,
    int Size,
    IReadOnlyList<short> Cells,
    IReadOnlyList<int> Levels,
    int Bar,
    int Scatters,
    int FreeLeft,
    int FreeTotal,
    int Respins,
    long SpinWonCoins,
    long FreeWonCoins,
    long WonCoins,
    bool RewardWaiting,
    bool InFree,
    int MealsLeft,
    bool Awarded,
    bool Forced,
    bool Showed);

/// <summary>What one step shows: the step it played and the session after it. The frame is built from this alone.</summary>
public sealed record KhungLongShown(PlayCommand Command, KhungLongStage Stage, KhungLongSession After);

/// <summary>The kinds of an operator's order for a paid spin of Khủng Long (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class KhungLongOrders
{
    /// <summary>The free round: the paid spin's board carries three Scatters in meals, so the dinosaurs collect them and the round opens.</summary>
    public const short FreeGame = 1;

    /// <summary>A spin that pays nothing: every dinosaur is filled in beside food it does not hunt, so nothing is eaten and the session ends at once.</summary>
    public const short Nothing = 2;
}

/// <summary>
/// Khủng Long (gid 633, the client's bundle ktek_slotv3_9809, service "9809"): a square board of five that grows to seven,
/// four dinosaurs that walk over everything of their own colour they can reach and eat it, the cells above falling into the
/// holes and the cascade running on; food that climbs three levels, a flower bar that scatters special symbols when it fills,
/// and five free spins for every three Scatters. It has NO jackpot — the bundle carries no jackpot class and its lobby tile
/// names no pool — so it keeps no pool row and pops nothing. The rules alone: no clock, no I/O, no randomness of its own
/// (CLAUDE.md §8). The rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md; the wire comes with the frames.
/// </summary>
public sealed class KhungLongGame : ICc30Slot
{
    public const short Gid = 633;

    /// <summary>
    /// The coins of the ten bet levels; one coin is a twentieth of a spin, so a spin costs 1,000 · 2,000 · 5,000 · 10,000 ·
    /// 20,000 · 50,000 · 100,000 · 200,000 · 500,000 · 1,000,000. The recorded trial session proves the seventh: <c>bId</c>
    /// "70" takes the wallet from 10,000,000 to 9,900,000, and a line of four fish at two coins each pays 40,000
    /// (_frompack/9809_Tutorial_VND.json step 0, "4O;40000.0;4;1;2"), which is a coin of 5,000.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [CoinsASpin], firstExtraKey: 0);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9809";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    /// <summary>
    /// None. The bundle has no jackpot class and no <c>JP_NAMES</c>, the captured lobby gives the tile <c>kts_9809</c> an empty
    /// <c>jackPotType</c> at both portals, and the recorded trial session carries <c>"trialJpl": []</c>. A version with no pool
    /// keeps no <c>game.cc30_slot_pool</c> row and takes no line on the lobby's jackpot board.
    /// </summary>
    public JackpotLadder Jackpots => JackpotLadder.None;

    /// <summary>
    /// Nothing. A session of Khủng Long carries nothing to the next: both bars, the board's size and the food levels are the
    /// paid spin's own and start again with it (T463/NormalGameDirectorModule9809.js:140-151, where a paid spin resets both bars).
    /// </summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="KhungLongOrders"/>); both fit every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(KhungLongOrders.FreeGame, null),
        new(KhungLongOrders.Nothing, null),
    ];

    /// <summary>Both orders fit every bet: no bet of this version plays differently from another.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet
            && order.Tier is null
            && order.Kind is KhungLongOrders.FreeGame or KhungLongOrders.Nothing;
    }

    /// <summary>
    /// The board the step was filled with, and the cells its dinosaurs cleared. The board is square, so its reels and rows are
    /// both the side it had at that step — a session that grew keeps the larger one for the rest of its steps. No marks: this
    /// version wears no sub-symbol over a cell.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var stage = ReadShown(shown).Stage;
        return new Cc30SlotGrid(stage.Size, stage.Size, stage.Spun, stage.Eaten, [], stage.Free);
    }

    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Khủng Long.", nameof(bet));
        }

        var kind = (short)0;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            kind = order.Kind;
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            kind = KhungLongOrders.Nothing;
            source = OutcomeSource.AutoLose;
        }
        else
        {
            source = OutcomeSource.Drawn;
        }

        // How long the cascade runs and whether the free round opens are both settled here, before the first board is built.
        var opens = kind == KhungLongOrders.FreeGame
            || (kind == 0 && KhungLongOdds.Comes(KhungLongOdds.FreeBp, random));
        var steps = kind == KhungLongOrders.Nothing ? 0 : KhungLongOdds.Pick(KhungLongOdds.StepWeights, random);
        if (opens)
        {
            steps = Math.Max(steps, 1);
        }

        var board = KhungLongFill.Opening(random, steps > 0, opens ? KhungLongOdds.ScattersForFree : 0);
        // An ordered free round is finished the moment its three Scatters are on the board in meals: the dinosaurs eat them in
        // this very step, and the round opens when the cascade they start runs out. A board too crowded to take all three
        // leaves the order waiting for a spin it fits.
        var unfilled = kind == KhungLongOrders.FreeGame
            && board.Cells.Count(cell => cell == Scatter) < KhungLongOdds.ScattersForFree;
        var opened = new KhungLongSession(
            bet.BetLevel, bet.ExtraLevel, KhungLongPhase.Finished, board.Size, board.Cells, board.Levels,
            0, 0, 0, 0, 0, 0, 0, 0, false, false, Math.Max(steps - 1, 0), false,
            kind == KhungLongOrders.FreeGame && !unfilled, false);
        return Played(bet, opened, PlayCommand.NormalSpin, board, [], 0, source, kind, unfilled, random);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Khủng Long.");
        var standing = new KhungLongBoard(session.Size, session.Cells, session.Levels);
        switch (session.Phase)
        {
            case KhungLongPhase.Respin when command == PlayCommand.Respin:
            {
                // What this step of the cascade is for, in the order the client can draw it. A volcano waiting to blow is shown
                // whole first (KhungLongSession.Showed) and blown on the step after; the flower bar's symbols go down before
                // that showing, because a full bar makes the client skip the eruption it would otherwise play.
                var blowing = standing.Erupting() && session.Showed;
                var showing = standing.Erupting() && !session.Showed && !session.RewardWaiting;
                var fed = !showing && session.MealsLeft > 0 && session.Respins < KhungLongOdds.CalmAfter;
                var board = (blowing ? standing.Blown() : standing).Fallen();
                board = KhungLongFill.Filled(board, session.InFree, fed, random);
                var rewards = Array.Empty<KhungLongReward>();
                var spent = 0;
                if (session.RewardWaiting)
                {
                    (board, rewards) = Rewarded(board, random);
                    spent = KhungLongOdds.BarFull;
                }

                var spinning = session with
                {
                    Respins = session.Respins + 1,
                    MealsLeft = fed ? session.MealsLeft - 1 : session.MealsLeft,
                    Awarded = session.Awarded || spent > 0,
                    Showed = showing,
                };
                return Played(bet, spinning, command, board, rewards, spent, OutcomeSource.Drawn, 0, false, random);
            }

            case KhungLongPhase.FreeGame when command == PlayCommand.FreeSpin:
            {
                var again = KhungLongOdds.Comes(KhungLongOdds.FreeRetriggerBp, random);
                var steps = KhungLongOdds.Pick(KhungLongOdds.FreeStepWeights, random);
                if (again)
                {
                    steps = Math.Max(steps, 1);
                }

                var board = KhungLongFill.FreeOpening(standing, random, steps > 0, again ? KhungLongOdds.ScattersForFree : 0);
                var spinning = session with
                {
                    FreeLeft = session.FreeLeft - 1,
                    SpinWonCoins = 0,
                    InFree = true,
                    MealsLeft = Math.Max(steps - 1, 0),
                    Awarded = false,
                    Forced = false,
                    Showed = false,
                };
                return Played(bet, spinning, command, board, [], 0, OutcomeSource.Drawn, 0, false, random);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// One step on a board already filled: the dinosaurs eat, both bars take what they collected, and what the session waits
    /// for next is settled — another respin while anything is left to do, a free spin once the cascade is over and the Scatters
    /// have bought one, and nothing when neither.
    /// </summary>
    private static Cc30SlotStep Played(
        CoinBet bet,
        KhungLongSession before,
        PlayCommand command,
        KhungLongBoard board,
        IReadOnlyList<KhungLongReward> rewards,
        int barSpent,
        OutcomeSource source,
        short ordered,
        bool unfilled,
        IRandomSource random)
    {
        var spun = board.Cells.ToArray();
        var turn = KhungLongRound.Run(board, random);
        var free = before.InFree;
        var bar = before.Bar - barSpent + turn.Points;
        var scatters = before.Scatters + turn.Scatters;
        var spinWon = checked(before.SpinWonCoins + turn.Coins);
        var won = checked(before.WonCoins + turn.Coins);
        var freeWon = free ? checked(before.FreeWonCoins + turn.Coins) : before.FreeWonCoins;

        // The cascade runs on while there is anything left to do: a mouthful to fall into, a volcano waiting to blow, or a
        // full bar whose symbols still have to be laid on a board. The brake ends it whatever is left (KhungLongOdds.MostRespins).
        var waiting = bar >= KhungLongOdds.BarFull && !before.Awarded;
        var again = (turn.Ate || turn.Board.Erupting() || waiting) && before.Respins < KhungLongOdds.MostRespins;

        var freeLeft = before.FreeLeft;
        var freeTotal = before.FreeTotal;
        var awarded = 0;
        if (!again)
        {
            while (scatters >= KhungLongOdds.ScattersForFree)
            {
                scatters -= KhungLongOdds.ScattersForFree;
                awarded += KhungLongOdds.FreeSpins;
            }

            // An operator's order is a promise, not a chance: the round opens here even if a Scatter was eaten by the wrong mouth.
            if (before.Forced && awarded == 0)
            {
                awarded = KhungLongOdds.FreeSpins;
            }

            freeLeft += awarded;
            freeTotal += awarded;
            free = free || awarded > 0;
        }

        var phase = again ? KhungLongPhase.Respin : freeLeft > 0 ? KhungLongPhase.FreeGame : KhungLongPhase.Finished;
        var after = new KhungLongSession(
            before.BetLevel,
            before.ExtraLevel,
            phase,
            turn.Board.Size,
            turn.Board.Cells,
            turn.Board.Levels,
            bar,
            scatters,
            freeLeft,
            freeTotal,
            before.Respins,
            spinWon,
            freeWon,
            won,
            again && waiting,
            free && phase != KhungLongPhase.Finished,
            before.MealsLeft,
            before.Awarded,
            before.Forced && again,
            // Shown when the client's own guard says it was - an erupting volcano standing on the board this step leaves, no
            // cell cleared on it, and the bar it is sent with under full (T461/GameDataStore9809.ts:62-67) - or when this step
            // was the quiet one laid on for it (before.Showed, set in Advance). 🔴 The second half is what bounds it: a quiet
            // board can still feed somebody (KhungLongFill.Pad's last resort), and a volcano that waited for a board nobody
            // ate from waited for ever - the measured sessions ran straight into the brake. One quiet step an eruption, no
            // more, and if that one fed somebody the player misses this eruption's animation rather than the cascade's end.
            turn.Board.Erupting() && (before.Showed || (!turn.Ate && bar < KhungLongOdds.BarFull)));
        var stage = new KhungLongStage(
            before.InFree,
            board.Size,
            spun,
            turn.Board.Cells,
            turn.Moves,
            turn.Pays,
            turn.MultiplierCoins,
            turn.Coins,
            rewards,
            turn.Eaten,
            awarded);
        var waits = ordered switch
        {
            KhungLongOrders.FreeGame => unfilled,
            KhungLongOrders.Nothing => turn.Coins > 0,
            _ => false,
        };
        return new Cc30SlotStep(
            bet.Pay(turn.Coins),
            null,
            phase switch
            {
                KhungLongPhase.Respin => PlayCommand.Respin,
                KhungLongPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(new KhungLongShown(command, stage, after), Json),
            source,
            null,
            waits);
    }

    /// <summary>
    /// The special symbols a full flower bar scatters over the board: each takes a cell of plain food, so what it does happens
    /// where the dinosaurs are already walking (Sprites/9809_Content_SymbolCollectionProgress.png). They are laid on the board
    /// the step is about to run, and the step tells where they went.
    /// </summary>
    private static (KhungLongBoard Board, KhungLongReward[] Rewards) Rewarded(KhungLongBoard board, IRandomSource random)
    {
        var plain = new List<int>();
        for (var at = 0; at < board.Cells.Count; at++)
        {
            if (IsFood(board.Cells[at]))
            {
                plain.Add(at);
            }
        }

        var cells = board.Cells.ToArray();
        var rewards = new List<KhungLongReward>();
        for (var laid = 0; laid < KhungLongOdds.BarRewards && plain.Count > 0; laid++)
        {
            var at = plain[random.NextBelow(plain.Count)];
            plain.Remove(at);
            var symbol = KhungLongOdds.BarRewardWeights[
                KhungLongOdds.Pick([.. KhungLongOdds.BarRewardWeights.Select(weight => weight.Weight)], random)].Symbol;
            cells[at] = symbol;
            rewards.Add(new KhungLongReward(symbol, at));
        }

        return (board.With(cells), [.. rewards]);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static KhungLongSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<KhungLongSession>(state, Json)
            ?? throw new InvalidOperationException("A session of Khủng Long that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static KhungLongShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<KhungLongShown>(shown, Json)
            ?? throw new InvalidOperationException("A step of Khủng Long that shows nothing.");
    }
}

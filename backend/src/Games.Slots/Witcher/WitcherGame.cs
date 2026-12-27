using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.Witcher;

/// <summary>Where a Witcher session stands: what it waits for.</summary>
public enum WitcherPhase : short
{
    Finished = 0,

    /// <summary>Three Scatters: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,
}

/// <summary>
/// A Witcher play session between its steps: the paid spin it opened with, and the free game in play.
/// </summary>
/// <param name="Matrix">The paid spin's cells: what a resumed session shows as its <c>normalGameMatrix</c>.</param>
/// <param name="Wins">The paid spin's ways (<c>normalGamePayLines</c>).</param>
/// <param name="Swords">The paid spin's twin swords (<c>extend.subSym1</c>).</param>
/// <param name="Multiplier">What a wild of Triss and Yennefer counts for on the next free spin (<c>extend.fwm</c>).</param>
/// <param name="Bar">The marks of the magic bar (<c>extend.fmbl</c>).</param>
/// <param name="FreeWonCoins">What the free spins have paid so far, in coins (<c>freeGameWinAmount</c>).</param>
/// <param name="LastFree">The free spin played last; null while the free game has had none.</param>
public sealed record WitcherSession(
    int BetLevel,
    int ExtraLevel,
    WitcherPhase Phase,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<WayWin> Wins,
    IReadOnlyList<int> Swords,
    int FreeLeft,
    int FreeTotal,
    int Multiplier,
    int Bar,
    long FreeWonCoins,
    WitcherFreeSpin? LastFree);

/// <summary>What one step of a Witcher session shows: what it did, and the session after it. The frame is built from this alone.</summary>
/// <param name="Spin">The paid spin, on <see cref="PlayCommand.NormalSpin"/>.</param>
/// <param name="Free">The free spin, on <see cref="PlayCommand.FreeSpin"/>.</param>
public sealed record WitcherShown(PlayCommand Command, WitcherSpin? Spin, WitcherFreeSpin? Free, WitcherSession After);

/// <summary>The kinds of an operator's order for a Witcher paid spin (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class WitcherOrders
{
    /// <summary>The twin swords on all five reels: the jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// The Witcher (gid 620, the client's bundle ktek_slot_9985, service "9985"): five reels of three, 243 ways, Geralt's wild
/// filling reel 1, eight free spins with Geralt on reel 3 and the multiplying wild of Triss and Yennefer on reels 1 and 5, and
/// one jackpot that the twin swords pop. The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire:
/// docs/cong/go88/HOP-DONG-WITCHER.md; the rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-WITCHER.md.
/// </summary>
public sealed class WitcherGame : ICc30Slot
{
    public const short Gid = 620;

    /// <summary>
    /// The coins of the five bet levels. One coin is a twentieth of a spin (Config9985.js TOTAL_BET_CREDIT 20), so a spin costs
    /// 1,000 · 5,000 · 10,000 · 30,000 · 100,000 — the mocs Info_1.png names ("50 | 250 | 500 … 1,000 | 5,000 | 10,000"). Five
    /// levels, which is what the client's jackpot history offers tabs for (Config9985.js BET_IDS "10-20-30-40-50").
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 250, 500, 1_500, 5_000], [20], firstExtraKey: 0);

    /// <summary>
    /// "Săn Tiền Thưởng" (Info_4.png), the one jackpot: a seed of 10,000 coins of <see cref="PoolLevel"/> — 500,000 — fed 1 % of every
    /// paid spin's bet, whatever level it was staked at.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, 10_000, 100)]);

    /// <summary>
    /// 🔴 ONE pool for every bet level, not one a level: the client reads a single key — <c>Jackpot9985.renderJackpot</c> takes
    /// <c>jackpotData[JP_NAMES[0]]</c>, the bare "GRAND" (T553/Jackpot9985.js:20-31), so the wire key is <c>TWITCHER_JP_GRAND</c>
    /// (WitcherFrames.PoolKeyOf; the recorded frames' trialJpl spell it so) — and <c>jud</c> goes out on the channel every player
    /// shares, where one key cannot hold a number of one level. The lobby says the same: all four bet tabs of kts_9985 read the one
    /// key TWITCHER_JP_GRAND. The pool is the level-1 one, so its seed is 10,000 × 50 = 500,000 and a pop at any level leaves it there.
    /// </summary>
    public const int PoolLevel = 1;

    /// <summary>The bet that one pool belongs to: level <see cref="PoolLevel"/> at the version's only extra level.</summary>
    public static readonly CoinBet PoolOwner = Ladder.At(PoolLevel, Ladder.FirstExtraKey)!.Value;

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9985";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>The Witcher carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// What an operator may order of a paid spin (<see cref="WitcherOrders"/>): the pop of the one jackpot, the free game, or a spin
    /// that pays nothing. Every one of them fits every bet of the ladder.
    /// </summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(WitcherOrders.Jackpot, JackpotTier.Grand),
        new(WitcherOrders.FreeGame, null),
        new(WitcherOrders.Nothing, null),
    ];

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>
    /// The grid of a paid spin (<see cref="PlayCommand.NormalSpin"/>) or of a free spin (<see cref="PlayCommand.FreeSpin"/>): the
    /// fifteen cells, the cells the ways paid on, and where the twin swords landed. The Witcher shows a grid on nothing else.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        if (step.Spin is { } spin)
        {
            // Only Geralt is wild in the paid game, as WitcherSpin.Read reads it.
            return Grid(spin.Matrix, spin.Wins, spin.Swords, [new WildCount(WitcherSymbols.Geralt, 1)], free: false);
        }

        return step.Free is { } free
            ? Grid(free.Matrix, free.Wins, [], [new WildCount(WitcherSymbols.Geralt, 1), new WildCount(WitcherSymbols.Magic, free.Multiplier)], free: true)
            : null;
    }

    private static Cc30SlotGrid Grid(
        IReadOnlyList<short> matrix, IReadOnlyList<WayWin> wins, IReadOnlyList<int> marks, WildCount[] wilds, bool free)
    {
        var cells = matrix.ToArray();
        var lit = new SortedSet<int>();
        foreach (var win in wins)
        {
            foreach (var at in WitcherSymbols.Table.Lit(cells, WitcherSymbols.Rows, win, wilds))
            {
                lit.Add(at);
            }
        }

        return new Cc30SlotGrid(WitcherSymbols.Reels, WitcherSymbols.Rows, cells, [.. lit], [.. marks.Order()], free);
    }

    /// <summary>The one pool every bet level plays for (<see cref="PoolLevel"/>).</summary>
    public CoinBet PoolBet(CoinBet bet) => PoolOwner;

    /// <summary>Every order fits every bet: the game has one jackpot, and every level plays for it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            WitcherOrders.Jackpot => order.Tier == JackpotTier.Grand,
            WitcherOrders.FreeGame or WitcherOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): the Witcher reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of the Witcher.", nameof(bet));
        }

        WitcherSpin spin;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                WitcherOrders.Jackpot => WitcherSpin.DrawJackpot(random),
                WitcherOrders.FreeGame => WitcherSpin.DrawFreeGame(random),
                _ => WitcherSpin.DrawBlank(random),
            };
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = WitcherSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = WitcherSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, WitcherSpin spin, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var free = spin.OpensFreeGame ? WitcherSpin.FreeSpins : 0;
        var session = new WitcherSession(
            bet.BetLevel,
            bet.ExtraLevel,
            free > 0 ? WitcherPhase.FreeGame : WitcherPhase.Finished,
            spin.Matrix,
            spin.Wins,
            spin.Swords,
            free,
            free,
            WitcherFreeSpin.FirstMultiplier,
            0,
            0,
            null);
        var pop = spin.PopsJackpot ? new JackpotPop(JackpotTier.Grand, 0) : null;
        return Step(bet.Pay(spin.WonCoins), pop, new WitcherShown(PlayCommand.NormalSpin, spin, null, session), source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        if (session.Phase != WitcherPhase.FreeGame || command != PlayCommand.FreeSpin)
        {
            return null;
        }

        return FreeSpun(session, WitcherFreeSpin.Draw(random, session.Multiplier, session.Bar, session.FreeLeft - 1));
    }

    /// <summary>The free spin's step on an open session: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeSpun(WitcherSession session, WitcherFreeSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of the Witcher.");
        var after = session with
        {
            Phase = spin.Left > 0 ? WitcherPhase.FreeGame : WitcherPhase.Finished,
            FreeLeft = spin.Left,
            Multiplier = spin.MultiplierAfter,
            Bar = spin.BarAfter,
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
            LastFree = spin,
        };
        return Step(bet.Pay(spin.WonCoins), null, new WitcherShown(PlayCommand.FreeSpin, null, spin, after), OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static WitcherSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<WitcherSession>(state, Json) ?? throw new InvalidOperationException("A Witcher session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static WitcherShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<WitcherShown>(shown, Json) ?? throw new InvalidOperationException("A Witcher step that shows nothing.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, WitcherShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            shown.After.Phase == WitcherPhase.FreeGame ? PlayCommand.FreeSpin : null,
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}

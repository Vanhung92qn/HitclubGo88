using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.NguLong;

/// <summary>Where a Ngũ Long session stands: what it waits for.</summary>
public enum NguLongPhase : short
{
    Finished = 0,

    /// <summary>Waiting for the player to pick a dragon (<c>fo</c>): the free game has opened, or a free spin has retriggered it.</summary>
    FreeOption = 1,

    /// <summary>Waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 2,
}

/// <summary>A Ngũ Long play session between its steps: the paid spin it opened with, and the free game in play.</summary>
/// <param name="Paid">The paid spin's board: what every frame of the session shows as its <c>normalGame*</c>.</param>
/// <param name="LastFree">The free spin played last, which every later frame shows as its <c>freeGame*</c>; null while the free game has had none.</param>
/// <param name="Dragon">The dragon in play, as the client's <c>extend.fgoi</c>; 0 before the first pick. The mystery dragon is never this: the one it drew is.</param>
/// <param name="FreeLeft">Free spins still to come, as the client's <c>freeGameRemain</c>.</param>
/// <param name="FreeTotal">Free spins the session has granted in all, as the client's <c>freeGameTotal</c>.</param>
/// <param name="OptionOwed">
/// Whether a pick is owed, as the client's <c>extend.fsor</c>: set by the paid spin that opens the free game and by a free spin that
/// retriggers it, and cleared by the pick. A retrigger is taken up only once the batch in play runs out, as the recorded frames show.
/// </param>
/// <param name="FreeWonCoins">What the free spins have paid so far, in coins of the pay table (<c>freeGameWinAmount</c>).</param>
public sealed record NguLongSession(
    int BetLevel,
    int ExtraLevel,
    NguLongPhase Phase,
    NguLongSpin Paid,
    NguLongSpin? LastFree,
    int Dragon,
    int FreeLeft,
    int FreeTotal,
    bool OptionOwed,
    long FreeWonCoins);

/// <summary>What one step of a Ngũ Long session shows: what it did, and the session after it. The frame is built from this alone.</summary>
/// <param name="Spin">The spin this step drew; null for a pick, which draws none and re-shows the board before it.</param>
/// <param name="Granted">The free spins a pick granted, as the client's <c>lastEvent.freeSpinOptionResult.fg</c>; 0 for a step that is not a pick.</param>
public sealed record NguLongShown(PlayCommand Command, NguLongSpin? Spin, int Granted, NguLongSession After);

/// <summary>The kinds of an operator's order for a Ngũ Long paid spin (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class NguLongOrders
{
    /// <summary>The jackpot symbol on the reels a tier takes: the named jackpot pops.</summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters from reel 1: the free game opens, and the player picks a dragon.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Ngũ Long — "5 Dragon" (gid 627, the client's bundle ktek_slot_9987, service "9987"): five reels of three, 243 ways read from
/// reel 1, a wild on reels 2, 3 and 4 that carries one of nine multipliers, a free game of the player's chosen dragon on a board
/// whose three middle reels grow to four rows, and two jackpots — KIM TÀI and NGÂN LỘC — that a run of the jackpot symbol pops.
/// The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire: docs/cong/go88/HOP-DONG-NGU-LONG.md; the
/// rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md.
/// </summary>
public sealed class NguLongGame : ICc30Slot
{
    public const short Gid = 627;

    /// <summary>
    /// The coins of the five bet levels ("Giá Xu"). A spin stakes fifty of them at the lowest extra level, so it costs
    /// 250 · 2,500 · 10,000 · 50,000 · 250,000 — exactly the client's own steps (Config9987.js STEPS), and what the recorded frames
    /// staked. The extra levels ("Cược Xu") are the client's EXTRA_BET_STEPS 1, 2, 4, 6 and 10 of those fifty coins.
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [5, 50, 200, 1_000, 5_000],
        [NguLongSpin.Credits, 2 * NguLongSpin.Credits, 4 * NguLongSpin.Credits, 6 * NguLongSpin.Credits, 10 * NguLongSpin.Credits]);

    /// <summary>
    /// KIM TÀI and NGÂN LỘC (Info_page6.png): seeds of 200,000 and 2,000 coins of <see cref="PoolBet"/>'s coin — 10 million to 100
    /// million, and 100,000 to a million — fed 1 % and 0.5 % of every paid spin's bet. The two shares are the recorded server's to
    /// the coin: a 50,000 bet fed its Major 250 and its Grand 500, a 500,000 bet 2,500 and 5,000.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Major, 2_000, 50), (JackpotTier.Grand, 200_000, 100)]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9987";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Ngũ Long carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>
    /// What an operator may order of a paid spin (<see cref="NguLongOrders"/>): the pop of either jackpot, the free game, or a spin
    /// that pays nothing. Every one of them fits every bet of the ladder.
    /// </summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(NguLongOrders.Jackpot, JackpotTier.Grand),
        new(NguLongOrders.Jackpot, JackpotTier.Major),
        new(NguLongOrders.FreeGame, null),
        new(NguLongOrders.Nothing, null),
    ];

    /// <summary>
    /// 🔴 The pools are keyed by the EXTRA level, not the bet level. The client's jackpot panel indexes its key by the extra bet
    /// (Jackpot9987.js:36-58 overrides <c>renderJackpot</c> to take <c>findKeyByValue(extraSteps, currentExtraBetData)</c>, where its
    /// parent T322/Jackpot.js:98-112 takes the bet level), and the recorded server fed the pools the same way: a spin of
    /// <c>betId</c> "41" — bet level 4, extra level 1 — moved FDRAGON_JP_1_*, and one of "52" moved FDRAGON_JP_2_*. Info_page6.png
    /// says it in words: raising Cược Xu multiplies the jackpot's value, while raising Giá Xu only makes its symbol likelier
    /// (<see cref="NguLongReels.JackpotOf"/>).
    /// The answer therefore names the extra level as its bet level, and carries that level's coins so the seeds climb with it: at the
    /// top extra level the Grand seeds at 100 million, which is what the lobby's own jackPotDefault promises. What a spin FEEDS the
    /// pools is still a share of what it really staked.
    /// </summary>
    public CoinBet PoolBet(CoinBet bet) => new(bet.ExtraLevel, bet.ExtraLevel, bet.Coins, 1);

    /// <summary>Every order fits every bet: both jackpots are played for at every level.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            NguLongOrders.Jackpot => order.Tier is JackpotTier.Grand or JackpotTier.Major,
            NguLongOrders.FreeGame or NguLongOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>
    /// The grid of a paid spin or of a free spin: its cells, the cells its wins paid on — the Scatter's own run counted, because it
    /// pays — and where the jackpot symbol landed. A pick among the dragons draws no board of its own, so it shows no grid.
    /// </summary>
    /// <remarks>
    /// A free spin's board is the rectangle <see cref="NguLongSymbols.FreeRows"/> tall that the rules keep it as: reel 1 and reel 5
    /// show three rows, so their last cell is <see cref="Cc30SlotGrid.NoCell"/>. A paid spin's is three rows, every cell real.
    /// </remarks>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        if (ReadShown(shown).Spin is not { } spin)
        {
            return null;
        }

        var cells = spin.Matrix.ToArray();
        var rows = spin.RowsOf;
        var lit = new SortedSet<int>();
        foreach (var win in spin.Wins)
        {
            foreach (var at in NguLongSymbols.Table.Lit(cells, rows, win, [new WildCount(NguLongSymbols.Wild, 1)]))
            {
                lit.Add(at);
            }
        }

        if (NguLongSymbols.ScatterBets(spin.Scatters) > 0)
        {
            for (var cell = 0; cell < spin.Scatters * rows; cell++)
            {
                if (cells[cell] == NguLongSymbols.Scatter)
                {
                    lit.Add(cell);
                }
            }
        }

        return new Cc30SlotGrid(NguLongSymbols.Reels, rows, cells, [.. lit], [.. spin.Jackpot], spin.Free);
    }

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): Ngũ Long reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Ngũ Long.", nameof(bet));
        }

        NguLongSpin spin;
        OutcomeSource source;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            spin = order.Kind switch
            {
                NguLongOrders.Jackpot => NguLongSpin.DrawJackpot(random, bet.BetLevel, order.Tier!.Value),
                NguLongOrders.FreeGame => NguLongSpin.DrawFreeGame(random, bet.BetLevel),
                _ => NguLongSpin.DrawBlank(random, bet.BetLevel),
            };
            source = OutcomeSource.Forced;
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = NguLongSpin.DrawBlank(random, bet.BetLevel);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = NguLongSpin.Draw(random, bet.BetLevel);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, source);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, NguLongSpin spin, OutcomeSource source)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var session = new NguLongSession(
            bet.BetLevel,
            bet.ExtraLevel,
            spin.OpensFreeGame ? NguLongPhase.FreeOption : NguLongPhase.Finished,
            spin,
            null,
            0,
            0,
            0,
            spin.OpensFreeGame,
            0);
        return Step(bet, spin, 0, session, source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return (session.Phase, command) switch
        {
            (NguLongPhase.FreeOption, PlayCommand.FreeSpinOption) => Picked(session, argument, random),
            (NguLongPhase.FreeGame, PlayCommand.FreeSpin) => FreeSpun(session, Drawn(session, random)),
            _ => null,
        };
    }

    /// <summary>The free spin a session in its free game draws next, of the dragon in play.</summary>
    public static NguLongSpin Drawn(NguLongSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        var dragon = NguLongDragons.Of(session.Dragon) ?? throw new InvalidOperationException("A free game of no dragon of Ngũ Long.");
        return NguLongSpin.DrawFree(random, session.BetLevel, dragon);
    }

    /// <summary>
    /// The pick's step: the dragon grants its free spins, which are added to whatever the session already owes (Info_page5.png; the
    /// recorded retrigger took the session from ten spins to sixteen). Null for an option this game does not have.
    /// </summary>
    public static Cc30SlotStep? Picked(NguLongSession session, int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        if (NguLongDragons.Picked(option, random) is not { } dragon)
        {
            return null;
        }

        var after = session with
        {
            Phase = NguLongPhase.FreeGame,
            Dragon = dragon.Option,
            FreeLeft = checked(session.FreeLeft + dragon.Spins),
            FreeTotal = checked(session.FreeTotal + dragon.Spins),
            OptionOwed = false,
        };
        var bet = BetOf(session);
        return Step(bet, null, dragon.Spins, after, OutcomeSource.Drawn);
    }

    /// <summary>The free spin's step on an open session: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep FreeSpun(NguLongSession session, NguLongSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (!spin.Free)
        {
            throw new ArgumentException("A free game is advanced by a free spin.", nameof(spin));
        }

        var left = session.FreeLeft - 1;
        var owed = session.OptionOwed || spin.OpensFreeGame;
        var after = session with
        {
            // A retrigger waits for the batch in play to run out: the pick comes after the last of its spins.
            Phase = left > 0 ? NguLongPhase.FreeGame : owed ? NguLongPhase.FreeOption : NguLongPhase.Finished,
            LastFree = spin,
            FreeLeft = left,
            OptionOwed = owed,
            FreeWonCoins = checked(session.FreeWonCoins + spin.WonCoins),
        };
        return Step(BetOf(session), spin, 0, after, OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static NguLongSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<NguLongSession>(state, Json) ?? throw new InvalidOperationException("A Ngũ Long session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static NguLongShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<NguLongShown>(shown, Json) ?? throw new InvalidOperationException("A Ngũ Long step that shows nothing.");
    }

    /// <summary>
    /// What a win of so many coins of the pay table pays at this bet: the extra level multiplies the win as it multiplies the stake
    /// (Info_page1.png, "số xu thắng cược cũng nhân lên tương ứng"). The recorded frames pay by this to the coin.
    /// </summary>
    public static long Pay(CoinBet bet, long coins) => bet.Pay(checked(coins * ExtraStep(bet)));

    /// <summary>How many times the lowest extra level this bet stakes: 1, 2, 4, 6 or 10.</summary>
    public static int ExtraStep(CoinBet bet) => bet.Coins / NguLongSpin.Credits;

    private static CoinBet BetOf(NguLongSession session) =>
        Ladder.At(session.BetLevel, session.ExtraLevel) ?? throw new InvalidOperationException("A session of no bet of Ngũ Long.");

    private static Cc30SlotStep Step(CoinBet bet, NguLongSpin? spin, int granted, NguLongSession after, OutcomeSource source) =>
        new(
            spin is null ? 0 : Pay(bet, spin.WonCoins),
            spin?.Pops is { } tier ? new JackpotPop(tier, 0) : null,
            after.Phase switch
            {
                NguLongPhase.FreeOption => PlayCommand.FreeSpinOption,
                NguLongPhase.FreeGame => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(after, Json),
            JsonSerializer.Serialize(new NguLongShown(SpinCommand(spin), spin, granted, after), Json),
            source);

    private static PlayCommand SpinCommand(NguLongSpin? spin) =>
        spin is null ? PlayCommand.FreeSpinOption : spin.Free ? PlayCommand.FreeSpin : PlayCommand.NormalSpin;
}

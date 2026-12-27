using System.Text.Json;
using Games.Slots.Cc30;
using static Games.Slots.NgoKhong.NgoKhongSymbols;

namespace Games.Slots.NgoKhong;

/// <summary>Where a session of Hắc Thoại Ngộ Không stands: what it waits for.</summary>
public enum NgoKhongPhase : short
{
    Finished = 0,

    /// <summary>Free spins are left: waiting for one (<c>fg</c>).</summary>
    FreeSpin = 1,

    /// <summary>Wukong destroyed something, so the grid falls: waiting for the respin (<c>rg</c>).</summary>
    Respin = 2,
}

/// <summary>
/// A session of Hắc Thoại Ngộ Không between its steps: the paid spin it opened with, the board as it now stands, and the free
/// game in play.
/// </summary>
/// <param name="Paid">The paid spin's cells: what a resumed session shows as its <c>nMx</c>.</param>
/// <param name="Cells">The board as it stands, which the next respin falls from.</param>
/// <param name="Free">Whether the session is inside the free game: a respin of one is subState 82, of the paid game 81.</param>
/// <param name="Boss">The boss standing on the board; 0 for none.</param>
/// <param name="BossHp">What that boss has left; 0 when none stands.</param>
/// <param name="FreeWonCoins">What the free spins have paid, in coins, counting no respin of theirs (<c>fa</c>).</param>
/// <param name="ChainWonCoins">What this fall has paid, in coins: the spin and every respin after it (<c>cfa</c>).</param>
/// <param name="WonCoins">What the house has paid into the wallet, in coins, without the jackpot and Erlang Shen's prize.</param>
/// <param name="Respins">How many respins the session has owed (<c>rta</c>).</param>
/// <param name="Killed">The Yêu Vương already dead, in the order they died (<c>lGk</c>).</param>
/// <param name="ErlangKilled">Whether Erlang Shen is dead: the jackpot will pay his prize on top (Info_3.png).</param>
/// <param name="Popped">Whether the jackpot has already popped in this session.</param>
/// <param name="Forced">Whether an operator ordered the jackpot: the free game runs its six kills through (docs/TINH-NANG-CHO-PHEP.md).</param>
public sealed record NgoKhongSession(
    int BetLevel,
    int ExtraLevel,
    NgoKhongPhase Phase,
    IReadOnlyList<short> Paid,
    IReadOnlyList<short> Cells,
    bool Free,
    short Boss,
    int BossHp,
    int FreeLeft,
    int FreeTotal,
    long FreeWonCoins,
    long ChainWonCoins,
    long WonCoins,
    int Respins,
    IReadOnlyList<short> Killed,
    bool ErlangKilled,
    bool Popped,
    bool Forced);

/// <summary>What one step of a session shows: the board it drew and what it did, and the session after it.</summary>
/// <param name="FreeAwarded">The free spins this step gave: the Scatters' on a paid spin, three on a kill (<c>fg</c>).</param>
/// <param name="Popped">Whether the jackpot popped on this step.</param>
/// <param name="Killed">The boss this step killed; 0 for none.</param>
/// <param name="Free">
/// 🔴 Whether the step belongs to the free game. It is held HERE and not read off <paramref name="After"/> because the admin
/// page is served a step of an OPEN session with After, Winner and Reveals cut out (game.slot_admin_seen, V470, through
/// V963's grids), so <see cref="NgoKhongGame.ReadGrid"/> would read a null.
/// </param>
public sealed record NgoKhongShown(
    PlayCommand Command,
    NgoKhongBoard Board,
    int FreeAwarded,
    bool Popped,
    short Killed,
    bool Free,
    NgoKhongSession After);

/// <summary>The kinds of an operator's order for a paid spin of Hắc Thoại Ngộ Không (docs/TINH-NANG-CHO-PHEP.md).</summary>
public static class NgoKhongOrders
{
    /// <summary>
    /// The jackpot: the paid spin opens the free game, and that free game kills all six Yêu Vương, which is the only way the
    /// jackpot pops. The money is never laid on an ordinary spin — the player plays the whole free game out.
    /// </summary>
    public const short Jackpot = 1;

    /// <summary>Three Scatters: the free game opens.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Hắc Thoại Ngộ Không (gid 621, the client's bundle ktek_slot_9831, service "9831"): five reels of four, 1,024 ways, fifty
/// coins a spin over eleven bet levels, Wukong's wild on reels 2 to 4 destroying the small monsters for instant credits, a free
/// game of five to ten spins in which that wild must wear down six Yêu Vương in turn, and one jackpot that the sixth kill pops.
/// The rules alone: no clock, no I/O, no randomness of its own (CLAUDE.md §8). The wire: docs/cong/go88/HOP-DONG-NGO-KHONG.md;
/// the rules and the choice of odds: docs/cong/go88/THIET-KE-SLOT-NGO-KHONG.md.
/// </summary>
public sealed class NgoKhongGame : ICc30Slot
{
    public const short Gid = 621;

    /// <summary>
    /// The coins of the eleven bet levels. One coin is a fiftieth of a spin (Config9831.js:130 TOTAL_BET_CREDIT 50), so a spin
    /// costs 1,000 · 2,000 · 3,000 · 5,000 · 10,000 · 20,000 · 30,000 · 50,000 · 100,000 · 500,000 · 1,000,000 — the STEPS the
    /// client offers (Config9831.js:83-95) and the coin prices its rule page names (Sprites/9831_Info_5.png, "Giá xu: 20 | 40 |
    /// 60 | 100 | 200 | 400 | 600 | 1,000 | 2,000 | 10,000 | 20,000"). One extra level, keyed "0" (EXTRA_BET_STEPS [0]).
    /// </summary>
    public static readonly BetLadder Ladder = new(
        [20, 40, 60, 100, 200, 400, 600, 1_000, 2_000, 10_000, 20_000], [SpinCoins], firstExtraKey: 0);

    /// <summary>
    /// The one jackpot, GRAND (Config9831.js:120 JP_NAMES ["GRAND"]): a pool at every bet level, each seeded 20,000 coins of its
    /// own level and fed a share of every paid spin staked at it. The client's own trial numbers seed exactly that at all eleven
    /// levels (Config9831.js:140-152 DEFAULT_TRIAL_JACKPOT 1_GRAND 400,000 of a 20-coin level … b_GRAND 400,000,000 of a
    /// 20,000-coin one), and so does the recorded session's trialJpl.
    /// </summary>
    public static readonly JackpotLadder Pools = new([(JackpotTier.Grand, SeedCoins, ContributionBp)]);

    /// <summary>What a pool goes back to after a pop, in coins of its own bet level: four hundred spins.</summary>
    public const int SeedCoins = 20_000;

    /// <summary>
    /// What a paid spin feeds its level's pool, in parts of ten thousand of the bet: one per cent, as the other Ktek slot of
    /// this line feeds its own. It is paid out again at a pop, so it is one point of the version's return
    /// (<c>NgoKhongRtpTests</c>).
    /// </summary>
    public const int ContributionBp = 100;

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9831";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Hắc Thoại Ngộ Không carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>What an operator may order of a paid spin (<see cref="NgoKhongOrders"/>). Every one of them fits every bet of the ladder.</summary>
    public IReadOnlyList<Cc30SlotOrder> Orders { get; } =
    [
        new(NgoKhongOrders.Jackpot, JackpotTier.Grand),
        new(NgoKhongOrders.FreeGame, null),
        new(NgoKhongOrders.Nothing, null),
    ];

    /// <summary>Every order fits every bet: the game has one jackpot, and every level plays for the pool of its own level.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        return Ladder.At(bet.BetLevel, bet.ExtraLevel) == bet && order.Kind switch
        {
            NgoKhongOrders.Jackpot => order.Tier == JackpotTier.Grand,
            NgoKhongOrders.FreeGame or NgoKhongOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>
    /// The grid a step showed: the twenty cells, the cells the ways paid on, and where the monsters stood. Every step of this
    /// version shows one.
    /// </summary>
    public Cc30SlotGrid? ReadGrid(string shown)
    {
        var step = ReadShown(shown);
        var board = step.Board;
        var cells = board.Cells.ToArray();
        var lit = new SortedSet<int>();
        foreach (var win in board.Wins)
        {
            foreach (var at in Table.Lit(cells, Rows, win, [new WildCount(Wukong, 1)]))
            {
                lit.Add(at);
            }
        }

        // No marks: a mark is a sub-symbol laid OVER a cell's own (the Witcher's twin swords). Every monster of this version is a
        // symbol in its own right - the small ones 21/22/23, the Yêu Vương 31 to 36, Erlang Shen 40 - so the cell draws it already,
        // and a mark on top of it would be the same picture twice (admin page: cc30Slots.ts names 621 no mark art).
        return new Cc30SlotGrid(Reels, Rows, cells, [.. lit], [], step.Free);
    }

    Cc30SlotStep ICc30Slot.Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random) => Spin(bet, levers, random);

    /// <summary>The paid spin that opens a session (<see cref="ICc30Slot.Spin"/>): this version reads no carry, and leaves none.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Hắc Thoại Ngộ Không.", nameof(bet));
        }

        short[] cells;
        var source = OutcomeSource.Drawn;
        var forced = false;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            switch (order.Kind)
            {
                case NgoKhongOrders.Jackpot:
                    cells = NgoKhongReels.DrawPaid(random, scatters: true);
                    forced = true;
                    break;
                case NgoKhongOrders.FreeGame:
                    cells = NgoKhongReels.DrawPaid(random, scatters: true);
                    break;
                default:
                    cells = DrawBlank(random);
                    break;
            }
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            cells = DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            cells = NgoKhongReels.DrawPaid(random);
        }

        return Opened(bet, NgoKhongPlay.Read(cells, 0, random), source, forced);
    }

    /// <summary>The session a paid spin opens: what the store books and keeps for it. Public for the tests of recorded sessions.</summary>
    public static Cc30SlotStep Opened(CoinBet bet, NgoKhongBoard board, OutcomeSource source, bool forced = false)
    {
        ArgumentNullException.ThrowIfNull(board);
        var free = NgoKhongPlay.FreeSpinsOf(board.Scatters);
        var session = new NgoKhongSession(
            bet.BetLevel,
            bet.ExtraLevel,
            Phase: board.Cascades ? NgoKhongPhase.Respin : free > 0 ? NgoKhongPhase.FreeSpin : NgoKhongPhase.Finished,
            Paid: board.Cells,
            Cells: board.Cells,
            Free: false,
            Boss: 0,
            BossHp: 0,
            FreeLeft: free,
            FreeTotal: free,
            FreeWonCoins: 0,
            ChainWonCoins: board.WonCoins,
            WonCoins: board.WonCoins,
            Respins: board.Cascades ? 1 : 0,
            Killed: [],
            ErlangKilled: false,
            Popped: false,
            Forced: forced);
        return Step(bet, new NgoKhongShown(PlayCommand.NormalSpin, board, free, false, 0, false, session), null, source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        return session.Phase switch
        {
            NgoKhongPhase.Respin when command == PlayCommand.Respin => Respun(session, random),
            NgoKhongPhase.FreeSpin when command == PlayCommand.FreeSpin => FreeSpun(session, random),
            _ => null,
        };
    }

    /// <summary>One free spin of an open session: a new board, with the Yêu Vương whose turn it is if it comes.</summary>
    public static Cc30SlotStep FreeSpun(NgoKhongSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        var cells = NgoKhongReels.DrawFree(random);
        Summon(session, cells, random, out var boss, out var hp);
        return Stepped(
            session, PlayCommand.FreeSpin, NgoKhongPlay.Read(cells, hp, random, session.Forced), boss, free: true, spent: 1);
    }

    /// <summary>
    /// One respin of an open session: the grid falls where Wukong destroyed it, and what stood above drops in (Info_1.png). A
    /// boss that lived keeps its place and what it has left; one that is not there yet may arrive.
    /// </summary>
    public static Cc30SlotStep Respun(NgoKhongSession session, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(random);
        var cells = NgoKhongReels.Cascade(session.Cells, Destroyed(session), random, session.Free);
        var boss = session.Boss;
        var hp = session.BossHp;
        if (boss != 0 && Array.IndexOf(cells, boss) < 0)
        {
            // It was destroyed in the fall it caused: it is gone, and its lives go with it.
            boss = 0;
            hp = 0;
        }

        if (boss == 0 && session.Free)
        {
            Summon(session, cells, random, out boss, out hp);
        }

        return Stepped(
            session, PlayCommand.Respin, NgoKhongPlay.Read(cells, hp, random, session.Forced), boss, session.Free, spent: 0);
    }

    /// <summary>
    /// One free spin read off a board already drawn — the recorded session replayed step by step
    /// (docs/cong/go88/HOP-DONG-NGO-KHONG.md §5). <paramref name="boss"/> is the Yêu Vương or Erlang Shen standing on it, 0 for
    /// none; a free spin always finds one at full lives, because the board is new.
    /// </summary>
    public static Cc30SlotStep FreeSpun(NgoKhongSession session, NgoKhongBoard board, short boss)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Stepped(session, PlayCommand.FreeSpin, board, boss, free: true, spent: 1);
    }

    /// <summary>One respin read off a board already drawn, as <see cref="FreeSpun(NgoKhongSession, NgoKhongBoard, short)"/>.</summary>
    public static Cc30SlotStep Respun(NgoKhongSession session, NgoKhongBoard board, short boss)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Stepped(session, PlayCommand.Respin, board, boss, session.Free, spent: 0);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static NgoKhongSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<NgoKhongSession>(state, Json) ?? throw new InvalidOperationException("A session of Hắc Thoại Ngộ Không that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static NgoKhongShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<NgoKhongShown>(shown, Json) ?? throw new InvalidOperationException("A step of Hắc Thoại Ngộ Không that shows nothing.");
    }

    /// <summary>The cells the session's last step destroyed: where its board stands and where it fell.</summary>
    private static List<int> Destroyed(NgoKhongSession session)
    {
        var gone = new List<int>();
        for (var at = 0; at < session.Cells.Count; at++)
        {
            if (IsImp(session.Cells[at]) || (IsBoss(session.Cells[at]) && session.Boss == 0))
            {
                gone.Add(at);
            }
        }

        return gone;
    }

    // Which boss, if any, stands on this board: the Yêu Vương whose turn it is, or Erlang Shen in its place.
    private static void Summon(NgoKhongSession session, short[] cells, IRandomSource random, out short boss, out int hp)
    {
        boss = 0;
        hp = 0;
        var next = session.Killed.Count < Demons.Count ? Demons[session.Killed.Count] : (short)0;
        var erlang = !session.ErlangKilled && !session.Popped;
        if (next == 0 && !erlang)
        {
            return;
        }

        var chance = NgoKhongReels.DemonOf[Math.Min(session.Killed.Count, NgoKhongReels.DemonOf.Count - 1)];
        if (!session.Forced && random.NextBelow(NgoKhongReels.DemonIn) >= chance)
        {
            return;
        }

        if (session.Forced && next == 0)
        {
            return;
        }

        var comes = session.Forced || (next != 0 && (!erlang || random.NextBelow(NgoKhongReels.ErlangIn) >= NgoKhongReels.ErlangOf))
            ? next
            : Erlang;

        var at = NgoKhongReels.Stand(cells, random);
        if (at < 0)
        {
            return;
        }

        cells[at] = comes;
        boss = comes;
        hp = NgoKhongReels.BossHp;
        if (session.Forced)
        {
            // An ordered jackpot plays its free game out: Wukong is there, and his blow is a Chí Mạng.
            Strike(cells, at, random);
        }
    }

    // An ordered jackpot needs a Wukong on the board: one is put on the reel nearest the boss that may hold him.
    private static void Strike(short[] cells, int bossAt, IRandomSource random)
    {
        if (Count(cells, Wukong) > 0)
        {
            return;
        }

        var open = new List<int>();
        for (var at = 0; at < Cells; at++)
        {
            if (at != bossAt && TakesWukong(ReelOf(at)) && Pays(cells[at]))
            {
                open.Add(at);
            }
        }

        if (open.Count > 0)
        {
            cells[open[random.NextBelow(open.Count)]] = Wukong;
        }
    }

    // What a later step does to the session, and the step the store books for it.
    private static Cc30SlotStep Stepped(
        NgoKhongSession session, PlayCommand command, NgoKhongBoard board, short boss, bool free, int spent)
    {
        var bet = Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException("A session of no bet of Hắc Thoại Ngộ Không.");

        var killed = board.KilledBoss ? boss : (short)0;
        var dead = killed != 0 && killed != Erlang ? (IReadOnlyList<short>)[.. session.Killed, killed] : session.Killed;
        var erlangKilled = session.ErlangKilled || killed == Erlang;
        var awarded = killed != 0 && killed != Erlang ? NgoKhongPlay.FreeSpinsPerKill : 0;
        var popped = dead.Count == Demons.Count && !session.Popped;

        var left = Math.Max(0, session.FreeLeft - spent) + awarded;
        var chain = (command == PlayCommand.Respin ? session.ChainWonCoins : 0) + board.WonCoins;
        var after = session with
        {
            Phase = board.Cascades ? NgoKhongPhase.Respin : left > 0 ? NgoKhongPhase.FreeSpin : NgoKhongPhase.Finished,
            Cells = board.Cells,
            Free = free,
            Boss = board.KilledBoss ? (short)0 : boss,
            BossHp = board.KilledBoss ? 0 : board.BossHpAfter,
            FreeLeft = left,
            FreeTotal = session.FreeTotal + awarded,
            FreeWonCoins = command == PlayCommand.FreeSpin ? session.FreeWonCoins + board.WonCoins : session.FreeWonCoins,
            ChainWonCoins = chain,
            WonCoins = session.WonCoins + board.WonCoins,
            Respins = session.Respins + (board.Cascades ? 1 : 0),
            Killed = dead,
            ErlangKilled = erlangKilled,
            Popped = session.Popped || popped,
        };

        var pop = popped
            ? new JackpotPop(JackpotTier.Grand, erlangKilled ? NgoKhongPlay.ErlangSeeds * Pools.Seed(JackpotTier.Grand, bet) : 0)
            : null;
        return Step(
            bet,
            new NgoKhongShown(command, board, awarded, popped, killed, after.Free, after),
            pop,
            session.Forced ? OutcomeSource.Forced : OutcomeSource.Drawn);
    }

    private static Cc30SlotStep Step(CoinBet bet, NgoKhongShown shown, JackpotPop? pop, OutcomeSource source) =>
        new(
            bet.Pay(shown.Board.WonCoins),
            pop,
            shown.After.Phase switch
            {
                NgoKhongPhase.Respin => PlayCommand.Respin,
                NgoKhongPhase.FreeSpin => PlayCommand.FreeSpin,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);

    // A paid spin that pays nothing and opens nothing: what an order of Nothing, and an auto-lose, draw until.
    private static short[] DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var cells = NgoKhongReels.DrawPaid(random, wukong: false);
            if (NgoKhongPlay.Read(cells, 0, random).IsBlank)
            {
                return cells;
            }
        }

        throw new InvalidOperationException($"No spin of Hắc Thoại Ngộ Không that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}

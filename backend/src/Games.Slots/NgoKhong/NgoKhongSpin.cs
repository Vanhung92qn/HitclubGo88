using Games.Slots.Cc30;
using static Games.Slots.NgoKhong.NgoKhongSymbols;

namespace Games.Slots.NgoKhong;

/// <summary>
/// A monster standing on a board, as the client's <c>iCs</c> entry <c>"pos:hp:credit"</c> (DataStore9831.js:163 maps iCs to
/// <c>monsters</c>): a small monster has one life and a credit, a boss three lives and a prize it pays only when it dies.
/// </summary>
/// <param name="At">The cell it stands on.</param>
/// <param name="Hp">What it has left as the step begins: 1 for a small monster, 1 to 3 for a boss.</param>
/// <param name="Credit">What destroying it pays, in coins.</param>
public readonly record struct NgoKhongMonster(int At, int Hp, long Credit);

/// <summary>
/// One Wukong on a board and the blow he struck, as the client's <c>rFw</c> entry <c>"pos:hitType"</c>
/// (DataStore9831.js:163 maps rFw to <c>wukongs</c>).
/// </summary>
/// <param name="At">The cell he stands on.</param>
/// <param name="Kind">1 for a blow that takes one life, 2 for a "Chí Mạng" that takes them all (Info_2.png).</param>
/// <param name="Lands">
/// Whether the blow took anything. A Wukong that struck and missed is still shown — two boards of the recorded session hold
/// one with a boss that keeps all its lives (TutorialData9831.json v18 and v25: rFw with no hPs and no tw) — and a miss is
/// always shown as a blow of one, never as a Chí Mạng. Not on the wire: the client reads a miss from the boss's lives.
/// </param>
public readonly record struct NgoKhongStrike(int At, int Kind, bool Lands)
{
    /// <summary>A blow of one life.</summary>
    public const int Blow = 1;

    /// <summary>A "Chí Mạng": whatever the boss has left.</summary>
    public const int Critical = 2;
}

/// <summary>
/// What one board of Hắc Thoại Ngộ Không shows and does (Sprites/9831_Info_1.png, 9831_Info_2.png, 9831_Info_5.png): the
/// 1,024 ways it pays, the small monsters Wukong destroys for their credits, and the blow he lands on the boss. Pure: every
/// draw is made before this reads, and the same board with the same draws always reads the same.
/// </summary>
/// <param name="Cells">The twenty cells by reel, row 0 at the top, as the client's <c>mx</c>.</param>
/// <param name="Wins">The ways won, in the pay table's order, as the client's <c>pl</c>.</param>
/// <param name="Monsters">Every monster on the board as the step begins, by cell, as the client's <c>iCs</c>.</param>
/// <param name="Strikes">Every Wukong on the board and his blow, by cell, as the client's <c>rFw</c>; empty when no monster stands.</param>
/// <param name="Destroyed">The cells that go, ascending, as the client's <c>tw</c>: a respin is owed while this is not empty.</param>
/// <param name="Boss">The boss on the board; 0 for none.</param>
/// <param name="BossAt">The cell the boss stands on; −1 for none.</param>
/// <param name="BossHp">What the boss had as the step began.</param>
/// <param name="BossHpAfter">What it has after the blows: 0 when it died, <paramref name="BossHp"/> when nothing landed.</param>
/// <param name="CreditCoins">What the destroyed monsters paid, in coins: the small monsters' credits and a dead boss's prize.</param>
public sealed record NgoKhongBoard(
    IReadOnlyList<short> Cells,
    IReadOnlyList<WayWin> Wins,
    IReadOnlyList<NgoKhongMonster> Monsters,
    IReadOnlyList<NgoKhongStrike> Strikes,
    IReadOnlyList<int> Destroyed,
    short Boss,
    int BossAt,
    int BossHp,
    int BossHpAfter,
    long CreditCoins)
{
    /// <summary>What the board pays in coins: its ways and the monsters Wukong destroyed on it.</summary>
    public long WonCoins => Wins.Sum(win => win.Coins) + CreditCoins;

    /// <summary>How many Scatters the board shows; three or more open the free game (Info_2.png).</summary>
    public int Scatters => Count(Cells, Scatter);

    /// <summary>Whether a respin is owed: Wukong destroyed something, so what stood above it falls (Info_1.png).</summary>
    public bool Cascades => Destroyed.Count > 0;

    /// <summary>Whether the boss on the board died on this one.</summary>
    public bool KilledBoss => Boss != 0 && BossHpAfter == 0;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && !Cascades && Scatters < NgoKhongPlay.ScattersForFreeGame;

    /// <summary>
    /// What this board does. The caller has already drawn the cells, the small monsters' credits, where the boss stands and
    /// what it has left; this only reads them.
    /// </summary>
    /// <param name="cells">The twenty cells by reel. The boss, if there is one, already stands in them.</param>
    /// <param name="credits">What each small monster on the board pays, by cell.</param>
    /// <param name="strikes">Every Wukong on the board with the blow he strikes; empty when he strikes nothing.</param>
    /// <param name="bossHp">What the boss on the board has left as the step begins; 0 when no boss stands.</param>
    public static NgoKhongBoard Read(
        IReadOnlyList<short> cells,
        IReadOnlyDictionary<int, long> credits,
        IReadOnlyList<NgoKhongStrike> strikes,
        int bossHp)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(credits);
        ArgumentNullException.ThrowIfNull(strikes);
        if (cells.Count != NgoKhongSymbols.Cells)
        {
            throw new ArgumentException("Five reels of four.", nameof(cells));
        }

        short boss = 0;
        var bossAt = -1;
        var monsters = new List<NgoKhongMonster>();
        for (var at = 0; at < NgoKhongSymbols.Cells; at++)
        {
            var cell = cells[at];
            if (IsImp(cell))
            {
                monsters.Add(new NgoKhongMonster(at, 1, credits.TryGetValue(at, out var credit) ? credit : 0));
            }
            else if (IsBoss(cell))
            {
                if (boss != 0)
                {
                    throw new ArgumentException("A board holds one boss at most.", nameof(cells));
                }

                boss = cell;
                bossAt = at;
                monsters.Add(new NgoKhongMonster(at, bossHp, PrizeCoins(cell)));
            }
        }

        if ((boss == 0) != (bossHp == 0))
        {
            throw new ArgumentException("A boss on the board has what it has left; one that is not there has nothing.", nameof(bossHp));
        }

        if (boss != 0 && bossHp is < 1 or > NgoKhongReels.BossHp)
        {
            throw new ArgumentOutOfRangeException(nameof(bossHp), bossHp, "A boss has one to three lives.");
        }

        // Wukong destroys every small monster he sees, each for its credit; one that no Wukong sees stands (Info_1.png, and the
        // recorded session, where a board with a Wukong always has every C-cell in its tw and one without him never does).
        var wukong = Count(cells, Wukong) > 0;
        var destroyed = new List<int>();
        var coins = 0L;
        if (wukong)
        {
            foreach (var monster in monsters)
            {
                if (IsImp(cells[monster.At]))
                {
                    destroyed.Add(monster.At);
                    coins += monster.Credit;
                }
            }
        }

        // The blows land on the boss, in the order they were struck; a critical takes whatever it has left.
        var left = bossHp;
        foreach (var strike in strikes)
        {
            if (cells[strike.At] != Wukong)
            {
                throw new ArgumentException("A blow is struck by a Wukong of the board.", nameof(strikes));
            }

            if (left > 0 && strike.Lands)
            {
                left = strike.Kind == NgoKhongStrike.Critical ? 0 : left - 1;
            }
        }

        if (boss != 0 && left == 0)
        {
            destroyed.Add(bossAt);
            coins += PrizeCoins(boss);
        }

        destroyed.Sort();

        // 🔴 A board that kills pays what it killed and NOTHING ELSE: its ways are not read. The recorded session says so
        // twice over — v 3 holds Boots on reels 1-3 and Beast on all five, v 5 holds Helm on reels 1-3, and the vendor's
        // server sent no pl and a wa of just the credits for either, while v 2, whose blow only took a life off the Yêu
        // Vương, paid its Beast of five. Every one of the 43 steps agrees: pl and tw are never both there.
        IReadOnlyList<WayWin> wins = destroyed.Count > 0 ? [] : Table.Read([.. cells], Rows, Wukong);

        return new NgoKhongBoard(
            [.. cells], wins, monsters, [.. strikes], destroyed, boss, bossAt, bossHp, boss == 0 ? 0 : left, coins);
    }
}

/// <summary>How a board of Hắc Thoại Ngộ Không is drawn: the cells, the credits, where the boss stands, and the blows.</summary>
public static class NgoKhongPlay
{
    /// <summary>Three Scatters open the free game (Info_2.png).</summary>
    public const int ScattersForFreeGame = 3;

    /// <summary>What three, four and five Scatters give (Info_2.png, "5 | 7 | 10 lượt quay miễn phí"); the index is the count less three.</summary>
    public static readonly IReadOnlyList<int> FreeSpinsFor = [5, 7, 10];

    /// <summary>What killing a Yêu Vương adds to the free spins left (Info_2.png, "+3 lượt quay"). The recorded session's fta runs 5, 8, 11, 14, 17, 20, 23.</summary>
    public const int FreeSpinsPerKill = 3;

    /// <summary>What Erlang Shen's death adds to the jackpot, as a multiple of the pool's seed: the pool pays its own, and the house pays twice it over, so the player sees the seed three times (Info_3.png, "nhân 3").</summary>
    public const int ErlangSeeds = 2;

    /// <summary>What the free spins a count of Scatters gives; 0 for a count that gives none.</summary>
    public static int FreeSpinsOf(int scatters) =>
        scatters < ScattersForFreeGame ? 0 : FreeSpinsFor[Math.Min(scatters, Reels) - ScattersForFreeGame];

    /// <summary>Reads a board that has already been drawn, drawing its credits and its blows.</summary>
    /// <param name="cells">The cells, with the boss already standing in them if there is one.</param>
    /// <param name="bossHp">What the boss has left; 0 when none stands.</param>
    /// <param name="kills">
    /// Whether the blow must be a "Chí Mạng" that lands, whatever the draw says: an ordered jackpot has to reach its sixth kill,
    /// and a free game whose blows miss would run out of spins before it did (docs/TINH-NANG-CHO-PHEP.md).
    /// </param>
    public static NgoKhongBoard Read(IReadOnlyList<short> cells, int bossHp, IRandomSource random, bool kills = false)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        var credits = new Dictionary<int, long>();
        var wukongs = new List<int>();
        var boss = false;
        for (var at = 0; at < cells.Count; at++)
        {
            var cell = cells[at];
            if (IsImp(cell))
            {
                credits[at] = NgoKhongReels.ImpCredits[cell].Draw(random);
            }
            else if (cell == Wukong)
            {
                wukongs.Add(at);
            }
            else if (IsBoss(cell))
            {
                boss = true;
            }
        }

        // Wukong strikes only what can be struck: with no boss on the board he is reported only when there is a monster at all,
        // as the recorded session reports rFw on no board that holds neither.
        var strikes = new List<NgoKhongStrike>();
        if (wukongs.Count > 0 && (boss || credits.Count > 0))
        {
            foreach (var at in wukongs)
            {
                // A blow at the small monsters alone always lands: Wukong destroys every one of them he sees.
                var lands = kills || !boss || random.NextBelow(NgoKhongReels.StrikeIn) < NgoKhongReels.StrikeOf;
                var critical = lands && boss && (kills || random.NextBelow(NgoKhongReels.CriticalIn) < NgoKhongReels.CriticalOf);
                strikes.Add(new NgoKhongStrike(at, critical ? NgoKhongStrike.Critical : NgoKhongStrike.Blow, lands));
            }
        }

        return NgoKhongBoard.Read(cells, credits, strikes, bossHp);
    }
}

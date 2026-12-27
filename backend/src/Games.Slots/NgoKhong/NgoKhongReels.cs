using static Games.Slots.NgoKhong.NgoKhongSymbols;

namespace Games.Slots.NgoKhong;

/// <summary>
/// What Hắc Thoại Ngộ Không's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-NGO-KHONG.md). The client holds no reel
/// strip of its own — SlotGameWriter9831.js only draws the grid the server sends — so every weight here is the server's to
/// choose, and they are chosen for an RTP of 95 % with the jackpot at every bet level (<c>NgoKhongRtpTests</c>).
///
/// The free game is drawn from its own numbers, not the paid game's: the one recorded session (TutorialData9831.json) is a free
/// game from its second step on, and what it shows — a Wukong on about half its boards, small monsters on nearly every one — is
/// how a free spin reads, not how a paid spin does. A paid spin is the lean one: it is the spin that costs a stake.
/// </summary>
public static class NgoKhongReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel: the bell is drawn not quite twice as often as the armour, and the
    /// six sit far nearer each other than a slot usually draws them.
    ///
    /// The shape is the recorded session's own census. Its 43 boards hold 757 paying cells — "7" 151, "4" 141, "5" 136,
    /// "3" 120, "6" 113, "2" 96 — which is flat enough that a chi-square against an even draw gives p ≈ 0.006, and far flatter
    /// than the three-to-one ladder a first guess put here. At 757 cells each share carries a standard deviation of about
    /// 0.013, and every weight below is within 1.1 of those deviations of the census: within that room, the scale is the one
    /// that settles the return at 95 % (<c>NgoKhongRtpTests</c>), because the weights are the only dial the client does not fix.
    ///
    ///   share here  0.124  0.149  0.173  0.183  0.163  0.208
    ///   census      0.127  0.159  0.186  0.180  0.149  0.200
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Armour, 25),
        (Helm, 30),
        (Boots, 35),
        (Mask, 37),
        (Beast, 33),
        (Bell, 42));

    /// <summary>The small monsters' weights among themselves (the recorded free boards: C1 21, C2 13, C3 3).</summary>
    public static readonly WeightedSymbols ImpKinds = new(
        (Imp1, 21),
        (Imp2, 13),
        (Imp3, 3));

    /// <summary>
    /// What destroying a small monster pays, in coins, by kind: the credits the recorded session's iCs names, in the shares it
    /// names them (C1 ten to fifty, C2 twenty to a hundred, C3 seventy-five or a hundred — 0.2 to 2.0 of a 50-coin spin).
    /// </summary>
    public static readonly IReadOnlyDictionary<short, WeightedCredits> ImpCredits = new Dictionary<short, WeightedCredits>
    {
        [Imp1] = new((10, 13), (20, 3), (40, 1), (50, 4)),
        [Imp2] = new((20, 9), (40, 1), (50, 2), (100, 1)),
        [Imp3] = new((75, 2), (100, 1)),
    };

    // ----- the paid game -----

    /// <summary>
    /// A paid spin takes a Scatter on a reel 77 times in a thousand, at most one a reel: three of them over the five reels open
    /// the free game, which is one spin in about 247.
    /// </summary>
    public const int ScatterOf = 77;

    public const int ScatterIn = 1_000;

    /// <summary>A cell of a paid spin is a small monster 3 times in 200. Wukong destroys every one of them he sees.</summary>
    public const int PaidImpOf = 3;

    public const int PaidImpIn = 200;

    /// <summary>
    /// A paid spin takes a Wukong 9 times in 100, on one cell of reels 2, 3 or 4 — one at most, as Info_1.png has it
    /// ("tối đa 1 trên ma trận"). The free game is where he clones.
    /// </summary>
    public const int PaidWukongOf = 7;

    public const int PaidWukongIn = 100;

    // ----- the free game -----

    /// <summary>
    /// A cell of a free spin is a small monster 9 times in 200: half as often again as a paid spin's. Counted off the recorded
    /// session's 42 free boards, which hold 37 of them over 840 cells (4.4 %), 22 boards holding none and one holding four.
    /// </summary>
    public const int FreeImpOf = 9;

    public const int FreeImpIn = 200;

    /// <summary>A free spin takes a Wukong 81 times in 100 (the recorded session: 34 of its 42 free boards).</summary>
    public const int FreeWukongOf = 81;

    public const int FreeWukongIn = 100;

    /// <summary>
    /// Wukong's "Phân Thân" (Info_2.png): where he lands on a free spin he sometimes stands two or three strong. Of the
    /// recorded session's 34 free boards that hold him, 26 hold one, 5 hold two and 3 hold three.
    /// </summary>
    public static readonly WeightedCredits Clones = new((1, 26), (2, 5), (3, 3));

    /// <summary>
    /// How often the Yêu Vương whose turn it is stands on a board, by its place in the six, in parts of a hundred: the first two
    /// come out readily and the sixth hardly at all. The six are not equally hard on purpose — the jackpot wants all six dead in
    /// ONE free game (Info_3.png), so what the last of them costs is what sets how often the jackpot pops, while the first of
    /// them are what the free game is worth. The recorded session, which killed all six, met one on 16 of its 42 free boards.
    /// </summary>
    public static readonly IReadOnlyList<int> DemonOf = [40, 36, 30, 24, 18, 12];

    public const int DemonIn = 100;

    /// <summary>
    /// Erlang Shen comes instead of the Yêu Vương once in twenty-five boards that would show one, and only while he lives: he is
    /// the free game's hidden mission (Info_3.png), which is why the recorded session met him once in 43 steps.
    /// </summary>
    public const int ErlangOf = 1;

    public const int ErlangIn = 25;

    /// <summary>
    /// A Wukong lands his blow on the boss 13 times in 15. Two of the recorded session's fifteen boards that hold both show
    /// the boss at its old strength after the step (v18 and v25 of TutorialData9831.json: a Wukong in rFw, no hPs and no tw).
    /// </summary>
    public const int StrikeOf = 13;

    public const int StrikeIn = 15;

    /// <summary>
    /// A blow that lands is a "Chí Mạng" (Info_2.png), which kills whatever the boss has left, once in ten. Four of the recorded
    /// session's thirteen landed blows are hit type 2 (v11, v19, v29, v32) — but that session is the one the client ships to show
    /// the jackpot off, so its Chí Mạng are the sales pitch and not the rate.
    /// </summary>
    public const int CriticalOf = 2;

    public const int CriticalIn = 10;

    /// <summary>What a boss can take before it dies, and what it goes back to when it leaves the board (Info_2.png, three hearts).</summary>
    public const int BossHp = 3;

    /// <summary>
    /// The cells of a paid spin, by reel, row 0 at the top: every cell a paying symbol or a small monster, with at most one
    /// Scatter a reel and at most one Wukong over the whole grid.
    /// </summary>
    /// <param name="scatters">Whether three reels each take a Scatter, whatever the draw says: an operator's free game.</param>
    /// <param name="wukong">Whether Wukong may land at all: false for a draw that must leave the monsters alone.</param>
    public static short[] DrawPaid(IRandomSource random, bool scatters = false, bool wukong = true)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Fill(random, PaidImpOf, PaidImpIn);
        for (var reel = 0; reel < Reels; reel++)
        {
            if (scatters ? reel < 3 : random.NextBelow(ScatterIn) < ScatterOf)
            {
                cells[(reel * Rows) + random.NextBelow(Rows)] = Scatter;
            }
        }

        if (wukong && random.NextBelow(PaidWukongIn) < PaidWukongOf)
        {
            Land(cells, random, 1);
        }

        return cells;
    }

    /// <summary>
    /// The cells of a free spin, by reel: no Scatter — the free game opens no second one, as no free step of the recorded
    /// session shows one and SYMBOL_NAME_LIST_FREE (Config9831.js:46-58) leaves "A" out — and Wukong may clone.
    /// </summary>
    public static short[] DrawFree(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Fill(random, FreeImpOf, FreeImpIn);
        if (random.NextBelow(FreeWukongIn) < FreeWukongOf)
        {
            Land(cells, random, (int)Clones.Draw(random));
        }

        return cells;
    }

    /// <summary>
    /// The cells that fall into a grid where these ones were destroyed: what stood above a destroyed cell drops into it, and new
    /// symbols fall in at the top of the reel (Info_1.png, "các biểu tượng mới sẽ rơi xuống"). Wukong and the boss stay where
    /// they stand unless they were destroyed; a Scatter never enters a cascade, which is why the fall draws none.
    /// </summary>
    /// <param name="cells">The grid as it stands, by reel; it is not changed.</param>
    /// <param name="destroyed">The cells that go, each a cell of the grid.</param>
    /// <param name="free">Whether this is a free spin's cascade: the new symbols fall at the free game's rate of monsters.</param>
    public static short[] Cascade(IReadOnlyList<short> cells, IReadOnlyCollection<int> destroyed, IRandomSource random, bool free)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(destroyed);
        ArgumentNullException.ThrowIfNull(random);
        if (cells.Count != Cells)
        {
            throw new ArgumentException("Five reels of four.", nameof(cells));
        }

        var gone = new HashSet<int>(destroyed);
        var fallen = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var row = Rows - 1;
            for (var from = Rows - 1; from >= 0; from--)
            {
                var at = (reel * Rows) + from;
                if (!gone.Contains(at))
                {
                    fallen[(reel * Rows) + row] = cells[at];
                    row--;
                }
            }

            while (row >= 0)
            {
                fallen[(reel * Rows) + row] = Monster(random, free ? FreeImpOf : PaidImpOf, free ? FreeImpIn : PaidImpIn);
                row--;
            }
        }

        return fallen;
    }

    /// <summary>Where the boss stands on a grid: a cell that is a paying symbol, so that it takes neither Wukong nor a small monster.</summary>
    public static int Stand(IReadOnlyList<short> cells, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        var open = new List<int>();
        for (var at = 0; at < Cells; at++)
        {
            if (Pays(cells[at]))
            {
                open.Add(at);
            }
        }

        return open.Count == 0 ? -1 : open[random.NextBelow(open.Count)];
    }

    // Every cell a paying symbol or, now and then, a small monster.
    private static short[] Fill(IRandomSource random, int impOf, int impIn)
    {
        var cells = new short[Cells];
        for (var at = 0; at < Cells; at++)
        {
            cells[at] = Monster(random, impOf, impIn);
        }

        return cells;
    }

    private static short Monster(IRandomSource random, int impOf, int impIn) =>
        random.NextBelow(impIn) < impOf ? ImpKinds.Draw(random) : Paying.Draw(random);

    // Wukong, and his clones, on cells of reels 2, 3 and 4 that hold neither a Scatter nor another of him.
    private static void Land(short[] cells, IRandomSource random, int count)
    {
        var open = new List<int>();
        for (var reel = 0; reel < Reels; reel++)
        {
            if (!TakesWukong(reel))
            {
                continue;
            }

            for (var row = 0; row < Rows; row++)
            {
                var at = (reel * Rows) + row;
                if (cells[at] != Scatter)
                {
                    open.Add(at);
                }
            }
        }

        for (var landed = 0; landed < count && open.Count > 0; landed++)
        {
            var pick = random.NextBelow(open.Count);
            cells[open[pick]] = Wukong;
            open.RemoveAt(pick);
        }
    }
}

/// <summary>Whole numbers with their weights: a credit ladder, or a count of Wukong's clones. A value's chance is its weight over the total.</summary>
public sealed class WeightedCredits
{
    private readonly long[] _bag;

    /// <param name="weights">Each value with its whole weight; none below 1.</param>
    public WeightedCredits(params (long Value, int Weight)[] weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Length == 0 || weights.Any(entry => entry.Weight < 1))
        {
            throw new ArgumentException("A ladder has at least one value, each of weight 1 or more.", nameof(weights));
        }

        Weights = weights;
        _bag = [.. weights.SelectMany(entry => Enumerable.Repeat(entry.Value, entry.Weight))];
    }

    public IReadOnlyList<(long Value, int Weight)> Weights { get; }

    public int Total => _bag.Length;

    /// <summary>What one value is worth on average, over the whole ladder.</summary>
    public double Mean => _bag.Average();

    public long Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return _bag[random.NextBelow(_bag.Length)];
    }
}

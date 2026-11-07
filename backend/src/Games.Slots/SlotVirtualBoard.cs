namespace Games.Slots;

/// <summary>
/// One line of a game's virtual board (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1): a pop or a big win nobody spun, shown beside the
/// real ones in the jackpot history and the top. Display only: no money, no row.
/// </summary>
public sealed record VirtualWin(long Stake, string Name, long Paid, string Description, DateTimeOffset At, bool Jackpot);

/// <summary>A pool of a version as the board reads it: its stake, its seed, its place among the version's stakes (cheapest 0).</summary>
public sealed record VirtualPool(long Stake, long Seed, int Place);

/// <summary>
/// A game's virtual board, a pure function of the game, its pools, the crowd's names and the business day (owner, 2026-11-08,
/// "duyệt theo đề xuất": "cần làm lịch sử ảo, vinh danh ảo"). Each pool pops now and then — about every 1.5, 4 and 10 days at its
/// cheapest, middle and dearest stake — for its seed and what it would have grown since its last virtual pop (the bots' 3% a day)
/// and a little of the players'; each game has a few big wins a day, a grid of its own rules that pays 100 line stakes at the
/// least. A day's lines are drawn from a seed of the game, the stake and the day alone, so every host shows the same, every time.
/// The names are the crowd's (identity kind 3), picked by that same seed: the caller gives them in a fixed order.
/// </summary>
public static class SlotVirtualBoard
{
    /// <summary>The first day of the virtual history: the board has some pages already when it first shows.</summary>
    public static readonly DateOnly Epoch = new(2026, 10, 25);

    /// <summary>Virtual pops a day, by the stake's place: one every 1.5, 4 and 10 days on average (VH1).</summary>
    public static readonly double[] PopsPerDay = [1 / 1.5, 1 / 4.0, 1 / 10.0];

    /// <summary>A game's virtual big wins a day, on average (VT1).</summary>
    public const double BigWinsPerDay = 3;

    /// <summary>The share of the big wins at each stake's place: the cheapest the most.</summary>
    private static readonly int[] BigWinPlaces = [60, 30, 10];

    /// <summary>A big win at the least, in line stakes: the client's own big win screen (docs/HOP-DONG-SLOT-LON.md §4).</summary>
    public const int BigWinStakes = 100;

    /// <summary>How far back the big wins go: the top ranks by amount, and older ones are rarely within it.</summary>
    public const int BigWinDays = 30;

    /// <summary>A pool's growth a day between two virtual pops, in parts of ten thousand of its seed: the bots' 3% (BS1).</summary>
    public const int GrowthBpPerDay = 300;

    /// <summary>Draws a big win may spend; one not found in them is not shown.</summary>
    public const int Draws = 20_000;

    /// <summary>A day's activity by local hour, for when its lines fall: the evening most.</summary>
    private static readonly int[] HourWeights = [3, 2, 2, 2, 2, 3, 4, 5, 6, 6, 6, 7, 7, 7, 7, 7, 8, 9, 10, 10, 10, 10, 9, 6];

    private const int PopsPurpose = 1;
    private const int WinsPurpose = 2;

    /// <summary>
    /// The virtual pops of one pool from <see cref="Epoch"/> through <paramref name="through"/>, in time order. <paramref name="dayStart"/>
    /// is the instant a business day begins. No names, no pops.
    /// </summary>
    public static IReadOnlyList<VirtualWin> Pops(
        ISlotMachine machine, VirtualPool pool, IReadOnlyList<string> names, DateOnly through, Func<DateOnly, DateTimeOffset> dayStart)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(dayStart);
        var pops = new List<VirtualWin>();
        if (names.Count == 0 || pool.Place < 0 || pool.Place >= PopsPerDay.Length)
        {
            return pops;
        }

        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];
        var since = dayStart(Epoch);
        for (var day = Epoch; day <= through; day = day.AddDays(1))
        {
            var random = new SeededRandom(machine.GameId, pool.Stake, day, PopsPurpose);
            foreach (var at in Times(random, Poisson(random, PopsPerDay[pool.Place]), dayStart(day)))
            {
                var minutes = (long)(at - since).TotalMinutes;
                var grown = pool.Seed + (pool.Seed * GrowthBpPerDay * minutes / (10_000L * 24 * 60));
                var players = pool.Seed * random.NextBelow(200) / 10_000;
                var symbols = machine.DrawJackpot(random, lines);
                pops.Add(new VirtualWin(pool.Stake, names[random.NextBelow(names.Count)], grown + players, machine.Describe(symbols, jackpot: true), at, Jackpot: true));
                since = at;
            }
        }

        return pops;
    }

    /// <summary>
    /// A game's virtual big wins from <paramref name="from"/> through <paramref name="through"/>, in time order: grids of its own rules
    /// paying <see cref="BigWinStakes"/> line stakes at the least — a bonus round's pay with them — and neither a pop nor free spins.
    /// </summary>
    public static IReadOnlyList<VirtualWin> BigWins(
        ISlotMachine machine, IReadOnlyList<VirtualPool> pools, IReadOnlyList<string> names, DateOnly from, DateOnly through, Func<DateOnly, DateTimeOffset> dayStart)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(dayStart);
        var wins = new List<VirtualWin>();
        if (names.Count == 0 || pools.Count == 0)
        {
            return wins;
        }

        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];
        for (var day = from < Epoch ? Epoch : from; day <= through; day = day.AddDays(1))
        {
            var random = new SeededRandom(machine.GameId, 0, day, WinsPurpose);
            foreach (var at in Times(random, Poisson(random, BigWinsPerDay), dayStart(day)))
            {
                var place = Place(random);
                var pool = pools.FirstOrDefault(each => each.Place == place) ?? pools[0];
                if (BigWin(machine, random, pool.Stake, lines) is { } win)
                {
                    wins.Add(new VirtualWin(pool.Stake, names[random.NextBelow(names.Count)], win.Paid, win.Description, at, Jackpot: false));
                }
            }
        }

        return wins;
    }

    private static (long Paid, string Description)? BigWin(ISlotMachine machine, SeededRandom random, long stake, int[] lines)
    {
        for (var draw = 0; draw < Draws; draw++)
        {
            var symbols = machine.Draw(random);
            var outcome = machine.Evaluate(symbols, stake, lines);
            if (outcome.Jackpot || outcome.FreeSpins > 0)
            {
                continue;
            }

            var paid = outcome.Won;
            if (outcome.OpensBonus && machine.Bonus is { } bonus)
            {
                paid += bonus.Pays(bonus.Draw(random, outcome.BonusSymbols), stake, lines.Length);
            }

            if (paid >= BigWinStakes * stake)
            {
                return (paid, machine.Describe(symbols, jackpot: false, bonus: outcome.OpensBonus));
            }
        }

        return null;
    }

    private static int Place(SeededRandom random)
    {
        var pick = random.NextBelow(BigWinPlaces.Sum());
        for (var place = 0; place < BigWinPlaces.Length; place++)
        {
            pick -= BigWinPlaces[place];
            if (pick < 0)
            {
                return place;
            }
        }

        return 0;
    }

    /// <summary>A count drawn from a Poisson law of mean <paramref name="mean"/> (Knuth's way: small means only).</summary>
    private static int Poisson(SeededRandom random, double mean)
    {
        var limit = Math.Exp(-mean);
        var count = 0;
        for (var product = random.NextUnit(); product > limit; product *= random.NextUnit())
        {
            count++;
        }

        return count;
    }

    /// <summary>The instants of a day's lines, in order: the hour by the day's weights, then the minute and second evenly.</summary>
    private static List<DateTimeOffset> Times(SeededRandom random, int count, DateTimeOffset dayStart)
    {
        var total = HourWeights.Sum();
        var times = new List<DateTimeOffset>(count);
        for (var i = 0; i < count; i++)
        {
            var pick = random.NextBelow(total);
            var hour = 0;
            while (pick >= HourWeights[hour])
            {
                pick -= HourWeights[hour];
                hour++;
            }

            times.Add(dayStart.AddHours(hour).AddSeconds(random.NextBelow(3_600)));
        }

        times.Sort();
        return times;
    }
}

/// <summary>
/// A random source that is the same everywhere for the same key (SplitMix64): what makes a virtual board one board on every host.
/// It decides no money — the virtual board moves none (CLAUDE.md rule 15 asks the cryptographic source of a draw that does).
/// </summary>
public sealed class SeededRandom : IRandomSource
{
    /// <summary>The board's own salt: another use of the same key draws another sequence.</summary>
    private const ulong Salt = 0x5EED5107;

    private ulong _state;

    public SeededRandom(short gameId, long stake, DateOnly day, int purpose)
    {
        _state = Mix(Mix(Mix(Mix(Salt) ^ (ulong)(ushort)gameId) ^ (ulong)stake) ^ (ulong)(uint)day.DayNumber) ^ (ulong)(uint)purpose;
    }

    public int NextBelow(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
        var bound = (ulong)exclusiveMax;
        var threshold = (ulong.MaxValue - bound + 1) % bound;
        while (true)
        {
            var next = Next();
            if (next >= threshold)
            {
                return (int)(next % bound);
            }
        }
    }

    /// <summary>A number in (0, 1): never 0, for the Poisson draw's product.</summary>
    public double NextUnit() => ((Next() >> 11) + 1) * (1.0 / 9007199254740993.0);

    private ulong Next()
    {
        _state += 0x9E3779B97F4A7C15;
        return Mix(_state);
    }

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}

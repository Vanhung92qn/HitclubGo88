namespace Games.BanCa;

/// <summary>
/// A room's virtual pop (docs/THIET-KE-BAN-CA.md §12.3): a jackpot nobody shot, shown in the room's jackpot history beside the real
/// pops — the crowd name that "popped" it (an identity of kind 3), the bullet level, what the jackpot "held". Display only: no row,
/// no money, no notice.
/// </summary>
public sealed record VirtualPop(DateTimeOffset At, long NameId, long Bet, long Amount);

/// <summary>A crowd name as the virtual pops may pick it: from <see cref="Since"/> on, when the name was made.</summary>
public readonly record struct VirtualPopper(long Id, DateTimeOffset Since);

/// <summary>
/// A room's virtual pops, a pure function of the room, its jackpot's seed, its bullet levels, the crowd's names and the business day
/// (owner 2026-11-11: "xếp hạng ảo", about one or two a day each jackpot, the history only). Each day draws its pops from a seed of
/// the room and the day alone, so every host shows the same history, every time: how many (a Poisson law of mean
/// <see cref="PerDay"/>), when (the day's activity by hour), at which level (the room's, the middle ones most), and what the jackpot
/// held — its seed and what it would have grown since the previous virtual pop. The popper is one of the names that existed then,
/// picked by highest random weight: a name made later never takes a past pop, so the history does not change as names are added.
/// </summary>
public static class VirtualPops
{
    /// <summary>The first day of the virtual history: the game opened on 2026-11-07, its history has pages already when it shows.</summary>
    public static readonly DateOnly Epoch = new(2026, 11, 8);

    /// <summary>A jackpot's virtual pops a day, on average (owner 2026-11-11: "khoảng 1–2 lần/ngày mỗi hũ").</summary>
    public const double PerDay = 1.5;

    /// <summary>A jackpot's growth a day between two virtual pops, in parts of ten thousand of its seed: a busy room's 1 % of the bets.</summary>
    public const int GrowthBpPerDay = 2_500;

    /// <summary>The most a pop adds on top of the growth, in parts of ten thousand of the seed: the players' share is never even.</summary>
    public const int MostExtraBp = 300;

    /// <summary>Real amounts are whole tens (a share of 1 % of bets of whole thousands): so are these.</summary>
    private const long Unit = 10;

    /// <summary>An amount on the wire is a JavaScript number (CLAUDE.md rule 13).</summary>
    private const long MostAmount = 9_007_199_254_740_991;

    /// <summary>The share of the pops at each of the room's levels, cheapest first: the middle levels the most, the dearest rarely.</summary>
    private static readonly int[] LevelWeights = [6, 10, 14, 16, 16, 13, 10, 7, 5, 3];

    /// <summary>A day's activity by local hour, for when its pops fall: the evening most.</summary>
    private static readonly int[] HourWeights = [3, 2, 2, 2, 2, 3, 4, 5, 6, 6, 6, 7, 7, 7, 7, 7, 8, 9, 10, 10, 10, 10, 9, 6];

    /// <summary>The virtual history's own salt: another use of a room and a day draws another sequence.</summary>
    private const long Salt = 0x4A5C_0B1C_A400_1993;

    /// <summary>
    /// The virtual pops of <paramref name="room"/> from <see cref="Epoch"/> through <paramref name="through"/>, in time order.
    /// <paramref name="dayStart"/> is the instant a business day begins. No jackpot, no level, or no name yet: no pop.
    /// </summary>
    public static IReadOnlyList<VirtualPop> Of(
        RoomKind room, long seed, IReadOnlyList<long> bets, IReadOnlyList<VirtualPopper> names, DateOnly through, Func<DateOnly, DateTimeOffset> dayStart) =>
        Of(room, 0, seed, null, bets, names, through, dayStart);

    /// <summary>
    /// The virtual pops of one of the room's jackpots, <paramref name="pot"/> — 0 the room's one jackpot, exactly as
    /// <see cref="Of(RoomKind, long, IReadOnlyList{long}, IReadOnlyList{VirtualPopper}, DateOnly, Func{DateOnly, DateTimeOffset})"/>; a god's
    /// (Hải Thần's room 4: 79, 39, step P4d) its own sequence of the room and the day — and never above <paramref name="fullAt"/>, the
    /// ceiling its real jackpot never passes (V605).
    /// </summary>
    public static IReadOnlyList<VirtualPop> Of(
        RoomKind room, int pot, long seed, long? fullAt, IReadOnlyList<long> bets, IReadOnlyList<VirtualPopper> names, DateOnly through,
        Func<DateOnly, DateTimeOffset> dayStart)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(dayStart);
        ArgumentOutOfRangeException.ThrowIfNegative(pot);
        if (fullAt is { } ceiling && (ceiling <= seed || ceiling > MostAmount))
        {
            throw new ArgumentOutOfRangeException(nameof(fullAt), fullAt, "A ceiling above the seed, within a JavaScript number.");
        }

        var pops = new List<VirtualPop>();
        if (room is not (RoomKind.Dragon or RoomKind.Frog) || seed <= 0 || bets.Count == 0 || names.Count == 0)
        {
            return pops;
        }

        var since = dayStart(Epoch);
        for (var day = Epoch; day <= through; day = day.AddDays(1))
        {
            var random = new WorldRandom(Salt ^ (long)room ^ ((long)pot << 32), day.DayNumber);
            foreach (var at in Times(random, Poisson(random, PerDay), dayStart(day)))
            {
                var key = ((long)random.Below(int.MaxValue) << 31) ^ random.Below(int.MaxValue);
                var level = Level(random, bets.Count);
                var extra = random.Below(MostExtraBp + 1);
                if (Popper(names, at, key) is not { } name)
                {
                    continue;
                }

                var minutes = Math.Max(0L, (long)(at - since).TotalMinutes);
                var amount = seed + ((Int128)seed * GrowthBpPerDay * minutes / (10_000 * 24 * 60)) + ((Int128)seed * extra / 10_000);
                pops.Add(new VirtualPop(at, name, bets[level], (long)Int128.Min(amount, fullAt ?? MostAmount) / Unit * Unit));
                since = at;
            }
        }

        return pops;
    }

    /// <summary>The name of highest weight for <paramref name="key"/> among those made by <paramref name="at"/> (rendezvous hashing), or null.</summary>
    private static long? Popper(IReadOnlyList<VirtualPopper> names, DateTimeOffset at, long key)
    {
        long? picked = null;
        var best = 0UL;
        foreach (var name in names)
        {
            if (name.Since > at)
            {
                continue;
            }

            var weight = Mix(name.Id ^ key);
            if (picked is null || weight > best || (weight == best && name.Id < picked))
            {
                picked = name.Id;
                best = weight;
            }
        }

        return picked;
    }

    private static int Level(WorldRandom random, int levels)
    {
        var weights = LevelWeights.AsSpan(0, Math.Min(levels, LevelWeights.Length));
        var total = 0;
        foreach (var weight in weights)
        {
            total += weight;
        }

        var pick = random.Below(total);
        for (var place = 0; place < weights.Length; place++)
        {
            pick -= weights[place];
            if (pick < 0)
            {
                return place;
            }
        }

        return 0;
    }

    /// <summary>A count drawn from a Poisson law of mean <paramref name="mean"/> (Knuth's way: small means only).</summary>
    private static int Poisson(WorldRandom random, double mean)
    {
        var limit = Math.Exp(-mean);
        var count = 0;
        for (var product = random.Fraction(); product > limit; product *= random.Fraction())
        {
            count++;
        }

        return count;
    }

    /// <summary>The instants of a day's pops, in order: the hour by the day's weights, then the second within it evenly.</summary>
    private static List<DateTimeOffset> Times(WorldRandom random, int count, DateTimeOffset dayStart)
    {
        var total = 0;
        foreach (var weight in HourWeights)
        {
            total += weight;
        }

        var times = new List<DateTimeOffset>(count);
        for (var i = 0; i < count; i++)
        {
            var pick = random.Below(total);
            var hour = 0;
            while (pick >= HourWeights[hour])
            {
                pick -= HourWeights[hour];
                hour++;
            }

            times.Add(dayStart.AddHours(hour).AddSeconds(random.Below(3_600)));
        }

        times.Sort();
        return times;
    }

    /// <summary>A 64-bit mix of a value (SplitMix64's finaliser).</summary>
    private static ulong Mix(long value)
    {
        unchecked
        {
            var z = (ulong)value * 0x9E37_79B9_7F4A_7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }
}

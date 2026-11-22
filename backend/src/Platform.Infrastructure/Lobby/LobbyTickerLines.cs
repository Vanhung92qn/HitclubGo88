using System.Globalization;

namespace Platform.Infrastructure.Lobby;

/// <summary>One recent real jackpot pop to show on the ticker: <see cref="Code"/> is the pool's jackpot CODE (game.jackpot_pop.game_id,
/// which is NOT a game id — the Keno lane's lesson: Keno is 4156/4158, plain Bầu Cua is 12).</summary>
public sealed record LobbyTickerPop(int Code, long Amount);

/// <summary>How the lobby ticker is built (News &amp; Mail lane, Phase 2a). Bound from <c>LobbyTicker:*</c>.</summary>
public sealed class LobbyTickerOptions
{
    /// <summary>Lines at the most (the client rotates through them, ~5 s each).</summary>
    public int MostLines { get; init; } = 10;

    /// <summary>A line's length at the most (short enough for the bar).</summary>
    public int MostLineLength { get; init; } = 100;

    /// <summary>Real pop lines at the most, so the rest stay virtual (~60% virtual, the owner, 2026-11-23).</summary>
    public int MostRealLines { get; init; } = 4;

    /// <summary>A real pop is shown only at or above this (admin-tunable later; the owner's default is 50M).</summary>
    public long PopThreshold { get; init; } = 50_000_000;

    /// <summary>A real pop is shown only when it popped this recently — "vừa" must be true, not a months-old pop (the lead, 2026-11-23).</summary>
    public TimeSpan RecentPopWindow { get; init; } = TimeSpan.FromHours(24);

    /// <summary>How often the set is rebuilt and, when it changed, pushed to every lobby.</summary>
    public TimeSpan Period { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// The lobby ticker lines (cmd 104 <c>bcm</c>), Phase 2a of the News &amp; Mail lane. Built per host with no lease, bus or table
/// (CLAUDE.md §2 "đơn giản trước", §8): the VIRTUAL lines are a pure function of (business day, minute bucket, name pool), so every
/// host produces the SAME set for the same minute; the REAL lines are recent jackpot pops the store already filtered by time and
/// threshold (newest first — "vừa"). The owner's mix is ~60% virtual; the names are crowd names (identity.player kind 3, which are
/// ASCII by their CHECK), the amounts plausible, so a line reads like what a game shows. No emoji (a Cocos label may show boxes).
/// </summary>
public static class LobbyTickerLines
{
    // A pop's jackpot code → the game's name, cross-checked against game.jackpot_pool. Keno pops under 4156/4158, plain Bầu Cua under
    // 12, Lộc Thú under 16, classic Xóc Đĩa 9, Tứ Linh 14. A code not here drops the line — never shown as "game".
    private static readonly Dictionary<int, string> PopGames = new()
    {
        [9] = "Xóc Đĩa", [14] = "Xóc Đĩa", [12] = "Bầu Cua", [16] = "Bầu Cua",
        [501] = "Sun Rồng", [506] = "Sun Phụng", [507] = "Rồng Hổ", [508] = "Sun Lân",
        [4156] = "Keno", [4158] = "Keno",
    };

    // A virtual WIN line may name any of these games.
    private static readonly string[] WinGames =
    [
        "Tài Xỉu", "Bầu Cua", "Xóc Đĩa", "Sicbo", "Rồng Hổ", "Baccarat", "Sun Rồng", "Sun Phụng", "Sun Lân", "Keno", "Xèng", "Bắn Cá",
        "Thần Tài", "Thủy Cung", "Hải Tặc", "Avenger", "Kim Cương", "Trên Dưới",
    ];

    // A virtual JACKPOT line may name only a game that HAS a jackpot — never Baccarat (the owner chose no jackpot), nor Tài Xỉu / Sicbo.
    private static readonly string[] JackpotGames =
    [
        "Sun Rồng", "Sun Phụng", "Sun Lân", "Rồng Hổ", "Keno", "Xèng", "Bắn Cá", "Thần Tài", "Thủy Cung", "Hải Tặc", "Avenger",
        "Kim Cương", "Trên Dưới", "Bầu Cua", "Xóc Đĩa",
    ];

    /// <summary>
    /// The ticker lines for a minute: up to <see cref="LobbyTickerOptions.MostRealLines"/> recent real pops (<paramref name="pops"/> is
    /// already time- and threshold-filtered, newest first; a line with an unknown code is dropped), the rest virtual wins/jackpots drawn
    /// deterministically from <paramref name="names"/> — the whole set at most <see cref="LobbyTickerOptions.MostLines"/> lines, each
    /// trimmed. Deterministic in (<paramref name="day"/>, <paramref name="minuteBucket"/>, <paramref name="names"/>): every host agrees.
    /// </summary>
    public static IReadOnlyList<string> Build(
        DateOnly day, long minuteBucket, IReadOnlyList<string> names, IReadOnlyList<LobbyTickerPop> pops, LobbyTickerOptions options)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentNullException.ThrowIfNull(options);

        var lines = new List<string>(options.MostLines);
        var mostReal = Math.Max(0, Math.Min(options.MostRealLines, options.MostLines));

        // Real pops lead, newest first (the store's order), a known code only — never "game".
        foreach (var pop in pops)
        {
            if (lines.Count >= mostReal)
            {
                break;
            }

            if (pop.Amount >= options.PopThreshold && PopGames.TryGetValue(pop.Code, out var name))
            {
                lines.Add($"Hũ {name} vừa nổ {Money(pop.Amount)}!");
            }
        }

        // Virtual wins/jackpots fill the rest, deterministic for the minute.
        var rng = new Mix(Seed(day, minuteBucket));
        var guard = 0;
        while (lines.Count < options.MostLines && guard++ < options.MostLines * 4)
        {
            var line = VirtualLine(ref rng, names);
            if (line is null)
            {
                break; // no names to draw from: keep whatever real lines there are.
            }

            lines.Add(line);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length > options.MostLineLength)
            {
                lines[i] = lines[i][..options.MostLineLength];
            }
        }

        return lines;
    }

    private static string? VirtualLine(ref Mix rng, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return null;
        }

        var name = names[rng.Below(names.Count)];
        // One in four is a jackpot (bigger, and only at a game that has one), the rest ordinary wins at any game.
        if (rng.Below(4) == 0)
        {
            return $"{name} vừa nổ hũ {Money(rng.Between(200_000_000, 3_000_000_000))} tại {JackpotGames[rng.Below(JackpotGames.Length)]}!";
        }

        return $"{name} vừa thắng {Money(rng.Between(10_000_000, 500_000_000))} ở {WinGames[rng.Below(WinGames.Length)]}";
    }

    // "1,5 tỷ" / "500 triệu" / "20 triệu" — short and readable on the bar.
    private static string Money(long amount)
    {
        if (amount >= 1_000_000_000)
        {
            var billions = amount / 100_000_000m / 10m;
            return string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:0.#} tỷ", billions);
        }

        if (amount >= 1_000_000)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} triệu", amount / 1_000_000);
        }

        return amount.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
    }

    // A minute's seed: the business day and the minute within it, so all hosts agree and each minute differs.
    private static ulong Seed(DateOnly day, long minuteBucket) =>
        unchecked(((ulong)day.DayNumber * 1_440UL) + (ulong)minuteBucket + 0x1234_5678_9ABC_DEF0UL);

    // SplitMix64: the same stream on every host (as the games' SeededRandom).
    private struct Mix(ulong state)
    {
        private ulong _state = state;

        public ulong Next()
        {
            unchecked
            {
                _state += 0x9E3779B97F4A7C15UL;
                var z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public int Below(int bound) => (int)(Next() % (ulong)bound);

        public long Between(long low, long high) => low + (long)(Next() % (ulong)(high - low + 1));
    }
}

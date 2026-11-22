using System.Globalization;

namespace Platform.Infrastructure.Lobby;

/// <summary>One real jackpot pop to show on the ticker (from <c>game.jackpot_pop</c>).</summary>
public sealed record LobbyTickerPop(short GameId, long Amount);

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

    /// <summary>How often the set is rebuilt and, when it changed, pushed to every lobby.</summary>
    public TimeSpan Period { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// The lobby ticker lines (cmd 104 <c>bcm</c>), Phase 2a of the News &amp; Mail lane. Built per host with no lease, bus or table
/// (CLAUDE.md §2 "đơn giản trước", §8): the VIRTUAL lines are a pure function of (business day, minute bucket, name pool), so every
/// host produces the SAME set for the same minute; the REAL lines are recent jackpot pops read from the shared DB (same on every host).
/// A host builds the set at startup and every minute, and pushes cmd 104 only when it differs from what it shows. The owner's mix is
/// ~60% virtual; the names are crowd names (identity.player kind 3), the amounts plausible, so a line reads like what a game shows.
/// </summary>
public static class LobbyTickerLines
{
    // Games worth a line, with the owner's wording. Real pops map their game id here; an id not listed shows a generic game word.
    private static readonly (short Gid, string Name)[] Games =
    [
        (501, "Sun Rồng"), (506, "Sun Phụng"), (508, "Sun Lân"), (507, "Rồng Hổ"), (415, "Keno"), (404, "Xèng"),
        (400, "Bắn Cá"), (420, "Baccarat"), (16, "Bầu Cua"), (14, "Xóc Đĩa"), (100, "Tài Xỉu"), (204, "Thần Tài"),
        (205, "Thủy Cung"), (217, "Hải Tặc"), (218, "Avenger"), (202, "Kim Cương"),
    ];

    private static string GameName(short gid)
    {
        foreach (var (g, name) in Games)
        {
            if (g == gid)
            {
                return name;
            }
        }

        return "game";
    }

    /// <summary>
    /// The ticker lines for a minute: up to <see cref="LobbyTickerOptions.MostRealLines"/> real pops (≥ the threshold, biggest first),
    /// the rest virtual wins/jackpots drawn deterministically from <paramref name="names"/> — the whole set at most
    /// <see cref="LobbyTickerOptions.MostLines"/> lines, each trimmed to its length. Deterministic in (<paramref name="day"/>,
    /// <paramref name="minuteBucket"/>, <paramref name="names"/>): every host builds the same.
    /// </summary>
    public static IReadOnlyList<string> Build(
        DateOnly day, long minuteBucket, IReadOnlyList<string> names, IReadOnlyList<LobbyTickerPop> pops, LobbyTickerOptions options)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(pops);
        ArgumentNullException.ThrowIfNull(options);

        var lines = new List<string>(options.MostLines);

        // Real pops first: the biggest few at or above the threshold.
        foreach (var pop in pops
                     .Where(pop => pop.Amount >= options.PopThreshold)
                     .OrderByDescending(pop => pop.Amount)
                     .Take(Math.Max(0, Math.Min(options.MostRealLines, options.MostLines))))
        {
            lines.Add($"🔥 Hũ {GameName(pop.GameId)} vừa nổ {Money(pop.Amount)}!");
        }

        // Virtual wins/jackpots fill the rest, deterministic for the minute.
        var rng = new Mix(Seed(day, minuteBucket));
        var guard = 0;
        while (lines.Count < options.MostLines && guard++ < options.MostLines * 4)
        {
            var line = VirtualLine(ref rng, names);
            if (line is not null)
            {
                lines.Add(line);
            }
            else
            {
                break; // no names to draw from: keep whatever real lines there are.
            }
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
        var game = Games[rng.Below(Games.Length)].Name;
        // One in four is a jackpot (bigger), the rest ordinary wins.
        if (rng.Below(4) == 0)
        {
            return $"💥 {name} vừa nổ hũ {Money(rng.Between(200_000_000, 3_000_000_000))} tại {game}!";
        }

        return $"🎉 {name} vừa thắng {Money(rng.Between(10_000_000, 500_000_000))} ở {game}";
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

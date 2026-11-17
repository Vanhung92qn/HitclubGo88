namespace Platform.GameHost.Games.Bots;

/// <summary>
/// A game's "virtual audience" — a COUNT only, no accounts and no money (owner's rule: real events only touch money; this is
/// just a crowd number for the room's player count). Part of the shared bot layer: a game's display adds it to the real
/// players and the bots present (<see cref="BotPresence"/>) so the room looks as busy as a real one. Requested by the Sicbo
/// room (2026-10-12): <c>cp = real players + BotPresence.InGame(...).Count + BotAudience.Count(gameId, now, zone)</c>.
/// <para>
/// PURE and stateless: the same (gameId, now) gives the same number on every host and colour, with no database, no stored
/// state and no RNG — so the count never jumps when a colour switches. A day curve by LOCAL hour (thin in the small hours,
/// fullest late evening), interpolated within the hour so it does not step at hh:00, with a gentle two-sine shimmer (periods
/// ~7 and ~23 minutes, phase from the game id) so it is alive but never moves more than a unit or two a second.
/// </para>
/// </summary>
internal static class BotAudience
{
    // Peak audience by game. 0 for a game that has not asked for one (then Count is 0). Sicbo (407) measured ~1,000 at the
    // evening peak (live cp 1,063-1,182 at ~22h, of which ~100 are our present bots and a few real players).
    private static long Peak(long gameId) => gameId switch
    {
        407 => 1_000,
        // Xóc Đĩa (server-58 splits it by room); Bầu Cua, whose table shows no count — the curve sets how full it is.
        14 => 1_000,
        16 => 100,
        // Bầu Cua thường (12) as Lộc Thú: owner 2026-10-16.
        12 => 100,
        // Xóc Đĩa thường (9), whose tables show no count either — the curve sets how full they are (2026-10-17).
        9 => 100,
        // Rồng Hổ (507) as Bầu Cua Lộc Thú: owner Q3 2026-10-28 ("đủ như Lộc Thú").
        507 => 100,
        // Baccarat Kim Tài (420) as Sicbo, the same cc30 table of seven seats and a count: owner Q7 2026-10-28 (its live count
        // was never measured).
        420 => 1_000,
        // Roulette 3D (427) as Sicbo and Kim Tài, the same cc30 table of seven seats and a count: owner Q6 2026-11-01 (its live count was never measured).
        427 => 1_000,
        // Xèng Tài Xỉu (404) as Sicbo, Kim Tài and Roulette, the same cc30 table of seven seats and a count: owner Q7 2026-11-05 (its live count was never measured).
        404 => 1_000,
        // Keno (415) as Roulette 3D, the same cc30 table of seven seats and a count: owner 2026-11-05, "duyệt theo đề xuất" (its live count was never measured).
        415 => 1_000,
        // Lô Đề Nhanh (303), whose screen shows no count: the curve sets how many of the crowd's names are in its chat room
        // and how its virtual top's day goes (owner 2026-10-29: "Xếp hạng, bot chat ảo").
        303 => 100,
        // Lô Đề (302) as Lô Đề Nhanh: the curve sets how many of the crowd's names are in its chat room (owner 2026-10-29:
        // "Chưa có chat ảo"); its virtual top goes by the stations' results, not by the day.
        302 => 100,
        // Aviator (506), whose table has no seats: the curve sets how full it is, as Rồng Hổ's (owner's Q5, 2026-11-01).
        506 => 100,
        // Sun Rồng (501), whose table has no seats either: the curve sets how full it is, as Aviator's (owner's Q5, 2026-11-05).
        501 => 100,
        // Kỳ Lân (508), whose table has no seats either: the curve sets how full it is, as Sun Rồng's (owner's Q9, 2026-11-06).
        508 => 100,
        // Rồng Hổ Live (320), a C5 page with no seats: as Bầu Cua Live's (the owner's R6, 2026-11-17, docs/THIET-KE-RONG-HO-LIVE.md §4.5).
        320 => 100,
        // Bầu Cua Live (323), a C5 page with no seats: the curve sets how many of the crowd's names stand at its table (owner 2026-11-13:
        // "người ta + bot bàn ảo", docs/THIET-KE-BAU-CUA-LIVE.md §4.5).
        323 => 100,
        // Xóc Đĩa Live (306), a seatless page: the curve sets how many of its guests stand at the table (owner 2026-11-13, "người ta + bot bàn ảo").
        306 => 100,
        // Tài Xỉu Live (305), whose table has no seats either: the curve sets how full it is, as Sun Rồng's (owner, 2026-11-13: "dùng của riêng ta").
        305 => 100,
        // Xóc Đĩa Techplay (321), a C5 page with no seats: the curve sets how many of its guests stand at the table (owner XC6, 2026-11-17).
        321 => 100,
        // Sicbo Live (322), a seatless C5 page: the curve sets how many of the crowd's names stand at its table and how its ranking's day goes
        // (owner's Q7 2026-11-17, docs/THIET-KE-SICBO-LIVE.md §4.4; the Dealer's own table showed 58-65 players on 2026-11-16).
        322 => 100,
        // Baccarat Live (324), a C5 page with no seats, as Bầu Cua Live's (owner 2026-11-17, docs/THIET-KE-BACCARAT-LIVE.md §7).
        324 => 100,
        // Tài Xỉu Jackpot (327), a C5 page with no seats: the curve sets how many of the crowd's names stand at its table, as Bầu Cua Live's (owner
        // 2026-11-16, docs/THIET-KE-TAI-XIU-JACKPOT.md §4.6).
        327 => 100,
        // Xóc Đĩa Jackpot (329), the same C5 page with its jackpot: as Xóc Đĩa Techplay's (owner XC6, 2026-11-17).
        329 => 100,
        _ => 0,
    };

    // Fraction of the peak at each local hour (index = hour). Trough ~28% in the small hours, 100% at 21-22h; a day's shape.
    private static readonly double[] Day =
    [
        0.62, 0.52, 0.42, 0.33, 0.29, 0.28, 0.30, 0.37,
        0.45, 0.53, 0.60, 0.65, 0.68, 0.68, 0.70, 0.73,
        0.77, 0.82, 0.88, 0.94, 0.98, 1.00, 1.00, 0.82,
    ];

    /// <summary>The virtual audience of <paramref name="gameId"/> at <paramref name="now"/>, in the local <paramref name="zone"/>. Never negative.</summary>
    public static int Count(long gameId, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var peak = Peak(gameId);
        if (peak <= 0)
        {
            return 0;
        }

        var day = Fullness(gameId, now, zone);

        // A gentle shimmer so the number is not flat; two slow sines, phase from the game id. Amplitudes sum to ~4%.
        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = gameId * 0.7;
        var shimmer = 1.0
            + (0.022 * Math.Sin((2 * Math.PI * t / 420.0) + phase))
            + (0.018 * Math.Sin((2 * Math.PI * t / 1380.0) + (phase * 1.9)));

        return Math.Max(0, (int)Math.Round(peak * day * shimmer));
    }

    /// <summary>
    /// How full the room of <paramref name="gameId"/> is at <paramref name="now"/>, 0 to 1 of its peak: the day curve
    /// interpolated within the hour, WITHOUT <see cref="Count"/>'s shimmer — smooth, so what is scaled by it (a seated game's
    /// guests, <see cref="CrowdNames"/>) changes one name at a time, never back and forth. 0 for a game without an audience.
    /// </summary>
    public static double Fullness(long gameId, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return HasAudience(gameId) ? OfDay(now, zone) : 0;
    }

    /// <summary>
    /// The day's shape at <paramref name="now"/>, in the local <paramref name="zone"/>: 0.28 in the small hours to 1 at 21–22h,
    /// interpolated within the hour — continuous across hh:00, no step. What <see cref="Fullness"/> is for a game with an
    /// audience, and what the card bots' pools scale by (CardBotPresence).
    /// </summary>
    public static double OfDay(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var hour = local.Hour;
        var frac = (local.Minute * 60 + local.Second) / 3600.0;
        return Day[hour] + ((Day[(hour + 1) % 24] - Day[hour]) * frac);
    }

    /// <summary>Whether <paramref name="gameId"/> has an audience curve: without one, <see cref="Count"/> and <see cref="Fullness"/> are 0.</summary>
    public static bool HasAudience(long gameId) => Peak(gameId) > 0;
}

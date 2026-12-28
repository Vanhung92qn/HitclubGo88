namespace Platform.Infrastructure.Games.Crowd;

/// <summary>
/// The shape of a day, per mille of a room's fullest, at each local hour — what a game's crowd scales by (docs/THIET-KE-QUAN-LY-BOT.md §3.2).
/// A game has its own (the bot settings' <c>day_permille</c>); <see cref="Shared"/> is the one every game had before, and still
/// the one the wallet bots, the slot bots' spin rate, Trên Dưới and the card pools go by (never edited).
/// </summary>
public static class CrowdDay
{
    /// <summary>Hours in a day: a day's shape has one value each.</summary>
    public const int Hours = 24;

    /// <summary>A day's shape is per mille: 1000 is the room at its fullest.</summary>
    public const int Full = 1_000;

    /// <summary>
    /// The shared day: ~28% in the small hours, full at 21–22h. Per mille of the values every game used (0.62, 0.52, …): a value
    /// over 1000 is the same double as the old literal (IEEE division rounds correctly), so a game seeded with it shows exactly
    /// the names it showed before.
    /// </summary>
    public static IReadOnlyList<short> Shared { get; } =
    [
        620, 520, 420, 330, 290, 280, 300, 370,
        450, 530, 600, 650, 680, 680, 700, 730,
        770, 820, 880, 940, 980, 1000, 1000, 820,
    ];

    /// <summary>
    /// <paramref name="shape"/> at <paramref name="now"/>, in the local <paramref name="zone"/>, as a fraction of the fullest:
    /// the hour's value interpolated towards the next hour's — continuous across hh:00, no step.
    /// </summary>
    public static double At(IReadOnlyList<short> shape, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(zone);
        if (shape.Count != Hours)
        {
            throw new ArgumentException($"A day's shape has {Hours} hours; got {shape.Count}.", nameof(shape));
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var hour = local.Hour;
        var frac = (local.Minute * 60 + local.Second) / 3600.0;
        var here = shape[hour] / (double)Full;
        var next = shape[(hour + 1) % Hours] / (double)Full;
        return here + ((next - here) * frac);
    }

    /// <summary>The shared day at <paramref name="now"/>: what <c>BotAudience.OfDay</c> always was.</summary>
    public static double SharedAt(DateTimeOffset now, TimeZoneInfo zone) => At(Shared, now, zone);

    /// <summary>
    /// A game's peak audience before its settings were read — the number its room's count reached at 21–22h — and 0 for a game that
    /// has none (then it takes no standing guests either). The seed of the settings' <c>audience_peak</c>; whether a game CAN have
    /// guests is <see cref="HasAudience"/>, a fact of its code.
    /// </summary>
    public static long SeedPeak(long gameId) => gameId switch
    {
        // Sicbo (407) measured ~1,000 at the evening peak; Xóc Đĩa Tứ Linh (14) and the cc30 tables (420, 427, 404, 415) as Sicbo.
        407 or 14 or 420 or 427 or 404 or 415 => 1_000,
        // The tables whose count is not shown, or shown from their own guests: the curve sets how full they are.
        16 or 12 or 9 or 507 or 303 or 302 or 506 or 501 or 508 => 100,
        // The Live and C5 pages; Volta 313 and Volta S 325 (V458, V459: standing guests on their pages).
        305 or 306 or 313 or 320 or 321 or 322 or 323 or 324 or 325 or 327 or 328 or 329 or 435 => 100,
        // Tài Xỉu MD5's virtual table (2100; Phiếu B M2, 2026-12-17): standing guests, as the C5 pages'.
        2100 => 100,
        // Xóc Đĩa 2009's house rooms (V802; the owner's ticket of 2026-12-18): standing guests, their count shown from its own guests.
        2009 => 100,
        // Bầu Cua 2012's room (V981; the owner's ticket of 2026-12-26): standing guests, its count shown from its own guests.
        2012 => 100,
        // Bầu Cua Bonus 3012's table (V955; the owner's ticket of 2026-12-27): standing guests, its count shown from its own guests.
        3012 => 100,
        // Aviator Classic's virtual table (2506, V990; the owner's of 2026-12-26): standing guests beside its regulars.
        2506 => 100,
        // Bát Môn 601's virtual table (V985; the owner, 2026-12-26): standing guests, the table's count shown from them.
        601 => 100,
        // Tam Hoa 602's virtual table (V1130; the lead, 2026-12-29): standing guests, the table's bettors (tbU) shown from them.
        602 => 100,
        // Hắc Hồng 610's virtual table (V921; the lead's ticket 23 of 2026-12-27): standing guests, the table's count (tTU) shown from them.
        610 => 100,
        // Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (V810): standing guests, as the C5 pages'.
        2305 or 2306 => 100,
        // Siêu Tốc MD5 2303's chat (V845; the lead's ticket of 2026-12-27): standing guests, who only talk.
        2303 => 100,
        // Đào Vàng 607 (V881; the lead's ticket of 2026-12-27): the names of its "who is playing" list, and the count beside them.
        607 => 100,
        // Number Game 609's room (V901; the ticket of 2026-12-27): standing guests, whose tickets the page's "Vé cược" board shows.
        609 => 100,
        // Keno 2415's room (V1126; the lead, 2026-12-28): standing guests, whose tickets the page's "Cược mới" board shows.
        2415 => 100,
        // Cò Quay Nga 611's virtual table (V931; the lead's ticket 24 of 2026-12-27): standing guests, the table's count (tTU) shown from them.
        611 => 100,
        // Long Tu 612's table (V942; ticket 25 of đợt 4): standing guests, the table's count shown from them.
        612 => 100,
        // Sicbo Dragon 2407's table (V1006; ticket 37 of đợt 4): standing guests, the room's count (cps) and the lobby row's bar
        // shown from them — the bar measures by 100 (RoomItem3998.js:38-72).
        2407 => 100,
        // Baccarat Classic 2420's table (V1041; ticket 43 of đợt 4): standing guests, and the room's count (cps) shown from them — 100,
        // as its sibling Sicbo Dragon 2407, not Kim Tài 420's 1,000: its player-list popup can only page through the guests it has.
        2420 => 100,
        // Sicbo Super 3407's table (V1010; ticket 37 of đợt 4): standing guests, the room's count (cps) and the player-list
        // popup's pages shown from them (action/3932/getTablePlayers).
        3407 => 100,
        // Rồng Hổ Ktek 2507's table (V1076; ticket 50 of đợt 4): standing guests, who fill the table's
        // players list (action/3919/getTablePlayers) and its chat — the 3919 frames carry no count of their own.
        2507 => 100,
        // Bầu Cua Mini 4012's table (V912; the lead's ticket 22 of 2026-12-27): standing guests, whose chips show in the cells' totals.
        4012 => 100,
        _ => 0,
    };

    /// <summary>Whether <paramref name="gameId"/>'s code has standing guests that scale by its day: only those take a Guests place.</summary>
    public static bool HasAudience(long gameId) => SeedPeak(gameId) > 0;
}

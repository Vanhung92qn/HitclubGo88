using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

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
    // Peak audience by game: the seed of each game's audience_peak (CrowdDay.SeedPeak, where each game's reason is kept);
    // 0 for a game that has not asked for one (then Count is 0).
    private static long Peak(long gameId) => CrowdDay.SeedPeak(gameId);

    /// <summary>The virtual audience of <paramref name="gameId"/> at <paramref name="now"/>, in the local <paramref name="zone"/>. Never negative.</summary>
    public static int Count(long gameId, DateTimeOffset now, TimeZoneInfo zone) => Count(gameId, now, zone, null);

    /// <summary>
    /// The virtual audience of <paramref name="gameId"/> at <paramref name="now"/> under its bot settings (docs/THIET-KE-QUAN-LY-BOT.md
    /// §3.2): their peak and their day — none while the game shows no bot. Without settings (<paramref name="knobs"/> null), the seed's.
    /// </summary>
    public static int Count(long gameId, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? knobs)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var peak = PeakOf(gameId, knobs);
        if (peak <= 0)
        {
            return 0;
        }

        var day = Fullness(gameId, now, zone, knobs);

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
    public static double Fullness(long gameId, DateTimeOffset now, TimeZoneInfo zone) => Fullness(gameId, now, zone, null);

    /// <summary>
    /// How full the room of <paramref name="gameId"/> is at <paramref name="now"/> under its bot settings: its own day, 0 while it shows
    /// no bot. Without settings, the shared day.
    /// </summary>
    public static double Fullness(long gameId, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? knobs)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!HasAudience(gameId))
        {
            return 0;
        }

        return knobs is null ? OfDay(now, zone) : knobs.Visible ? CrowdDay.At(knobs.Day, now, zone) : 0;
    }

    /// <summary>
    /// A game's own day at <paramref name="now"/>, for what scales by it without an audience (Bắn Cá's and Xì Hoàng Gia's guests a table,
    /// a top's day): its settings' day, 0 while it shows no bot; without settings, the shared day.
    /// </summary>
    public static double DayOf(BotGameSettings? knobs, DateTimeOffset now, TimeZoneInfo zone) =>
        knobs is null ? OfDay(now, zone) : knobs.Visible ? CrowdDay.At(knobs.Day, now, zone) : 0;

    /// <summary>The audience peak of <paramref name="gameId"/> under its settings, or its seed.</summary>
    public static long PeakOf(long gameId, BotGameSettings? knobs) => knobs?.AudiencePeak ?? Peak(gameId);

    /// <summary>
    /// The day's shape at <paramref name="now"/>, in the local <paramref name="zone"/>: 0.28 in the small hours to 1 at 21–22h,
    /// interpolated within the hour — continuous across hh:00, no step. What <see cref="Fullness"/> is for a game with an
    /// audience, and what the card bots' pools scale by (CardBotPresence).
    /// </summary>
    public static double OfDay(DateTimeOffset now, TimeZoneInfo zone) => CrowdDay.SharedAt(now, zone);

    /// <summary>Whether <paramref name="gameId"/> has an audience curve: without one, <see cref="Count"/> and <see cref="Fullness"/> are 0.</summary>
    public static bool HasAudience(long gameId) => CrowdDay.HasAudience(gameId);
}

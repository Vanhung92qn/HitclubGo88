using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it wins late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record LoDeRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The racers of a Lô Đề game's day, whom its ranking shows beside the real winners (docs/THIET-KE-LO-DE.md §18; owner
/// 2026-10-29: "Xếp hạng, bot chat ảo" — Sicbo's and Baccarat's virtual top, BaccaratVirtualTop): the leader ends the day at
/// about 300 million to a billion, the tenth at tens of millions. Display-only: the crowd's names (kind 3) the bot layer gives
/// the game's top for the business day (<see cref="CrowdNames"/>, Crowd:Uses:&lt;gid&gt;:Racers) — never in its chat room
/// that day —, at most <see cref="Racers"/> of them. What each racer gets is drawn from its own hash (<see cref="CrowdRace"/>),
/// so a name come or gone moves its own row only; no row is written, and every host shows the same. The family's: the game is
/// a parameter.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's and Baccarat's — do not "fix" it back: the invented amounts appear ONLY in the game's
/// ranking answer (<c>/winner-list</c>) — never in chat, announcements, other rankings, history, bot reports, VIP or anything
/// persisted (docs/THIET-KE-BOT-CHUNG.md §1.2: Lô Đề shows nobody's tickets by name). No row is written; a real player always
/// keeps its real amount. A switch of its own takes the invented amounts off the board alone.
/// </remarks>
internal static class LoDeVirtualTop
{
    /// <summary>The racers of a day: at most this many — CrowdNames gives the game's top about as many names, give or take.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with.</summary>
    public const long LeastLeaderTotal = 300_000_000;

    /// <summary>The most the day's leader ends the day with.</summary>
    public const long MostLeaderTotal = 1_000_000_000;

    /// <summary>The k-th racer heads for the leader's total × k^-Decay: the tenth ~6 % of it, tens of millions.</summary>
    public const double Decay = 1.2;

    /// <summary>How far a racer's total strays from its place's (×1 ± this), the leader's excepted.</summary>
    public const double TotalSpread = 0.15;

    /// <summary>The earliest a racer gets to its total: the day's share to this power.</summary>
    public const double EarliestPace = 0.6;

    /// <summary>The latest a racer gets to its total: the day's share to this power.</summary>
    public const double LatestPace = 1.6;

    /// <summary>The amounts are whole thousands: a ticket's smallest stake a number.</summary>
    public const long Unit = 1_000;

    // The family's salt; the game's id is mixed in, so the same name stands apart in each game's top.
    private const ulong RacerSalt = 0x10DE_7090_0000_0001UL;

    /// <summary>The day's leader range: the day's bot settings' where they say, the constants otherwise.</summary>
    public static (long Least, long Most) LeaderOf(BotGameSettings? onDay) => (onDay?.LeaderLeast ?? LeastLeaderTotal, onDay?.LeaderMost ?? MostLeaderTotal);

    /// <summary>
    /// The names <paramref name="day"/>'s racers are drawn from, in id order: the names of <paramref name="crowd"/> that
    /// <see cref="CrowdNames"/> gives game <paramref name="gameId"/>'s top that day — none of them a seat, a guest or one of Tài
    /// Xỉu's crowd anywhere that day; without a Racers line for the game, none: the ranking shows the real winners alone.
    /// </summary>
    public static IReadOnlyList<LoDeCrowdName> NamesOf(
        short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        if (uses.OfDay(gameId, day, calendar) is not { Racers: > 0 })
        {
            return [];
        }

        // Racers are drawn per business day: any instant of it gives the day's.
        var racing = CrowdNames.InUse(
                [.. crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
                gameId,
                CrowdUseKind.Racers,
                calendar.StartOf(day),
                uses,
                calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        return [.. crowd.Where(name => racing.Contains(name.PlayerId))];
    }

    /// <summary>
    /// The racers of <paramref name="day"/> among <paramref name="names"/> — the day's names (<see cref="NamesOf"/>), about
    /// <paramref name="expected"/> of them —: <see cref="Racers"/> at most, the first the leader, each with what its own hash
    /// draws (<see cref="CrowdRace.RacersOf"/>).
    /// </summary>
    public static IReadOnlyList<LoDeRacer> RacersOf(short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected) =>
        RacersOf(gameId, day, names, expected, LeastLeaderTotal, MostLeaderTotal);

    /// <summary>The racers of <paramref name="day"/> (as the overload without a range), the leader ending the day between <paramref name="least"/> and <paramref name="most"/>.</summary>
    public static IReadOnlyList<LoDeRacer> RacersOf(short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected, long least, long most) =>
        RacersOf(new CrowdRace(RacerSalt ^ (ulong)gameId, Racers, least, most, Decay, TotalSpread, EarliestPace, LatestPace), day, names, expected);

    private static IReadOnlyList<LoDeRacer> RacersOf(CrowdRace race, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected) =>
        [.. race.RacersOf(day, names, name => name.PlayerId, expected)
            .Select(racer => new LoDeRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];
}

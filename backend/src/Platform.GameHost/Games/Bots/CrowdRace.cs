using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>One racer of a day's virtual top: its name, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it gets there late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal readonly record struct CrowdRacer<T>(T Name, long Total, double Pace);

/// <summary>
/// How a game's virtual top (Vinh danh ảo) shares a business day out among its racers — the names <see cref="CrowdNames"/>
/// gives the game's top that day (docs/THIET-KE-BOT-CHUNG.md §2.1): the day's leader ends it at a total between
/// <paramref name="LeastLeaderTotal"/> and <paramref name="MostLeaderTotal"/>, the others at about the leader's × k^-Decay at
/// their place k, each a little off it (× 1 ± <paramref name="TotalSpread"/>), each at its own pace. Everything a racer gets is
/// drawn from its own (day, id) hash — never from where it stands in the list, nor from how many race beside it — so a name
/// that joins or leaves the day's racers (a crowd read anew, a host restarted with a name gone) moves its own row and no
/// other, the leader's alone excepted when it is the leader that comes or goes (server-2d, 2026-10-17: the tops drew their
/// racers by index before, and one name out reshuffled the whole board). A pure function: every host and colour shows the
/// same.
/// </summary>
/// <param name="Salt">The game's own, so a name racing in two games' tops stands apart in each.</param>
/// <param name="MostRacers">The most racers a day: past it, the names drawn lowest.</param>
/// <param name="Decay">The k-th racer heads for the leader's total × k^-Decay.</param>
/// <param name="EarliestPace">The earliest a racer gets to its total: the day's share to this power.</param>
/// <param name="LatestPace">The latest a racer gets to its total: the day's share to this power.</param>
internal sealed record CrowdRace(
    ulong Salt, int MostRacers, long LeastLeaderTotal, long MostLeaderTotal, double Decay, double TotalSpread, double EarliestPace, double LatestPace)
{
    private const ulong PlacePart = 1;
    private const ulong SpreadPart = 2;
    private const ulong PacePart = 3;
    private const ulong LeaderPart = 4;

    /// <summary>
    /// The racers of <paramref name="day"/> among <paramref name="names"/>, the leader first, the others as their places go.
    /// Each name draws its place u in [0; 1) from its own hash: the <see cref="MostRacers"/> drawn lowest race (a tie by id);
    /// the lowest leads, heading for the day's leader total; any other heads for that × k^-Decay at k = max(2, (expected + 1)
    /// × u) — with as many names as <paramref name="expected"/>, the k-th lowest u is about k ÷ (expected + 1), so the k-th
    /// place is about k.
    /// </summary>
    /// <param name="expected">How many names the bot layer gives the top a day (its <c>Racers:Size</c>, or a room's part of it).</param>
    public IReadOnlyList<CrowdRacer<T>> RacersOf<T>(DateOnly day, IReadOnlyList<T> names, Func<T, long> idOf, long expected)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(idOf);
        if (names.Count == 0)
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(expected, 1);
        var drawn = names
            .Select(name => (Name: name, Id: idOf(name)))
            .Select(name => (name.Name, name.Id, Place: Draw(day, name.Id, PlacePart)))
            .OrderBy(name => name.Place).ThenBy(name => name.Id)
            .Take(MostRacers)
            .ToList();
        var leader = LeastLeaderTotal + (Uniform(BotPresence.Mix(BotPresence.Mix((ulong)day.DayNumber ^ Salt) ^ LeaderPart)) * (MostLeaderTotal - LeastLeaderTotal));
        var racers = new List<CrowdRacer<T>>(drawn.Count);
        foreach (var (name, id, place) in drawn)
        {
            var total = racers.Count == 0
                ? leader
                : leader * Math.Pow(Math.Max(2, (expected + 1) * place), -Decay) * (1 + (TotalSpread * ((2 * Draw(day, id, SpreadPart)) - 1)));
            racers.Add(new CrowdRacer<T>(name, (long)total, EarliestPace + (Draw(day, id, PacePart) * (LatestPace - EarliestPace))));
        }

        return racers;
    }

    // A name's own draw for the day, one for each part of what it gets: uniform in [0; 1). Each part is spread over all 64 bits
    // and mixed twice: BotPresence.Mix is one multiply, under which two parts a few bits apart would draw nearly alike (the
    // leader, the place drawn lowest, would then always get about the same pace).
    private double Draw(DateOnly day, long id, ulong part) =>
        Uniform(BotPresence.Mix(BotPresence.Mix(
            BotPresence.Mix(BotPresence.Mix(((ulong)id * 0x9E3779B97F4A7C15UL) ^ Salt) ^ ((ulong)day.DayNumber * 0xC2B2AE3D27D4EB4FUL))
            ^ (part * 0xD6E8FEB86659FD93UL))));

    // A uniform draw in [0; 1) from a well-mixed 64-bit value: its top 53 bits.
    private static double Uniform(ulong value) => (value >> 11) * (1.0 / (1UL << 53));
}

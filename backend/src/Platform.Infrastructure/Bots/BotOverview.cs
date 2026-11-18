using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Bots;

/// <summary>How many crowd names a game shows at an instant, by place.</summary>
public sealed record GameShown(short GameId, int Seats, int Guests)
{
    public int Total => Seats + Guests;
}

/// <summary>One instant of the day's curve: what each game shows then.</summary>
public sealed record ShownAt(DateTimeOffset At, IReadOnlyList<GameShown> Games);

/// <summary>
/// The crowd as the admin page shows it (docs/THIET-KE-QUAN-LY-BOT.md §10): what each game shows now, and its curve over the business
/// day — worked out with the hosts' own split (<see cref="CrowdNames"/>) over the versions they hold, so a point is exactly what the
/// tables showed then, or will show (the versions waiting count from their time).
/// </summary>
public static class BotOverview
{
    /// <summary>The step between two points of the day's curve.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(30);

    /// <summary>What each game shows at <paramref name="at"/>.</summary>
    public static ShownAt At(IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, DateTimeOffset at, BusinessCalendar calendar)
    {
        var count = CrowdNames.Count(identities, at, uses, calendar);
        return new ShownAt(at, Games(count));
    }

    /// <summary>The business day of <paramref name="now"/>, a point every <see cref="Step"/> from its start to its end.</summary>
    public static IReadOnlyList<ShownAt> Day(IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, DateTimeOffset now, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var day = calendar.BusinessDayOf(now);
        var from = calendar.StartOf(day);
        var until = calendar.StartOf(day.AddDays(1));
        var points = new List<ShownAt>();
        for (var at = from; at <= until; at += Step)
        {
            points.Add(At(identities, uses, at, calendar));
        }

        return points;
    }

    private static List<GameShown> Games(CrowdCount count) =>
        [.. count.Shown.Keys.Select(key => key.GameId).Distinct().OrderBy(game => game).Select(game => new GameShown(
            (short)game,
            count.Shown.GetValueOrDefault((game, CrowdUseKind.Seats)),
            count.Shown.GetValueOrDefault((game, CrowdUseKind.Guests))))];
}

/// <summary>What a place's names do between two versions of the settings.</summary>
/// <param name="Kept">Names the place holds under both.</param>
/// <param name="Left">Names it holds now but not under the new version.</param>
/// <param name="Came">Names it holds under the new version but not now.</param>
public sealed record PlaceChange(short GameId, CrowdUseKind Kind, int Kept, int Left, int Came)
{
    /// <summary>The share of the place's names now that leave it, 0 to 1.</summary>
    public double LeftShare => Kept + Left == 0 ? 0 : (double)Left / (Kept + Left);
}

/// <summary>
/// What saving a new version would do (docs/THIET-KE-QUAN-LY-BOT.md §3.1, §9 "xem trước"): the rules it breaks, how much of the
/// names the places then take, and — for a change of capacity — whose names move and how many, once every name's stint has gone
/// to it. A change of a game's day or knobs moves none.
/// </summary>
public sealed record BotPreview(
    IReadOnlyList<string> Problems,
    double PlacedBefore,
    double PlacedAfter,
    double Placeable,
    IReadOnlyList<PlaceChange> Places,
    bool RacersChange)
{
    /// <summary>Whether any name changes place (a capacity change).</summary>
    public bool MovesNames => Places.Any(place => place.Left > 0 || place.Came > 0);

    public static BotPreview Of(BotSettings current, BotSettings proposed, IReadOnlyList<CrowdIdentity> identities, DateTimeOffset at, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(proposed);
        var before = CrowdNames.HeldAll(identities, at, current.Crowd, calendar);
        var after = CrowdNames.HeldAll(identities, at, proposed.Crowd, calendar);
        var places = new Dictionary<(long, CrowdUseKind), (int Kept, int Left, int Came)>();
        foreach (var (id, place) in before)
        {
            var kept = after.TryGetValue(id, out var now) && now == place;
            var entry = places.GetValueOrDefault(place);
            places[place] = kept ? entry with { Kept = entry.Kept + 1 } : entry with { Left = entry.Left + 1 };
        }

        foreach (var (id, place) in after)
        {
            if (!before.TryGetValue(id, out var was) || was != place)
            {
                var entry = places.GetValueOrDefault(place);
                places[place] = entry with { Came = entry.Came + 1 };
            }
        }

        var racersBefore = current.Crowd.Uses.ToDictionary(use => use.GameId, use => use.Racers);
        var racersAfter = proposed.Crowd.Uses.ToDictionary(use => use.GameId, use => use.Racers);
        var racersChange = racersBefore.Count != racersAfter.Count
            || racersBefore.Any(pair => racersAfter.GetValueOrDefault(pair.Key) != pair.Value);

        return new BotPreview(
            proposed.Problems(),
            Placed(current.Crowd),
            Placed(proposed.Crowd),
            proposed.Crowd.Placeable,
            [.. places.OrderBy(pair => pair.Key.Item1).ThenBy(pair => pair.Key.Item2)
                .Select(pair => new PlaceChange((short)pair.Key.Item1, pair.Key.Item2, pair.Value.Kept, pair.Value.Left, pair.Value.Came))],
            racersChange);
    }

    /// <summary>The share of the names the places take together (the 0.5 rule's number).</summary>
    public static double Placed(CrowdUses uses)
    {
        ArgumentNullException.ThrowIfNull(uses);
        return uses.Uses.Sum(use => uses.Share(use, CrowdUseKind.Seats) + uses.Share(use, CrowdUseKind.Guests));
    }
}

using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>
/// One place at a seated game's table the crowd's names fill (docs/THIET-KE-BOT-CHUNG.md §2.2): its seats, or its standing
/// guests.
/// </summary>
/// <param name="Size">
/// How many names the place shows at once: always, for the seats; at the room's fullest (its day, <see cref="CrowdDay"/>), for
/// the guests. 0: none.
/// </param>
/// <param name="StayMinutes">How long a name stays there within its stint; the whole stint at most.</param>
public sealed record CrowdPlace(long Size, double StayMinutes)
{
    /// <summary>No name in this place.</summary>
    public static CrowdPlace None { get; } = new(0, CrowdNames.StintMinutes);

    /// <summary>The stay in whole seconds.</summary>
    public long StaySeconds => (long)Math.Round(StayMinutes * 60);
}

/// <summary>What one game takes of the crowd's names (§2.2): names in its seats, standing guests at its table, racers in its virtual top.</summary>
/// <param name="GameId">The game (gid), as <c>game.game_switch</c> names it.</param>
/// <param name="Seats">The names it seats: the table's richest-player candidates.</param>
/// <param name="Guests">Its standing guests.</param>
/// <param name="Racers">How many names race in its virtual top a business day; 0: none.</param>
public sealed record CrowdUse(long GameId, CrowdPlace Seats, CrowdPlace Guests, long Racers);

/// <summary>
/// Which <see cref="CrowdUses"/> holds at an instant (docs/THIET-KE-QUAN-LY-BOT.md §3, §5). <see cref="CrowdNames"/> asks three
/// instants: a name's stint start (where its stint is: Size, StayMinutes), the business day's start (the racers), and now (how
/// full each room is, and whether it shows its bots). A fixed <see cref="CrowdUses"/> is the same at every instant.
/// </summary>
public abstract class CrowdTimeline
{
    /// <summary>The uses in force at <paramref name="at"/>.</summary>
    public abstract CrowdUses At(DateTimeOffset at);

    /// <summary>
    /// A timeline that no longer changes: what one split is worked out on, so a reader that swaps its settings meanwhile cannot
    /// give two instants of the same split from two different reads.
    /// </summary>
    public abstract CrowdTimeline Fixed();

    /// <summary>
    /// Whether the uses are known at all. A host that has not read its settings yet knows none: it shows no crowd name anywhere and
    /// frees none for Tài Xỉu — rather than show a name another host shows elsewhere.
    /// </summary>
    public virtual bool IsKnown => true;

    /// <summary>The newest uses known — in force, or about to be. For a check of what a game is set up with, never for a split.</summary>
    public abstract CrowdUses Newest { get; }

    /// <summary>
    /// Whether the names are split between games at all: when not, every name is Tài Xỉu's. Unknown uses count as split — with
    /// nothing free (<see cref="CrowdNames.Free"/>) — so a host that has not read its settings draws no name another host shows.
    /// </summary>
    public bool IsOn => !IsKnown || Newest.IsOn;

    /// <summary>The use of <paramref name="gameId"/> in the newest uses known, or null when the game takes no name there.</summary>
    public CrowdUse? Of(long gameId) => Newest.Of(gameId);

    /// <summary>
    /// The use of <paramref name="gameId"/> on business day <paramref name="day"/>: in the uses in force when the day began — what
    /// that day's racers are drawn from (<see cref="CrowdNames"/>), so a top's racers and their number agree all day.
    /// </summary>
    public CrowdUse? OfDay(long gameId, DateOnly day, Platform.Core.Time.BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return At(calendar.StartOf(day)).Of(gameId);
    }
}

/// <summary>
/// The games that take names of the crowd (kind 3) and what for (owner, 2026-10-16, §6 question 3: a name shows in ONE place
/// at a time), as one version of the bot settings holds them (docs/THIET-KE-QUAN-LY-BOT.md): the reserve, each game's places
/// and racers, each game's day (how full its room is by the hour) and whether it shows its bots — the same on every host,
/// so <see cref="CrowdNames"/> splits the names between the games with no coordination.
/// <para>
/// <see cref="From"/> reads it from <c>Crowd:Reserve</c> and
/// <c>Crowd:Uses:&lt;gid&gt;:{Seats:{Size, StayMinutes}, Guests:{Size, StayMinutes}, Racers:Size}</c> — every game on the shared
/// day, every game shown — and throws at a setting that cannot hold (places taking more than the names the virtual tops leave
/// them, a stay longer than a stint, a key nobody reads, …). <see cref="Of"/> builds it from the settings; <see cref="Problems"/>
/// says what of it cannot hold.
/// </para>
/// <para>No use at all: nothing is split — every name is free, and Tài Xỉu's crowd draws from all of them, as before.</para>
/// </summary>
public sealed class CrowdUses : CrowdTimeline
{
    public const string ReserveKey = "Crowd:Reserve";
    public const string UsesKey = "Crowd:Uses";

    /// <summary>
    /// The most of the names the places may hold together (docs/THIET-KE-BOT-CHUNG.md §2.1): the rest is Tài Xỉu's crowd's. Kept by
    /// <c>CrowdComposeTests</c> while the uses lived in the compose file; now a rule of the settings.
    /// </summary>
    public const double MostPlaced = 0.5;

    /// <summary>
    /// The fewest of the names no virtual top races on a day: with the places at most <see cref="MostPlaced"/> of them, the places
    /// of any version then fit in the names any other version's racers leave — a name's stint and its day may be two versions.
    /// </summary>
    public const double LeastPlaceable = 0.5;

    private const string SeatsKey = "Seats";
    private const string GuestsKey = "Guests";
    private const string RacersKey = "Racers";
    private const string SizeKey = "Size";
    private const string StayMinutesKey = "StayMinutes";

    private readonly Dictionary<long, CrowdUse> _byGame;
    private readonly Dictionary<long, IReadOnlyList<short>> _days;
    private readonly HashSet<long> _hidden;

    private CrowdUses(long reserve, IReadOnlyList<CrowdUse> uses, Dictionary<long, IReadOnlyList<short>>? days = null, HashSet<long>? hidden = null)
    {
        Reserve = reserve;
        Uses = uses;
        _byGame = uses.ToDictionary(use => use.GameId);
        _days = days ?? [];
        _hidden = hidden ?? [];
    }

    /// <summary>No use: every name is free.</summary>
    public static CrowdUses None { get; } = new(1, []);

    /// <summary>No settings read yet (<see cref="CrowdTimeline.IsKnown"/> false): no name shows anywhere and none is free.</summary>
    public static CrowdTimeline Unknown { get; } = new UnknownTimeline();

    /// <summary>
    /// The uses of one version of the settings: <paramref name="days"/> gives a game its own day (a game without one keeps the
    /// shared day), <paramref name="hidden"/> the games that show no bot now. Nothing is checked here: <see cref="Problems"/> says
    /// what cannot hold, and a version with a problem is never used.
    /// </summary>
    public static CrowdUses Of(
        long reserve, IEnumerable<CrowdUse> uses, IReadOnlyDictionary<long, IReadOnlyList<short>> days, IEnumerable<long> hidden)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(hidden);
        var list = uses.ToList();
        list.Sort((a, b) => a.GameId.CompareTo(b.GameId));
        return new CrowdUses(reserve, list, days.ToDictionary(day => day.Key, day => day.Value), [.. hidden]);
    }

    /// <inheritdoc />
    public override CrowdUses At(DateTimeOffset at) => this;

    /// <inheritdoc />
    public override CrowdTimeline Fixed() => this;

    /// <inheritdoc />
    public override CrowdUses Newest => this;

    /// <summary>
    /// How much of its place <paramref name="kind"/> a game shows at <paramref name="now"/>, 0 to 1: none for a game that shows no
    /// bot now; all of it for the seats; for the guests, the game's day at that instant (<see cref="CrowdDay"/>) — 0 for a game
    /// with no audience. Smooth, so a room fills and empties one name at a time.
    /// </summary>
    public double Fullness(long gameId, CrowdUseKind kind, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (_hidden.Contains(gameId))
        {
            return 0;
        }

        return kind switch
        {
            CrowdUseKind.Seats => 1,
            CrowdUseKind.Guests => CrowdDay.HasAudience(gameId) ? CrowdDay.At(DayOf(gameId), now, zone) : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only a place fills: seats or guests."),
        };
    }

    /// <summary>The day of <paramref name="gameId"/>: its own, or the shared one.</summary>
    public IReadOnlyList<short> DayOf(long gameId) => _days.GetValueOrDefault(gameId) ?? CrowdDay.Shared;

    /// <summary>Whether <paramref name="gameId"/> shows its bots now.</summary>
    public bool Shows(long gameId) => !_hidden.Contains(gameId);

    /// <summary>
    /// What cannot hold in these uses, each said in a sentence; empty when they can. The rules of <see cref="From"/>, plus the
    /// two that let versions follow one another (<see cref="MostPlaced"/>, <see cref="LeastPlaceable"/>) and a sane day.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (Reserve < 1)
        {
            problems.Add($"the reserve must be at least 1; got {Reserve}");
        }

        foreach (var use in Uses)
        {
            foreach (var (kind, place) in new[] { (SeatsKey, use.Seats), (GuestsKey, use.Guests) })
            {
                if (place.Size < 0 || place.Size > Reserve)
                {
                    problems.Add($"game {use.GameId}: {kind} size must be 0 to the reserve ({Reserve}); got {place.Size}");
                }

                if (!(place.StayMinutes >= 1 && place.StayMinutes <= CrowdNames.StintMinutes))
                {
                    problems.Add($"game {use.GameId}: {kind} stay must be 1 to {CrowdNames.StintMinutes} minutes; got {place.StayMinutes}");
                }
            }

            if (use.Guests.Size > 0 && !CrowdDay.HasAudience(use.GameId))
            {
                problems.Add($"game {use.GameId} has no standing guests in its code: its guests would never show");
            }

            if (use.Racers < 0 || use.Racers > Reserve)
            {
                problems.Add($"game {use.GameId}: racers must be 0 to the reserve ({Reserve}); got {use.Racers}");
            }
        }

        foreach (var (game, day) in _days)
        {
            if (day.Count != CrowdDay.Hours || day.Any(value => value < 0 || value > CrowdDay.Full))
            {
                problems.Add($"game {game}: a day is {CrowdDay.Hours} values of 0 to {CrowdDay.Full}");
            }
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        var placed = Uses.Sum(use => Share(use, CrowdUseKind.Seats) + Share(use, CrowdUseKind.Guests));
        if (placed > MostPlaced + 1e-9)
        {
            problems.Add($"the seats and guests take {placed:0.###} of the names; at most {MostPlaced} — the rest is Tài Xỉu's crowd's");
        }

        if (Placeable < LeastPlaceable)
        {
            problems.Add($"the virtual tops race {1 - Placeable:0.###} of the names a day; they must leave at least {LeastPlaceable}");
        }

        return problems;
    }

    /// <summary>
    /// How many names the shares are sized for: the crowd's identities. More names fill every use in proportion, fewer thin
    /// it — so it is the number of identities the crowd has (<c>create-crowd</c>).
    /// </summary>
    public long Reserve { get; }

    /// <summary>
    /// The uses, by ascending game id: the order the places draw names in (a game's seats, then its guests) — a name two places
    /// draw in the same stint is the earlier one's (<see cref="CrowdNames"/>).
    /// </summary>
    public IReadOnlyList<CrowdUse> Uses { get; }

    /// <summary>Whether any game takes names; otherwise every name is free.</summary>
    public new bool IsOn => Uses.Count > 0;

    /// <summary>The use of <paramref name="gameId"/>, or null when the game takes no name.</summary>
    public new CrowdUse? Of(long gameId) => _byGame.GetValueOrDefault(gameId);

    /// <summary>
    /// The share of the names a game holds for <paramref name="kind"/>: for a place, a name shows for its stay only, so the
    /// game holds Size × stint ÷ stay names to show Size (the guests at their peak); for the racers, their number — each out
    /// of the names a game may draw: the reserve less the big names (P7d), which are Tài Xỉu's alone and never shrink another
    /// game's share.
    /// </summary>
    public double Share(CrowdUse use, CrowdUseKind kind)
    {
        ArgumentNullException.ThrowIfNull(use);
        return kind switch
        {
            CrowdUseKind.Seats => PlaceShare(use.Seats),
            CrowdUseKind.Guests => PlaceShare(use.Guests),
            CrowdUseKind.Racers => use.Racers / Drawable,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A crowd name is a seat, a guest or a racer."),
        };
    }

    /// <summary>
    /// The share of the names no virtual top races on a business day — what the places draw from. Each game's racers are drawn
    /// on their own (<see cref="CrowdNames"/>), so a name races in none with the product of each game's odds against.
    /// </summary>
    public double Placeable => Uses.Aggregate(1.0, (left, use) => left * (1 - Math.Min(1, Share(use, CrowdUseKind.Racers))));

    /// <summary>Reads and checks the uses. Throws <see cref="InvalidOperationException"/> naming the setting that cannot hold.</summary>
    public static CrowdUses From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var sections = configuration.GetSection(UsesKey).GetChildren().ToList();
        if (sections.Count == 0)
        {
            return None;
        }

        var reserve = ReadLong(configuration, ReserveKey) ?? throw Invalid($"{ReserveKey} is required once {UsesKey} names a game");
        if (reserve < 1)
        {
            throw Invalid($"{ReserveKey} must be at least 1; got {reserve}");
        }

        var uses = new List<CrowdUse>();
        foreach (var section in sections)
        {
            if (!long.TryParse(section.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var game) || game < 1)
            {
                throw Invalid($"{UsesKey}:{section.Key} must be named by a game id");
            }

            var where = $"{UsesKey}:{game}";
            OnlyKnown(section, where, SeatsKey, GuestsKey, RacersKey);
            if (!section.GetSection(SeatsKey).Exists() && !section.GetSection(GuestsKey).Exists() && !section.GetSection(RacersKey).Exists())
            {
                throw Invalid($"{where} takes neither {SeatsKey}, {GuestsKey} nor {RacersKey}");
            }

            var seats = Place(section, where, SeatsKey, reserve);
            var guests = Place(section, where, GuestsKey, reserve);
            if (guests.Size > 0 && !CrowdDay.HasAudience(game))
            {
                throw Invalid($"{where}:{GuestsKey}: game {game} has no audience curve (CrowdDay) to scale its guests by — none would ever show");
            }

            var racers = 0L;
            var racersSection = section.GetSection(RacersKey);
            if (racersSection.Exists())
            {
                OnlyKnown(racersSection, $"{where}:{RacersKey}", SizeKey);
                racers = Size(racersSection, $"{where}:{RacersKey}", reserve);
            }

            uses.Add(new CrowdUse(game, seats, guests, racers));
        }

        uses.Sort((a, b) => a.GameId.CompareTo(b.GameId));
        var built = new CrowdUses(reserve, uses);

        // The places draw from the names no top races today: together they fit in those.
        var total = uses.Sum(use => built.Share(use, CrowdUseKind.Seats) + built.Share(use, CrowdUseKind.Guests));
        var placeable = built.Placeable;
        if (total > placeable + 1e-9)
        {
            throw Invalid(
                $"{UsesKey}: the seats' and guests' shares add up to {total:0.###} of the names — more than the {placeable:0.###} " +
                $"of the {ReserveKey} ({reserve}) no virtual top races in a day; lower a {SizeKey} or a {RacersKey} size, " +
                $"raise a {StayMinutesKey} or the reserve");
        }

        return built;
    }

    private double PlaceShare(CrowdPlace place) =>
        place.Size == 0 ? 0 : place.Size * ((double)CrowdNames.StintSeconds / place.StaySeconds) / Drawable;

    // The names a game may draw: the reserve less the big names, which CrowdNames hands to no game but Tài Xỉu's big entries —
    // a band's share is of these, so a place still shows its Size once the big names are taken out of it.
    private double Drawable => Reserve * (1 - (CrowdBigNames.PerMille / 1_000.0));

    // One place of a game (Seats, Guests): none when not set.
    private static CrowdPlace Place(IConfigurationSection game, string where, string key, long reserve)
    {
        var section = game.GetSection(key);
        if (!section.Exists())
        {
            return CrowdPlace.None;
        }

        var at = $"{where}:{key}";
        OnlyKnown(section, at, SizeKey, StayMinutesKey);
        var size = Size(section, at, reserve);
        var stay = ReadDouble(section, StayMinutesKey) ?? CrowdNames.StintMinutes;
        // Written so that a "NaN" fails it too.
        if (!(stay >= 1 && stay <= CrowdNames.StintMinutes))
        {
            throw Invalid($"{at}:{StayMinutesKey} must be 1 to {CrowdNames.StintMinutes} (a stint); got {stay}");
        }

        return new CrowdPlace(size, stay);
    }

    private static long Size(IConfigurationSection section, string where, long reserve)
    {
        var size = ReadLong(section, SizeKey) ?? throw Invalid($"{where}:{SizeKey} is required");
        return size <= reserve ? size : throw Invalid($"{where}:{SizeKey} must be 0 to {ReserveKey} ({reserve}); got {size}");
    }

    // A key nobody reads cannot hold either: a misspelt StayMinutes would silently be the whole stint.
    private static void OnlyKnown(IConfigurationSection section, string where, params string[] known)
    {
        foreach (var child in section.GetChildren())
        {
            if (!known.Contains(child.Key, StringComparer.OrdinalIgnoreCase))
            {
                throw Invalid($"{where}:{child.Key} is no setting; {where} takes {string.Join(", ", known)}");
            }
        }
    }

    private static long? ReadLong(IConfiguration configuration, string key)
    {
        var text = configuration[key];
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Invalid($"{Path(configuration, key)} must be a whole number; got '{text}'");
    }

    private static double? ReadDouble(IConfiguration configuration, string key)
    {
        var text = configuration[key];
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return double.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Invalid($"{Path(configuration, key)} must be a number; got '{text}'");
    }

    private static string Path(IConfiguration configuration, string key) =>
        configuration is IConfigurationSection section ? $"{section.Path}:{key}" : key;

    private static InvalidOperationException Invalid(string message) => new(message);

    // No settings read yet: nothing known, nothing shown, nothing free.
    private sealed class UnknownTimeline : CrowdTimeline
    {
        public override CrowdUses At(DateTimeOffset at) => None;

        public override CrowdTimeline Fixed() => this;

        public override CrowdUses Newest => None;

        public override bool IsKnown => false;
    }
}

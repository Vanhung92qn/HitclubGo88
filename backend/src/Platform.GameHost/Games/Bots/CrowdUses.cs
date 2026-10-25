using System.Globalization;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// One place at a seated game's table the crowd's names fill (docs/THIET-KE-BOT-CHUNG.md §2.2): its seats, or its standing
/// guests.
/// </summary>
/// <param name="Size">
/// How many names the place shows at once: always, for the seats; at the audience's peak (<see cref="BotAudience"/>), for the
/// guests. 0: none.
/// </param>
/// <param name="StayMinutes">How long a name stays there within its stint; the whole stint at most.</param>
internal sealed record CrowdPlace(long Size, double StayMinutes)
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
internal sealed record CrowdUse(long GameId, CrowdPlace Seats, CrowdPlace Guests, long Racers);

/// <summary>
/// The games that take names of the crowd (kind 3) and what for (owner, 2026-10-16, §6 question 3: a name shows in ONE place
/// at a time). Read once at startup from <c>Crowd:Reserve</c> and
/// <c>Crowd:Uses:&lt;gid&gt;:{Seats:{Size, StayMinutes}, Guests:{Size, StayMinutes}, Racers:Size}</c> — the same on every host,
/// so <see cref="CrowdNames"/> splits the names between the games with no coordination. A setting that cannot hold (places
/// taking more than the names the virtual tops leave them, a stay longer than a stint, a key nobody reads, …) throws, and the
/// host does not start.
/// <para>
/// No use at all: nothing is split — every name is free, and Tài Xỉu's crowd draws from all of them, as before. Each game
/// ships its own lines with the table that takes the names.
/// </para>
/// </summary>
internal sealed class CrowdUses
{
    public const string ReserveKey = "Crowd:Reserve";
    public const string UsesKey = "Crowd:Uses";

    private const string SeatsKey = "Seats";
    private const string GuestsKey = "Guests";
    private const string RacersKey = "Racers";
    private const string SizeKey = "Size";
    private const string StayMinutesKey = "StayMinutes";

    private readonly Dictionary<long, CrowdUse> _byGame;

    private CrowdUses(long reserve, IReadOnlyList<CrowdUse> uses)
    {
        Reserve = reserve;
        Uses = uses;
        _byGame = uses.ToDictionary(use => use.GameId);
    }

    /// <summary>No use: every name is free.</summary>
    public static CrowdUses None { get; } = new(1, []);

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
    public bool IsOn => Uses.Count > 0;

    /// <summary>The use of <paramref name="gameId"/>, or null when the game takes no name.</summary>
    public CrowdUse? Of(long gameId) => _byGame.GetValueOrDefault(gameId);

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
            if (guests.Size > 0 && !BotAudience.HasAudience(game))
            {
                throw Invalid($"{where}:{GuestsKey}: game {game} has no audience curve (BotAudience) to scale its guests by — none would ever show");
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
    private double Drawable => Reserve * (1 - (CrowdSplit.BigNamesPerMille / 1_000.0));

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
}

using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Bots;

/// <summary>
/// One game's bot knobs in a version of the settings (docs/THIET-KE-QUAN-LY-BOT.md §3, §4.1: <c>game.bot_game_settings</c>). A null
/// knob is one the game does not have (tips outside the Live pages, a top where there is none).
/// </summary>
/// <param name="Visible">The game shows its bots now: its seats, guests, audience, chat and top.</param>
/// <param name="Seats">Its seats' names (or regulars): capacity — changing it moves names (§3.1).</param>
/// <param name="Guests">Its standing guests at the room's fullest: capacity — changing it moves names (§3.1).</param>
/// <param name="Day">Its day: per mille of its fullest at each local hour, 24 values (§3.2). Moves no name between games.</param>
/// <param name="Racers">Names racing in its virtual top a business day: from the next day (§3.1).</param>
public sealed record BotGameSettings(
    short GameId,
    bool Visible,
    CrowdPlace Seats,
    CrowdPlace Guests,
    IReadOnlyList<short> Day,
    long Racers,
    short? PerDeskMost = null,
    short? BetPercent = null,
    int? AudiencePeak = null,
    bool? ChatOn = null,
    int? ChatPerHour = null,
    short? IconPermille = null,
    bool? TalkUnwatched = null,
    short? HistoryLines = null,
    short? TipEverySeconds = null,
    short? TipsPerMinute = null,
    bool? TopOn = null,
    long? LeaderLeast = null,
    long? LeaderMost = null)
{
    /// <summary>Whether the game takes crowd names at all: a seat, a guest or a racer.</summary>
    public bool TakesNames => Seats.Size > 0 || Guests.Size > 0 || Racers > 0;

    /// <summary>What of this game's knobs cannot hold, each in a sentence (beyond its crowd use, which <see cref="CrowdUses.Problems"/> checks).</summary>
    public IEnumerable<string> Problems()
    {
        if (BetPercent is < 0 or > 100)
        {
            yield return $"game {GameId}: the guests' bet share is 0 to 100%; got {BetPercent}";
        }

        if (IconPermille is < 0 or > 1_000)
        {
            yield return $"game {GameId}: the icon share is 0 to 1000 per mille; got {IconPermille}";
        }

        if (PerDeskMost is < 0 or > 3)
        {
            yield return $"game {GameId}: guests a desk are 0 to 3; got {PerDeskMost}";
        }

        if (LeaderLeast is { } least && LeaderMost is { } most && least > most)
        {
            yield return $"game {GameId}: the top's leader least ({least}) is over its most ({most})";
        }
    }
}

/// <summary>
/// One version of the WHOLE bot settings (docs/THIET-KE-QUAN-LY-BOT.md §4.1: <c>game.bot_settings_version</c> and its games'
/// rows): saved together, in force together from <see cref="EffectiveAt"/> on every host at once.
/// </summary>
public sealed class BotSettings
{
    public BotSettings(long version, long? baseVersion, DateTimeOffset effectiveAt, long reserve, IEnumerable<BotGameSettings> games,
        DateTimeOffset createdAt = default, long? createdBy = null, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        Version = version;
        BaseVersion = baseVersion;
        EffectiveAt = effectiveAt;
        Reserve = reserve;
        CreatedAt = createdAt;
        CreatedBy = createdBy;
        Note = note;
        Games = games.ToDictionary(game => game.GameId);
        Crowd = CrowdUses.Of(
            reserve,
            Games.Values.Where(game => game.TakesNames).Select(game => new CrowdUse(game.GameId, game.Seats, game.Guests, game.Racers)),
            Games.Values.ToDictionary(game => (long)game.GameId, game => game.Day),
            Games.Values.Where(game => !game.Visible).Select(game => (long)game.GameId));
    }

    public long Version { get; }

    public long? BaseVersion { get; }

    public DateTimeOffset EffectiveAt { get; }

    public long Reserve { get; }

    public DateTimeOffset CreatedAt { get; }

    public long? CreatedBy { get; }

    public string? Note { get; }

    public IReadOnlyDictionary<short, BotGameSettings> Games { get; }

    /// <summary>The crowd's split of this version: what <see cref="CrowdNames"/> works on.</summary>
    public CrowdUses Crowd { get; }

    /// <summary>The knobs of <paramref name="gameId"/>, or null for a game this version does not set.</summary>
    public BotGameSettings? Of(short gameId) => Games.GetValueOrDefault(gameId);

    /// <summary>What of this version cannot hold, each in a sentence; empty when it can. A version with a problem is never applied.</summary>
    public IReadOnlyList<string> Problems() => [.. Crowd.Problems(), .. Games.Values.OrderBy(game => game.GameId).SelectMany(game => game.Problems())];
}

/// <summary>
/// The versions a host knows, as a <see cref="CrowdTimeline"/>: at any instant the version in force — of those whose time has come,
/// the newest. Immutable: a reader builds a new one when it reads a new version or a cancel.
/// </summary>
public sealed class BotSettingsHistory : CrowdTimeline
{
    private readonly BotSettings[] _byVersion;

    public BotSettingsHistory(IEnumerable<BotSettings> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        _byVersion = [.. versions.OrderBy(settings => settings.Version)];
        if (_byVersion.Length == 0)
        {
            throw new ArgumentException("A history holds at least one version.", nameof(versions));
        }
    }

    /// <summary>Every version known, by version.</summary>
    public IReadOnlyList<BotSettings> Versions => _byVersion;

    /// <summary>The newest version known: in force, or waiting for its time.</summary>
    public BotSettings NewestVersion => _byVersion[^1];

    /// <summary>
    /// The version in force at <paramref name="at"/>: of those whose time has come, the newest; before any has come, the oldest
    /// known (a host keeps the version before its window for that).
    /// </summary>
    public BotSettings SettingsAt(DateTimeOffset at)
    {
        for (var i = _byVersion.Length - 1; i >= 0; i--)
        {
            if (_byVersion[i].EffectiveAt <= at)
            {
                return _byVersion[i];
            }
        }

        return _byVersion[0];
    }

    /// <summary>The versions not in force yet at <paramref name="now"/>, oldest first.</summary>
    public IEnumerable<BotSettings> PendingAt(DateTimeOffset now) => _byVersion.Where(settings => settings.EffectiveAt > now && settings.Version > SettingsAt(now).Version);

    /// <inheritdoc />
    public override CrowdUses At(DateTimeOffset at) => SettingsAt(at).Crowd;

    /// <inheritdoc />
    public override CrowdTimeline Fixed() => this;

    /// <inheritdoc />
    public override CrowdUses Newest => NewestVersion.Crowd;
}

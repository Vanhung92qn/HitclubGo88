using System.Collections.Frozen;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta;

/// <summary>A guest of a Volta page's virtual table: a crowd name standing at the page (no wallet, no seat).</summary>
internal sealed record VoltaGuest(long PlayerId, string DisplayName);

/// <summary>
/// A Volta version's bot switches (<c>Volta:Classic:Bots</c> for 313): its virtual table — guests shown betting, display only
/// (docs/THIET-KE-VOLTA.md §B.5.9) —, its guests' chat and the virtual top of its ranking. The compose sets the master only
/// (<c>Volta__Classic__Bots__Enabled</c>); the rest are the bot settings' (docs/THIET-KE-QUAN-LY-BOT.md §16.2) — read here only for a host
/// without them (a test). Off unless set. The game's own switch (game.game_switch) is a different thing: these only decorate a table that is open.
/// </summary>
internal sealed class VoltaBotOptions
{
    /// <summary>The ceiling of chat lines a minute when nobody tunes it: Q-V9's 600 an hour.</summary>
    public const int DefaultChatPerMinute = 10;

    public required short GameId { get; init; }

    /// <summary>The master: the virtual table on the host.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether the guests talk in the room, for a host without the bot settings: only with the virtual table on — they are its guests.</summary>
    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    /// <summary>The ceiling of chat lines a minute, for a host without the bot settings (the pace clamps it to 1–60).</summary>
    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    /// <summary>Whether the day's racers stand in the ranking beside the real winners, for a host without the bot settings.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static string EnabledKey(string section) => section + ":Enabled";

    public static string ChatEnabledKey(string section) => section + ":ChatEnabled";

    public static string ChatPerMinuteKey(string section) => section + ":ChatPerMinute";

    public static string VirtualTopEnabledKey(string section) => section + ":VirtualTopEnabled";

    public static VoltaBotOptions From(IConfiguration configuration, short gameId, string section)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = configuration.GetValue<bool>(EnabledKey(section));
        return new VoltaBotOptions
        {
            GameId = gameId,
            Enabled = enabled,
            ChatEnabled = configuration.GetValue<bool>(ChatEnabledKey(section)),
            ChatPerMinute = configuration.GetValue(ChatPerMinuteKey(section), DefaultChatPerMinute),
            VirtualTopEnabled = enabled && configuration.GetValue<bool>(VirtualTopEnabledKey(section)),
        };
    }
}

/// <summary>
/// The crowd's names at the Volta pages now — the bot layer's "Guests" and "Racers" of each version (CrowdNames, by the bot settings' line of
/// the game), as many as its fullness of the hour calls for, each in one place at a time. Names only: no money, no row. Any thread.
/// </summary>
internal sealed class VoltaCrowd(IEnumerable<VoltaBotOptions> versions, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private readonly FrozenDictionary<short, VoltaBotOptions> _versions = versions.ToFrozenDictionary(version => version.GameId);
    private Known _known = Known.None;

    /// <summary>Whether a version's virtual table is on (its master switch).</summary>
    public bool Enabled(short gameId) => _versions.TryGetValue(gameId, out var version) && version.Enabled;

    /// <summary>Whether any version's virtual table is on: the roster reads the names then.</summary>
    public bool AnyEnabled => _versions.Values.Any(version => version.Enabled);

    /// <summary>The version's options; null for a game no version registered.</summary>
    public VoltaBotOptions? OptionsOf(short gameId) => _versions.GetValueOrDefault(gameId);

    /// <summary>The versions on, whose guests the crowd places (their split known: none of them while the bot settings are unread).</summary>
    public IEnumerable<short> Nameless => _versions.Values.Where(version => version.Enabled && uses.IsKnown && uses.Of(version.GameId) is null)
        .Select(version => version.GameId);

    /// <summary>The crowd's names as read now.</summary>
    public void Know(IReadOnlyList<VoltaCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>The names racing in the version's virtual top on <paramref name="day"/> (drawn per business day); none while off.</summary>
    public IReadOnlyList<VoltaGuest> RacersOn(short gameId, DateOnly day) =>
        Enabled(gameId) ? Named(gameId, CrowdUseKind.Racers, calendar.StartOf(day)) : [];

    /// <summary>How many racers a day the bot layer gives the version.</summary>
    public long RacersADayOn(short gameId, DateOnly day) => uses.OfDay(gameId, day, calendar)?.Racers ?? 0;

    /// <summary>The guests at the version's page at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<VoltaGuest> GuestsAt(short gameId, DateTimeOffset at) => Enabled(gameId) ? Named(gameId, CrowdUseKind.Guests, at) : [];

    private List<VoltaGuest> Named(short gameId, CrowdUseKind kind, DateTimeOffset at)
    {
        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, gameId, kind, at, uses, calendar).Select(identity => new VoltaGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for the Volta pages every <see cref="VoltaCrowd.RosterEvery"/>, while a version's virtual table is on.</summary>
internal sealed partial class VoltaCrowdRoster(VoltaCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<VoltaCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.AnyEnabled)
        {
            return;
        }

        var store = new VoltaCrowdStore(dataSource);
        var warned = new HashSet<short>();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, ex);
            }

            // Said once the split is known (the bot settings read), never before: a check at startup would cry wolf at every deploy.
            foreach (var gameId in crowd.Nameless)
            {
                if (warned.Add(gameId))
                {
                    Nameless(logger, gameId);
                }
            }

            try
            {
                await Task.Delay(VoltaCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Volta (game {GameId}): its virtual table is on but the bot settings name no guests for it: it shows nobody")]
    private static partial void Nameless(ILogger logger, short gameId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Volta: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Roulette;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>
/// Roulette C5's bot switches (<c>Roulette:Live:Bots</c>): its virtual table — guests shown betting at the table, display only
/// (docs/THIET-KE-ROULETTE-C5.md §7) —, its guests' chat and tips, and the virtual top of its ranking. Compose sets the master switch
/// <see cref="EnabledKey"/> alone; every other knob is the bot settings' in the database (docs/THIET-KE-QUAN-LY-BOT.md §16), read when used
/// (<see cref="LiveBotKnobs"/>); the values here are what a host without them (a test) goes by. Off unless set.
/// </summary>
internal sealed class RouletteLiveBotOptions
{
    public const string Section = "Roulette:Live:Bots";

    public const string EnabledKey = Section + ":Enabled";

    public const string ChatEnabledKey = Section + ":ChatEnabled";

    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";

    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The ceiling of chat lines a minute when nobody tunes it: the C5 pages' (the owner's 7th note of 2026-11-17).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>Between two of the guests' tip turns when nobody tunes it: this to half as much again (the owner: every 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The ceiling of the guests' tips a minute when nobody tunes it: above what the turns and bursts make, a guard against a flood.</summary>
    public const int DefaultTipsPerMinute = 24;

    /// <summary>Whether the virtual table shows its guests (the master switch).</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether the guests at the table talk in its chat room when the bot settings say nothing: only with the virtual table on.</summary>
    public bool ChatEnabled { get; init; }

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>Whether the day's racers stand in the page's ranking when the bot settings say nothing: only with the virtual table on.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static RouletteLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new RouletteLiveBotOptions
        {
            Enabled = configuration.GetValue<bool>(EnabledKey),
            ChatEnabled = configuration.GetValue<bool>(ChatEnabledKey),
            VirtualTopEnabled = configuration.GetValue<bool>(EnabledKey) && configuration.GetValue<bool>(VirtualTopEnabledKey),
            ChatPerMinute = configuration.GetValue(ChatPerMinuteKey, DefaultChatPerMinute),
            TipEverySeconds = configuration.GetValue(TipEverySecondsKey, DefaultTipEverySeconds),
            TipsPerMinute = configuration.GetValue(TipsPerMinuteKey, DefaultTipsPerMinute),
        };
    }
}

/// <summary>A crowd name standing at Roulette C5's table: a name and its id, nothing more (no wallet, no login, no row of ours).</summary>
internal readonly record struct RouletteLiveGuest(long PlayerId, string DisplayName);

/// <summary>
/// The crowd's names that stand at Roulette C5's table now — the bot layer's "Guests" of game 435 (CrowdNames), as many as its fullness of
/// the hour calls for, each in one place at a time — and the day's racers of its virtual top. Names only: no money, no row. Any thread.
/// </summary>
internal sealed class RouletteLiveCrowd(RouletteLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private const short GameId = global::Games.Roulette.Live.RouletteLiveRules.Id;

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>
    /// On, the split known, and no name for game 435: the table shows nobody — the startup says so. Not before the split is known: with the bot
    /// settings in the database, the names come with their first read (docs/THIET-KE-QUAN-LY-BOT.md §16.2).
    /// </summary>
    public bool Nameless => Enabled && uses.IsKnown && uses.Of(GameId) is null;

    /// <summary>The crowd's names as read now (the family's <see cref="RouletteHistoryStore.ReadCrowdNamesAsync"/>).</summary>
    public void Know(IReadOnlyList<RouletteCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known(
            [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
            names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<RouletteLiveGuest> GuestsAt(DateTimeOffset at) => Names(CrowdUseKind.Guests, at);

    /// <summary>The names racing in the virtual top on <paramref name="day"/> (drawn per business day); none while off.</summary>
    public IReadOnlyList<RouletteLiveGuest> RacersOn(DateOnly day) => Names(CrowdUseKind.Racers, calendar.StartOf(day));

    /// <summary>How many racers a day the bot layer gives game 435.</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(GameId, day, calendar)?.Racers ?? 0;

    private IReadOnlyList<RouletteLiveGuest> Names(CrowdUseKind kind, DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, GameId, kind, at, uses, calendar)
            .Select(identity => new RouletteLiveGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Roulette C5's table every <see cref="RouletteLiveCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class RouletteLiveCrowdRoster(RouletteLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<RouletteLiveCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        // The family's store reads the crowd's names alone here (identity.player): nothing of Roulette 3D's rounds.
        var store = new RouletteHistoryStore(dataSource, global::Games.Roulette.Live.RouletteLiveRules.Id);
        var said = false;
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

            if (!said && crowd.Nameless)
            {
                Nameless(logger);
                said = true;
            }

            try
            {
                await Task.Delay(RouletteLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Roulette C5's virtual table is on but the bot settings name no guests for game 435: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette C5: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

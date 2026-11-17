using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// Sicbo Live's virtual table, its guests' chat and its ranking's racers, from configuration (<c>Sicbo:Live:Bots</c>;
/// docs/THIET-KE-SICBO-LIVE.md §4.4–§4.6). Off unless set; the chat and the racers only with the table.
/// </summary>
internal sealed class SicboLiveBotOptions
{
    public const string Section = "Sicbo:Live:Bots";
    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string TipEverySecondsKey = Section + ":TipEverySeconds";
    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The room's chat lines a minute at most: 20, as 305/306/321/329 (the owner's 7th note of 2026-11-17; Q8's 8 before).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>A tip turn every this many seconds to half as much again: 12–18 s (the owner's round 3, 2026-11-16; Q8).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The virtual tips' own ceiling a minute.</summary>
    public const int DefaultTipsPerMinute = 24;

    public bool Enabled { get; init; }

    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    public bool VirtualTopEnabled { get; init; }

    public static SicboLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new SicboLiveBotOptions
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

/// <summary>A name of the crowd at Sicbo Live's table: its id (kind 3, no wallet, no login) and the name the page shows.</summary>
internal sealed record SicboLiveGuest(long PlayerId, string DisplayName);

/// <summary>
/// The crowd's names Sicbo Live uses (docs/THIET-KE-SICBO-LIVE.md §4.4): the guests standing at its table now and the day's racers, drawn by
/// CrowdNames for game 322 (<c>Crowd:Uses:322:*</c>) — one name in one place at a time across the games. Display only. Any thread.
/// </summary>
internal sealed class SicboLiveCrowd(SicboLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private const short GameId = global::Games.Sicbo.Live.SicboLiveRules.Id;

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On, but configuration names no use of the crowd for 322: the table would show nobody.</summary>
    public bool Nameless => Enabled && uses.Of(GameId) is null;

    /// <summary>The crowd's names as read now (no test account, no Tài Xỉu pool: SicboHistoryStore.ReadCrowdNamesAsync).</summary>
    public void Know(IReadOnlyList<SicboCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(
            ref _known,
            new Known([.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>The guests standing at the table at <paramref name="at"/>, as many as the room's fullness calls for; none while off.</summary>
    public IReadOnlyList<SicboLiveGuest> GuestsAt(DateTimeOffset at) => Enabled ? InUse(CrowdUseKind.Guests, at) : [];

    /// <summary>The day's racers of the ranking's virtual top; none while off.</summary>
    public IReadOnlyList<SicboLiveGuest> RacersOn(DateOnly day) => Enabled ? InUse(CrowdUseKind.Racers, calendar.StartOf(day)) : [];

    /// <summary>How many racers a day the configuration asks for.</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(GameId, day, calendar)?.Racers ?? 0;

    private List<SicboLiveGuest> InUse(CrowdUseKind kind, DateTimeOffset at)
    {
        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, GameId, kind, at, uses, calendar).Select(identity => new SicboLiveGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names every <see cref="SicboLiveCrowd.RosterEvery"/> while the virtual table is on; a failed read keeps the last.</summary>
internal sealed partial class SicboLiveCrowdRoster(SicboLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<SicboLiveCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        if (crowd.Nameless)
        {
            Nameless(logger);
        }

        var store = new SicboHistoryStore(dataSource);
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

            try
            {
                await Task.Delay(SicboLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Sicbo Live's virtual table is on but Crowd:Uses names no guests for game 322: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo Live: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

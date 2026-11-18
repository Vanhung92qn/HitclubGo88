using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>A name of the crowd (kind 3) at Baccarat Live's table: a guest of the virtual table, a racer of its ranking, a voice of its chat.</summary>
internal sealed record BaccaratLiveGuest(long PlayerId, string DisplayName);

/// <summary>
/// Baccarat Live's bot switches (docs/THIET-KE-BACCARAT-LIVE.md §7; the owner's Q6, Q7 of 2026-11-17, as 323's): the virtual table, its chat and
/// virtual tips, its ranking's racers. Off unless configured on (compose turns them on).
/// </summary>
internal sealed class BaccaratLiveBotOptions
{
    public const string Section = "Baccarat:Live:Bots";
    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string TipEverySecondsKey = Section + ":TipEverySeconds";
    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The room's ceiling of guest lines a minute: 305/306's, the C5 pages' standard since the owner's note of 2026-11-17 (the first
    /// 4, 323's, was never reached).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>A tip turn every this many seconds to half as much again (323's round 4: 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The virtual tips' own ceiling a minute, apart from the lines'.</summary>
    public const int DefaultTipsPerMinute = 24;

    /// <summary>The virtual table: the crowd's names standing at the page, their chips in its totals and count. Display only.</summary>
    public bool Enabled { get; init; }

    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>The ranking's racers: only with the virtual table.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static BaccaratLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new BaccaratLiveBotOptions
        {
            Enabled = configuration.GetValue<bool>(EnabledKey),
            ChatEnabled = configuration.GetValue<bool>(ChatEnabledKey),
            VirtualTopEnabled = configuration.GetValue<bool>(EnabledKey) && configuration.GetValue<bool>(VirtualTopEnabledKey),
            ChatPerMinute = Math.Clamp(configuration.GetValue(ChatPerMinuteKey, DefaultChatPerMinute), 1, 60),
            TipEverySeconds = Math.Clamp(configuration.GetValue(TipEverySecondsKey, DefaultTipEverySeconds), 1, 600),
            TipsPerMinute = Math.Clamp(configuration.GetValue(TipsPerMinuteKey, DefaultTipsPerMinute), 1, 120),
        };
    }
}

/// <summary>
/// Who stands at Baccarat Live's table beyond our players, as names only — never money (docs/THIET-KE-BACCARAT-LIVE.md §7): the crowd's
/// names CrowdNames gives game 324 at a moment (Crowd:Uses:324), a name in ONE place at a time (docs/THIET-KE-BOT-CHUNG.md §3.1). None while
/// the virtual table is off.
/// </summary>
internal sealed class BaccaratLiveCrowd(BaccaratLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private const short GameId = global::Games.Baccarat.Live.BaccaratLiveRules.Id;

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On, and the bot layer gives the game no name (no Crowd:Uses line for it): it shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(GameId) is null;

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<BaccaratCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known(
            [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
            names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>
    /// Whether this host draws the guests as every other host does: the crowd's names read at least once and the split's settings known.
    /// Before that the guests it would draw are none where the others show some. Any thread.
    /// </summary>
    public bool Ready => !ReferenceEquals(Volatile.Read(ref _known), Known.None) && uses.IsKnown;

    /// <summary>The standing guests at <paramref name="at"/>: as many as the room's fullness calls for. None while off. Any thread.</summary>
    public IReadOnlyList<BaccaratLiveGuest> GuestsAt(DateTimeOffset at) => InUse(CrowdUseKind.Guests, at);

    /// <summary>The day's racers of the ranking. None while off. Any thread.</summary>
    public IReadOnlyList<BaccaratLiveGuest> RacersOn(DateOnly day) => InUse(CrowdUseKind.Racers, calendar.StartOf(day));

    /// <summary>How many racers a day the game is given.</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(GameId, day, calendar)?.Racers ?? 0;

    private List<BaccaratLiveGuest> InUse(CrowdUseKind kind, DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, GameId, kind, at, uses, calendar).Select(identity => new BaccaratLiveGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Baccarat Live every <see cref="BaccaratLiveCrowd.RosterEvery"/> (the family's store, gid 324).</summary>
internal sealed partial class BaccaratLiveCrowdRoster(BaccaratLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<BaccaratLiveCrowdRoster> logger)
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

        var store = new BaccaratHistoryStore(dataSource, global::Games.Baccarat.Live.BaccaratLiveRules.Id);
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
                await Task.Delay(BaccaratLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat Live's virtual table is on but Crowd:Uses names no guests for game 324: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Live: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

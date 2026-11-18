using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// Bầu Cua Live's bot switches (<c>BauCua:Live:Bots</c>): its virtual table — guests shown betting at the table, display only
/// (docs/THIET-KE-BAU-CUA-LIVE.md §4.5) —, its guests' chat (§4.3) and the virtual top of its ranking (§4.6). Off unless set.
/// </summary>
internal sealed class BauCuaLiveBotOptions
{
    public const string Section = "BauCua:Live:Bots";

    public const string EnabledKey = Section + ":Enabled";

    public const string ChatEnabledKey = Section + ":ChatEnabled";

    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";

    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>
    /// The ceiling of chat lines a minute when nobody tunes it: 305/306's (the owner's 7th note of 2026-11-17, "chat ảo RẤT ít", for every C5
    /// page — before, 4, raised from the first 24 an hour on 2026-11-16, and never reached).
    /// </summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>Between two of the guests' tip turns when nobody tunes it: this to half as much again (the owner, 2026-11-16: every 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The ceiling of the guests' tips a minute when nobody tunes it: above what the turns and bursts make, a guard against a flood.</summary>
    public const int DefaultTipsPerMinute = 24;

    /// <summary>Whether the virtual table shows its guests.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether the guests at the table talk in its chat room: only with the virtual table on — they are its guests.</summary>
    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    /// <summary>The ceiling of chat lines a minute (BauCuaLiveChatPace clamps it to 1–60): the room says no more however many guests there are.</summary>
    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    /// <summary>Between two of the guests' tip turns, in seconds (BauCuaLiveChatPace clamps it to 1–3600; a turn waits this to half as much again).</summary>
    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    /// <summary>The ceiling of the guests' tips a minute (BauCuaLiveChatPace clamps it to 1–120): the tips' own, not the lines'.</summary>
    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>Whether the day's racers stand in the page's ranking beside the real winners: only with the virtual table on, as 305's and 306's.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static BauCuaLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new BauCuaLiveBotOptions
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

/// <summary>
/// The crowd's names that stand at Bầu Cua Live's table now — the bot layer's "Guests" of game 323 (CrowdNames, <c>Crowd:Uses:323</c>),
/// as many as its fullness of the hour calls for (BotAudience), each in one place at a time. Names only: no money, no row. Any thread.
/// </summary>
internal sealed class BauCuaLiveCrowd(BauCuaLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On with no <c>Crowd:Uses:323</c> line: the table shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(BauCuaLiveRulesId) is null;

    /// <summary>The crowd's names as read now (BauCuaHistoryStore.ReadCrowdIdentitiesAsync).</summary>
    public void Know(IReadOnlyList<BauCuaCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>The names racing in the virtual top on <paramref name="day"/> (Crowd:Uses:323:Racers, drawn per business day); none while off.</summary>
    public IReadOnlyList<BauCuaBot> RacersOn(DateOnly day)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, BauCuaLiveRulesId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
            .Select(identity => new BauCuaBot(identity.Id, known.Names[identity.Id]))];
    }

    /// <summary>How many racers a day the bot layer gives game 323 (Crowd:Uses:323:Racers:Size).</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(BauCuaLiveRulesId, day, calendar)?.Racers ?? 0;

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<BauCuaBot> GuestsAt(DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, BauCuaLiveRulesId, CrowdUseKind.Guests, at, uses, calendar)
            .Select(identity => new BauCuaBot(identity.Id, known.Names[identity.Id]))];
    }

    private const short BauCuaLiveRulesId = global::Games.BauCua.Live.BauCuaLiveRules.Id;

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Bầu Cua Live's table every <see cref="BauCuaLiveCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class BauCuaLiveCrowdRoster(BauCuaLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<BauCuaLiveCrowdRoster> logger)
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

        var store = new BauCuaHistoryStore(dataSource, global::Games.BauCua.Live.BauCuaLiveRules.Id);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                crowd.Know(await store.ReadCrowdIdentitiesAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, ex);
            }

            try
            {
                await Task.Delay(BauCuaLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Bầu Cua Live's virtual table is on but Crowd:Uses names no guests for game 323: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bầu Cua Live: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

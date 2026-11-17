using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>
/// Rồng Hổ Live's bot switches (<c>RongHo:Live:Bots</c>): its virtual table — guests shown betting at the table, display only
/// (docs/THIET-KE-RONG-HO-LIVE.md §4.5) —, its guests' chat and virtual tips (§4.3) and the virtual top of its ranking (§4.6), as Bầu Cua Live's
/// (the owner's standard of 2026-11-16 for every live page). Off unless set.
/// </summary>
internal sealed class RongHoLiveBotOptions
{
    public const string Section = "RongHo:Live:Bots";

    public const string EnabledKey = Section + ":Enabled";

    public const string ChatEnabledKey = Section + ":ChatEnabled";

    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";

    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The ceiling of chat lines a minute when nobody tunes it: 305/306's, as every C5 game's since the owner's 7th note of
    /// 2026-11-17 ("chat ảo RẤT ít": the first 4, Bầu Cua Live's, was never reached).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>Between two of the guests' tip turns when nobody tunes it: this to half as much again (the owner, 2026-11-16: every 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The ceiling of the guests' tips a minute when nobody tunes it: above what the turns and bursts make, a guard against a flood.</summary>
    public const int DefaultTipsPerMinute = 24;

    public bool Enabled { get; init; }

    public bool ChatEnabled { get; init; }

    /// <summary>The guests talk only with the virtual table on: they are its guests.</summary>
    public bool ChatOn => Enabled && ChatEnabled;

    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>Whether the day's racers stand in the page's ranking beside the real winners: only with the virtual table on.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static RongHoLiveBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new RongHoLiveBotOptions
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
/// The crowd's names that stand at Rồng Hổ Live's table now — the bot layer's "Guests" of game 320 (CrowdNames, <c>Crowd:Uses:320</c>), as many
/// as its fullness of the hour calls for (BotAudience), each in one place at a time. Names only: no money, no row. Any thread.
/// </summary>
internal sealed class RongHoLiveCrowd(RongHoLiveBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private const short GameId = global::Games.RongHo.Live.RongHoLiveRules.Id;

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On with no <c>Crowd:Uses:320</c> line: the table shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(GameId) is null;

    /// <summary>The crowd's names as read now (RongHoHistoryStore.ReadCrowdIdentitiesAsync).</summary>
    public void Know(IReadOnlyList<RongHoCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>The names racing in the virtual top on <paramref name="day"/> (Crowd:Uses:320:Racers, drawn per business day); none while off.</summary>
    public IReadOnlyList<RongHoBot> RacersOn(DateOnly day) => Enabled ? Placed(CrowdUseKind.Racers, calendar.StartOf(day)) : [];

    /// <summary>How many racers a day the bot layer gives game 320 (Crowd:Uses:320:Racers:Size).</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(GameId, day, calendar)?.Racers ?? 0;

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<RongHoBot> GuestsAt(DateTimeOffset at) => Enabled ? Placed(CrowdUseKind.Guests, at) : [];

    private IReadOnlyList<RongHoBot> Placed(CrowdUseKind use, DateTimeOffset at)
    {
        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, GameId, use, at, uses, calendar).Select(identity => new RongHoBot(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Rồng Hổ Live's table every <see cref="RongHoLiveCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class RongHoLiveCrowdRoster(RongHoLiveCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<RongHoLiveCrowdRoster> logger)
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

        var store = new RongHoHistoryStore(dataSource, global::Games.RongHo.Live.RongHoLiveRules.Id);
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
                await Task.Delay(RongHoLiveCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Rồng Hổ Live's virtual table is on but Crowd:Uses names no guests for game 320: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rồng Hổ Live: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

using Npgsql;
using Games.TaiXiu.C5Jackpot;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu.C5Jackpot;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>A guest of the virtual table: a crowd name standing at the page (no wallet, no seat).</summary>
internal sealed record TaiXiuC5JackpotGuest(long PlayerId, string DisplayName);

/// <summary>
/// Tài Xỉu Jackpot's bot switches (<c>TaiXiuC5Jackpot:Bots</c>): its virtual table — guests shown betting, display only
/// (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.6) —, its guests' chat and tips (§4.3) and the virtual top of its ranking (§4.7). Off unless set. The
/// game's own switch (game.game_switch) is a different thing: these only decorate a table that is open.
/// </summary>
internal sealed class TaiXiuC5JackpotBotOptions
{
    public const string Section = "TaiXiuC5Jackpot:Bots";

    public const string EnabledKey = Section + ":Enabled";

    public const string ChatEnabledKey = Section + ":ChatEnabled";

    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";

    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";

    public const string TipEverySecondsKey = Section + ":TipEverySeconds";

    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The ceiling of chat lines a minute when nobody tunes it: 305/306's, since the owner's 7th note of 2026-11-17 ("chat ảo RẤT ít":
    /// 323's 4 was never reached by its pace).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>Between two of the guests' tip turns when nobody tunes it: this to half as much again (the owner, 2026-11-16: every 12–18 s).</summary>
    public const int DefaultTipEverySeconds = 12;

    /// <summary>The ceiling of the guests' tips a minute when nobody tunes it: above what the turns and bursts make, a guard against a flood.</summary>
    public const int DefaultTipsPerMinute = 24;

    /// <summary>Whether the virtual table shows its guests.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether the guests talk and tip in the room: only with the virtual table on — they are its guests.</summary>
    public bool ChatEnabled { get; init; }

    public bool ChatOn => Enabled && ChatEnabled;

    /// <summary>The ceiling of chat lines a minute (the pace clamps it to 1–60).</summary>
    public int ChatPerMinute { get; init; } = DefaultChatPerMinute;

    /// <summary>Between two of the guests' tip turns, in seconds (the pace clamps it to 1–3600; a turn waits this to half as much again).</summary>
    public int TipEverySeconds { get; init; } = DefaultTipEverySeconds;

    /// <summary>The ceiling of the guests' tips a minute (the pace clamps it to 1–120): the tips' own, not the lines'.</summary>
    public int TipsPerMinute { get; init; } = DefaultTipsPerMinute;

    /// <summary>Whether the day's racers stand in the page's ranking beside the real winners: only with the virtual table on.</summary>
    public bool VirtualTopEnabled { get; init; }

    public static TaiXiuC5JackpotBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new TaiXiuC5JackpotBotOptions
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
/// The crowd's names that stand at Tài Xỉu Jackpot's table now — the bot layer's "Guests" of game 327 (CrowdNames, <c>Crowd:Uses:327</c>), as many as
/// its fullness of the hour calls for (BotAudience), each in one place at a time — and the day's racers of its top. Names only: no money, no row.
/// Any thread.
/// </summary>
internal sealed class TaiXiuC5JackpotCrowd(TaiXiuC5JackpotBotOptions options, CrowdUses uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>On with no <c>Crowd:Uses:327</c> line: the table shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(TaiXiuC5JackpotRules.Gid) is null;

    /// <summary>The crowd's names as read now.</summary>
    public void Know(IReadOnlyList<TaiXiuC5JackpotCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>The names racing in the virtual top on <paramref name="day"/> (Crowd:Uses:327:Racers, drawn per business day); none while off.</summary>
    public IReadOnlyList<TaiXiuC5JackpotGuest> RacersOn(DateOnly day) =>
        Enabled ? Named(CrowdUseKind.Racers, calendar.StartOf(day)) : [];

    /// <summary>How many racers a day the bot layer gives game 327 (Crowd:Uses:327:Racers:Size).</summary>
    public long RacersADay => uses.Of(TaiXiuC5JackpotRules.Gid)?.Racers ?? 0;

    /// <summary>The guests at the table at <paramref name="at"/>; none while off.</summary>
    public IReadOnlyList<TaiXiuC5JackpotGuest> GuestsAt(DateTimeOffset at) => Enabled ? Named(CrowdUseKind.Guests, at) : [];

    private List<TaiXiuC5JackpotGuest> Named(CrowdUseKind kind, DateTimeOffset at)
    {
        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, TaiXiuC5JackpotRules.Gid, kind, at, uses, calendar)
            .Select(identity => new TaiXiuC5JackpotGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>Reads the crowd's names for Tài Xỉu Jackpot's table every <see cref="TaiXiuC5JackpotCrowd.RosterEvery"/>, while its virtual table is on.</summary>
internal sealed partial class TaiXiuC5JackpotCrowdRoster(TaiXiuC5JackpotCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<TaiXiuC5JackpotCrowdRoster> logger)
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

        var store = new TaiXiuC5JackpotCrowdStore(dataSource);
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
                await Task.Delay(TaiXiuC5JackpotCrowd.RosterEvery, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu Jackpot's virtual table is on but Crowd:Uses names no guests for game 327: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu Jackpot: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

/// <summary>
/// Whether a Tài Xỉu Jackpot page is open on this host: every live game socket is told the table at least once a second (its heartbeat), so a seat
/// told within <see cref="Within"/> is a page still there. The guests' chat speaks only to a host with a page to hear it. Any thread.
/// </summary>
internal sealed class TaiXiuC5JackpotAudience
{
    /// <summary>A page told the table this recently is still open.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(5);

    private long _seenTicks = long.MinValue;

    /// <summary>A seat was told the table at <paramref name="at"/>.</summary>
    public void Seen(DateTimeOffset at) => Interlocked.Exchange(ref _seenTicks, at.UtcTicks);

    public bool WatchedAt(DateTimeOffset now)
    {
        var seen = Interlocked.Read(ref _seenTicks);
        return seen != long.MinValue && now.UtcTicks - seen <= Within.Ticks;
    }
}

using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>A name of the crowd (kind 3) at Baccarat Long Bảo's table: a guest of the virtual table, a racer of its ranking, a voice of its chat.</summary>
internal sealed record BaccaratLongBaoGuest(long PlayerId, string DisplayName);

/// <summary>
/// Baccarat Long Bảo's bot switches (docs/THIET-KE-BACCARAT-LONG-BAO.md §7): the virtual table, its chat and virtual tips, its ranking's
/// racers. The compose holds the master switch alone (<c>Baccarat__LongBao__Bots__Enabled</c>); every other knob is the bot settings' in the
/// database, read where it is used (LiveBotKnobs) — these values serve a host on its configuration alone (the tests).
/// </summary>
internal sealed class BaccaratLongBaoBotOptions
{
    public const string Section = "Baccarat:LongBao:Bots";
    public const string EnabledKey = Section + ":Enabled";
    public const string ChatEnabledKey = Section + ":ChatEnabled";
    public const string VirtualTopEnabledKey = Section + ":VirtualTopEnabled";
    public const string ChatPerMinuteKey = Section + ":ChatPerMinute";
    public const string TipEverySecondsKey = Section + ":TipEverySeconds";
    public const string TipsPerMinuteKey = Section + ":TipsPerMinute";

    /// <summary>The room's ceiling of guest lines a minute: the C5 pages' standard (the owner's note of 2026-11-17).</summary>
    public const int DefaultChatPerMinute = 20;

    /// <summary>A tip turn every this many seconds to half as much again (12–18 s, the C5 standard).</summary>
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

    public static BaccaratLongBaoBotOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new BaccaratLongBaoBotOptions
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
/// Who stands at Baccarat Long Bảo's table beyond our players, as names only — never money (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.1): the
/// crowd's names CrowdNames gives game 328 at a moment (the bot settings' place for it), a name in ONE place at a time. None while the
/// virtual table is off.
/// </summary>
internal sealed class BaccaratLongBaoCrowd(BaccaratLongBaoBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private const short GameId = global::Games.Baccarat.LongBao.BaccaratLongBaoRules.Id;

    private Known _known = Known.None;

    public bool Enabled => options.Enabled;

    /// <summary>
    /// On, and the bot layer gives the game no name: it shows nobody — the startup says so. Not before the split is known: the bot settings
    /// are read after the services are made, and the names come then (docs/THIET-KE-QUAN-LY-BOT.md §16.2).
    /// </summary>
    public bool Nameless => Enabled && uses.IsKnown && uses.Of(GameId) is null;

    /// <summary>Whether the split of the names is known yet (the bot settings read at least once).</summary>
    public bool SplitKnown => uses.IsKnown;

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<BaccaratCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known(
            [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
            names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>The standing guests at <paramref name="at"/>: as many as the room's fullness calls for. None while off. Any thread.</summary>
    public IReadOnlyList<BaccaratLongBaoGuest> GuestsAt(DateTimeOffset at) => InUse(CrowdUseKind.Guests, at);

    /// <summary>The day's racers of the ranking. None while off. Any thread.</summary>
    public IReadOnlyList<BaccaratLongBaoGuest> RacersOn(DateOnly day) => InUse(CrowdUseKind.Racers, calendar.StartOf(day));

    /// <summary>How many racers a day the game is given.</summary>
    public long RacersADayOn(DateOnly day) => uses.OfDay(GameId, day, calendar)?.Racers ?? 0;

    private List<BaccaratLongBaoGuest> InUse(CrowdUseKind kind, DateTimeOffset at)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return [.. CrowdNames.InUse(known.Identities, GameId, kind, at, uses, calendar).Select(identity => new BaccaratLongBaoGuest(identity.Id, known.Names[identity.Id]))];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());
    }
}

/// <summary>
/// Reads the crowd's names for Baccarat Long Bảo every <see cref="BaccaratLongBaoCrowd.RosterEvery"/> (the family's store, gid 328), and says
/// once — when the bot settings are known — that the game was given no name, if so.
/// </summary>
internal sealed partial class BaccaratLongBaoCrowdRoster(
    BaccaratLongBaoCrowd crowd, NpgsqlDataSource dataSource, TimeProvider time, ILogger<BaccaratLongBaoCrowdRoster> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        var store = new BaccaratHistoryStore(dataSource, global::Games.Baccarat.LongBao.BaccaratLongBaoRules.Id);
        var namelessSaid = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!namelessSaid && crowd.SplitKnown)
            {
                namelessSaid = true;
                if (crowd.Nameless)
                {
                    Nameless(logger);
                }
            }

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
                await Task.Delay(namelessSaid ? BaccaratLongBaoCrowd.RosterEvery : TimeSpan.FromSeconds(10), time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat Long Bảo's virtual table is on but the bot settings name no guests for game 328: it shows nobody")]
    private static partial void Nameless(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Long Bảo: the crowd's names could not be read; the last ones stand")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}

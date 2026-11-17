using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The bot settings as this HOST last read them (docs/THIET-KE-QUAN-LY-BOT.md §5): every version in force within a day, and every
/// version waiting for its time, so every host — both colours — switches at the same instant. Read every <see cref="Period"/>:
/// a version is never changed once saved, so a read asks only for versions after the newest known, and the cancels.
/// <list type="bullet">
/// <item>A version that breaks a rule (<see cref="BotSettings.Problems"/>) is refused: never applied, said in the host's report.
///   Every host runs the same rules, so every host refuses the same version.</item>
/// <item>A read that fails changes nothing: what the host knew stands — a version it had read still takes effect on time. The
///   host keeps running every game.</item>
/// <item>Before its first read the host knows no version: no crowd name shows, none is free (<see cref="CrowdUses.Unknown"/>).
///   It reads once before the games start (at most <see cref="FirstReadMost"/>), then every period.</item>
/// </list>
/// With <c>BotSettings:Source</c> other than <c>Database</c> (tests, a developer's machine) the settings are the configuration's
/// <c>Crowd:*</c> lines, read once, as before the settings had a table.
/// </summary>
internal sealed partial class BotSettingsCache : BackgroundService, IBotKnobs
{
    public const string SourceKey = "BotSettings:Source";
    public const string DatabaseSource = "Database";

    /// <summary>How often the settings are read: a version takes effect 90 s after it is saved (60 s at least, V440).</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How far back the versions are kept: a name's stint started at most 20 minutes ago, the business day at most a day ago —
    /// both must find the version in force then.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(26);

    /// <summary>The most the first read holds the games back at start.</summary>
    public static readonly TimeSpan FirstReadMost = TimeSpan.FromSeconds(15);

    private readonly IBotSettingsStore? _store;
    private readonly TimeProvider _time;
    private readonly ILogger<BotSettingsCache> _logger;
    private readonly string _host;
    private readonly LiveTimeline _timeline;

    // The loop's own: every valid version known, by version; the refused ones and why; the newest version seen; failures in a row.
    private readonly SortedDictionary<long, BotSettings> _known = [];
    private readonly SortedDictionary<long, string> _refused = [];
    private long _newestSeen;
    private int _failures;

    // What every reader sees: swapped whole.
    private volatile CrowdTimeline _current;

    public BotSettingsCache(IConfiguration configuration, IServiceProvider services, TimeProvider time, ILogger<BotSettingsCache> logger)
        : this(configuration, IsDatabase(configuration) ? services.GetRequiredService<IBotSettingsStore>() : null, time, logger, Environment.MachineName)
    {
    }

    private static bool IsDatabase(IConfiguration configuration) =>
        string.Equals(configuration[SourceKey], DatabaseSource, StringComparison.OrdinalIgnoreCase);

    internal BotSettingsCache(IConfiguration configuration, IBotSettingsStore? store, TimeProvider time, ILogger<BotSettingsCache> logger, string host)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _time = time;
        _logger = logger;
        _host = host;
        _timeline = new LiveTimeline(this);
        FromDatabase = IsDatabase(configuration);
        if (FromDatabase)
        {
            // One source: the settings live in the database; a Crowd:Uses line left in the configuration would never be read.
            if (configuration.GetSection(CrowdUses.UsesKey).GetChildren().Any() || configuration[CrowdUses.ReserveKey] is not null)
            {
                throw new InvalidOperationException(
                    $"{SourceKey} is {DatabaseSource}: the crowd's uses are the bot settings' (game.bot_game_settings); take the {CrowdUses.UsesKey} and {CrowdUses.ReserveKey} lines out of the configuration");
            }

            _store = store ?? throw new InvalidOperationException($"{SourceKey} is {DatabaseSource} but no settings store is registered");
            _current = CrowdUses.Unknown;
        }
        else
        {
            _current = CrowdUses.From(configuration);
        }
    }

    /// <summary>Whether the settings are read from the database (production) rather than the configuration.</summary>
    public bool FromDatabase { get; }

    /// <summary>The crowd's split as this host knows it, live: every game's crowd asks it.</summary>
    public CrowdTimeline Timeline => _timeline;

    /// <summary>The versions known, or null before the first read and with the configuration as the source.</summary>
    public BotSettingsHistory? History => _current as BotSettingsHistory;

    /// <inheritdoc />
    public BotGameSettings? Now(short gameId) => History?.SettingsAt(_time.GetUtcNow()).Of(gameId);

    /// <inheritdoc />
    public BotGameSettings? OnDay(short gameId, DateOnly day, Platform.Core.Time.BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return History?.SettingsAt(calendar.StartOf(day)).Of(gameId);
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (FromDatabase)
        {
            // Read once before the games start, so their first round and their start-up checks see the settings.
            using var first = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            first.CancelAfter(FirstReadMost);
            while (!first.IsCancellationRequested && History is null)
            {
                try
                {
                    await ReadAsync(first.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (first.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    // The first read ran out of its time: the games start, the loop reads on.
                    break;
                }

                if (History is null && !first.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), _time, first.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }

            if (History is null)
            {
                Log.NotReadAtStart(_logger, FirstReadMost.TotalSeconds);
            }
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!FromDatabase)
        {
            return;
        }

        try
        {
            while (true)
            {
                await Task.Delay(Period, _time, stoppingToken).ConfigureAwait(false);
                await ReadAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>ONE read of the settings, and the host's report. The loop's body; tests take it by hand.</summary>
    internal async Task ReadAsync(CancellationToken cancellationToken)
    {
        BotSettingsRead read;
        try
        {
            read = await _store!.ReadAsync(_newestSeen, Window, cancellationToken).ConfigureAwait(false);
            _failures = 0;
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // What the host knew stands. Said at the first, second, fourth, eighth... failure in a row.
            _failures++;
            if (int.IsPow2(_failures))
            {
                Log.NotRead(_logger, _failures, fault.GetType().Name, fault.Message);
            }

            return;
        }

        Apply(read);
        try
        {
            var applied = History?.SettingsAt(_time.GetUtcNow()).Version;
            var refused = _refused.Count == 0 ? null : $"{_refused.Keys.Last()}: {_refused.Values.Last()}";
            await _store.ReportAsync(_host, applied, _newestSeen == 0 ? null : _newestSeen, refused, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A report that did not land changes nothing the host applies; the next read reports again.
            Log.NotReported(_logger, fault.GetType().Name, fault.Message);
        }
    }

    // Takes in what a read found: new versions (each checked), cancels, and the floor below which no version is needed.
    internal void Apply(BotSettingsRead read)
    {
        foreach (var settings in read.Versions)
        {
            _newestSeen = Math.Max(_newestSeen, settings.Version);
            var problems = settings.Problems();
            if (problems.Count > 0)
            {
                _refused[settings.Version] = string.Join("; ", problems);
                Log.Refused(_logger, settings.Version, _refused[settings.Version]);
                continue;
            }

            _known[settings.Version] = settings;
        }

        foreach (var version in read.Cancelled)
        {
            _known.Remove(version);
        }

        foreach (var version in _known.Keys.Where(version => version < read.Floor).ToList())
        {
            _known.Remove(version);
        }

        foreach (var version in _refused.Keys.Where(version => version < read.Floor).ToList())
        {
            _refused.Remove(version);
        }

        if (_known.Count > 0 && (History is not { } history || !history.Versions.Select(v => v.Version).SequenceEqual(_known.Keys)))
        {
            _current = new BotSettingsHistory(_known.Values);
        }
    }

    // The timeline every game holds: whatever the host knows at the instant it is asked.
    private sealed class LiveTimeline(BotSettingsCache cache) : CrowdTimeline
    {
        public override CrowdUses At(DateTimeOffset at) => cache._current.At(at);

        public override CrowdTimeline Fixed() => cache._current.Fixed();

        public override bool IsKnown => cache._current.IsKnown;

        public override CrowdUses Newest => cache._current.Newest;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot settings: none could be read in the first {Seconds} s; the crowd shows no name until a read succeeds. The games run.")]
        public static partial void NotReadAtStart(ILogger logger, double seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot settings: a read failed ({Failures} in a row): {Kind}: {Detail}. What the host knew stands.")]
        public static partial void NotRead(ILogger logger, int failures, string kind, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot settings: the host's report failed: {Kind}: {Detail}.")]
        public static partial void NotReported(ILogger logger, string kind, string detail);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bot settings: version {Version} breaks a rule and is never applied here: {Problems}")]
        public static partial void Refused(ILogger logger, long version, string problems);
    }
}

/// <summary>
/// A game's bot knobs as this host applies them (docs/THIET-KE-QUAN-LY-BOT.md §3.3): from the bot settings in force. Null when the
/// settings are the configuration's (tests, a developer's machine) or not read yet — the game then keeps its own options, as before
/// the settings had a table.
/// </summary>
internal interface IBotKnobs
{
    /// <summary>The knobs of <paramref name="gameId"/> in force now, or null (see the interface).</summary>
    BotGameSettings? Now(short gameId);

    /// <summary>
    /// The knobs of <paramref name="gameId"/> in force when business day <paramref name="day"/> began: what a virtual top's day goes by,
    /// so a change applies from the next day and a day's racers never jump.
    /// </summary>
    BotGameSettings? OnDay(short gameId, DateOnly day, Platform.Core.Time.BusinessCalendar calendar);
}

/// <summary>The bot settings' registration: the store, the host's reader (started before any game), the crowd's live split.</summary>
internal static class BotSettingsHosting
{
    public static IServiceCollection AddBotSettings(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IBotSettingsStore, BotSettingsStore>();
        if (services.All(descriptor => descriptor.ServiceType != typeof(BotSettingsCache)))
        {
            services.AddSingleton<BotSettingsCache>();
            services.AddHostedService(provider => provider.GetRequiredService<BotSettingsCache>());
        }

        services.TryAddSingleton<CrowdTimeline>(provider => provider.GetRequiredService<BotSettingsCache>().Timeline);
        services.TryAddSingleton<IBotKnobs>(provider => provider.GetRequiredService<BotSettingsCache>());
        return services;
    }
}

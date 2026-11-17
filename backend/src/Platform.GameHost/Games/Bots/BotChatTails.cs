using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The bot chat rooms' last lines, kept across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2; owner 2026-11-18, Q1): a game gives each
/// line it keeps an origin (<see cref="NextOrigin"/>), says how to read its room's lines (<see cref="Track"/>), and reads them back
/// when it starts (<see cref="ReadBackAsync"/>) before its bots say their first. Every <see cref="WriteEvery"/>, and once more as the
/// host stops, each room with a line newer than its last write is merged into its row (<see cref="IChatTailStore.MergeAsync"/>): both
/// colours of a switch merge theirs, nobody's is lost.
/// <para>
/// Only with the bot settings in the database (production): a test or a developer's host keeps its chat in memory, as before. A write
/// that fails is said and tried again next time; the chat goes on — its lines are not money.
/// </para>
/// </summary>
internal sealed partial class BotChatTails : BackgroundService
{
    /// <summary>How often the rooms are written.</summary>
    public static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(30);

    /// <summary>A line older than this is not read back: after a long break, an old chat would only confuse.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

    /// <summary>The lines a room keeps.</summary>
    public const int Keep = 50;

    private static readonly TimeSpan LastWriteMost = TimeSpan.FromSeconds(5);

    private readonly IChatTailStore? _store;
    private readonly TimeProvider _time;
    private readonly ILogger<BotChatTails> _logger;
    private readonly string _origin;
    private readonly ConcurrentDictionary<(short GameId, string Room), Room> _rooms = new();
    private long _sequence;

    public BotChatTails(IConfiguration configuration, IServiceProvider services, TimeProvider time, ILogger<BotChatTails> logger)
        : this(IsDatabase(configuration) ? services.GetRequiredService<IChatTailStore>() : null, time, logger, Environment.MachineName)
    {
    }

    internal BotChatTails(IChatTailStore? store, TimeProvider time, ILogger<BotChatTails> logger, string host)
    {
        _store = store;
        _time = time;
        _logger = logger;
        // The host and when its process began: a restarted container numbers its lines anew under another origin.
        _origin = $"{host}:{time.GetUtcNow().ToUnixTimeMilliseconds()}";
    }

    /// <summary>Whether the rooms are kept at all (the bot settings in the database).</summary>
    public bool On => _store is not null;

    /// <summary>A new line's origin: this process's, and its running number.</summary>
    public string NextOrigin() => $"{_origin}:{Interlocked.Increment(ref _sequence)}";

    /// <summary>
    /// Keeps <paramref name="room"/> of <paramref name="gameId"/>: <paramref name="lines"/> reads its current lines, oldest first (any
    /// thread; it must not wait). A room tracked twice keeps the last reader.
    /// </summary>
    public void Track(short gameId, string room, Func<IReadOnlyList<ChatTailLine>> lines)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(lines);
        _rooms[(gameId, room)] = new Room(lines);
    }

    /// <summary>The room's kept lines of the last hour, oldest first; none when the rooms are not kept or the read failed.</summary>
    public async Task<IReadOnlyList<ChatTailLine>> ReadBackAsync(short gameId, string room, CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return [];
        }

        try
        {
            var since = _time.GetUtcNow() - KeepFor;
            var lines = await _store.ReadAsync(gameId, room, cancellationToken).ConfigureAwait(false);
            return [.. lines.Where(line => line.At >= since)];
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.NotReadBack(_logger, gameId, room, fault.GetType().Name, fault.Message);
            return [];
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            while (true)
            {
                await Task.Delay(WriteEvery, _time, stoppingToken).ConfigureAwait(false);
                await WriteAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host ends: StopAsync writes once more.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        if (_store is not null)
        {
            // The newest lines, so the colour taking over finds them. Bounded: a stopping host never waits on its chat.
            using var last = new CancellationTokenSource(LastWriteMost, _time);
            try
            {
                await WriteAsync(last.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Out of time: the last 30 s of lines stay in this colour.
            }
        }
    }

    /// <summary>ONE write of every room with a line newer than its last write. The loop's body; tests take it by hand.</summary>
    internal async Task WriteAsync(CancellationToken cancellationToken)
    {
        foreach (var ((gameId, room), kept) in _rooms)
        {
            IReadOnlyList<ChatTailLine> lines;
            try
            {
                lines = kept.Lines();
            }
            catch (Exception fault)
            {
                Log.NotWritten(_logger, gameId, room, fault.GetType().Name, fault.Message);
                continue;
            }

            if (lines.Count == 0 || lines[^1].Origin == kept.LastWritten)
            {
                continue;
            }

            try
            {
                await _store!.MergeAsync(gameId, room, lines, Keep, cancellationToken).ConfigureAwait(false);
                kept.LastWritten = lines[^1].Origin;
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.NotWritten(_logger, gameId, room, fault.GetType().Name, fault.Message);
            }
        }
    }

    private static bool IsDatabase(IConfiguration configuration) =>
        string.Equals(configuration[BotSettingsCache.SourceKey], BotSettingsCache.DatabaseSource, StringComparison.OrdinalIgnoreCase);

    private sealed class Room(Func<IReadOnlyList<ChatTailLine>> lines)
    {
        public Func<IReadOnlyList<ChatTailLine>> Lines { get; } = lines;

        public string? LastWritten { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot chat {GameId}/{Room}: its kept lines could not be read back: {Kind}: {Detail}. The room starts empty.")]
        public static partial void NotReadBack(ILogger logger, short gameId, string room, string kind, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot chat {GameId}/{Room}: its lines were not written: {Kind}: {Detail}. Tried again next time.")]
        public static partial void NotWritten(ILogger logger, short gameId, string room, string kind, string detail);
    }
}

/// <summary>The rooms' tails: the store and the host's writer, one for every game.</summary>
internal static class BotChatTailsHosting
{
    public static IServiceCollection AddBotChatTails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IChatTailStore, ChatTailStore>();
        if (services.All(descriptor => descriptor.ServiceType != typeof(BotChatTails)))
        {
            services.AddSingleton<BotChatTails>();
            services.AddHostedService(provider => provider.GetRequiredService<BotChatTails>());
        }

        return services;
    }
}

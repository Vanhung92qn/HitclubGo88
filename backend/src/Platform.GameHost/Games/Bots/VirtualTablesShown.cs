using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// What the virtual tables show, told to the admin pages (game.virtual_table_shown, V975). A virtual table lives in this process's
/// memory — its guests bet nothing a store holds — and the admin host has no other way to it: a game says how to read a room
/// (<see cref="Track"/>), and every <see cref="WriteEvery"/> the rooms that changed since are written over in one statement.
/// <para>
/// Only with the bot settings in the database (production), as <see cref="BotChatTails"/>: a test's or a developer's host writes nothing.
/// A write that fails is said and tried again next time; nothing waits on it — these figures are shown, never money.
/// </para>
/// </summary>
internal sealed partial class VirtualTablesShown : BackgroundService
{
    /// <summary>How often the rooms are written: what an admin page reads again in.</summary>
    public static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(2);

    private readonly IVirtualTableStore? _store;
    private readonly TimeProvider _time;
    private readonly ILogger<VirtualTablesShown> _logger;
    private readonly LogThrottle _failures;
    private readonly ConcurrentDictionary<(short GameId, string Room), Room> _rooms = new();

    public VirtualTablesShown(IConfiguration configuration, IServiceProvider services, TimeProvider time, ILogger<VirtualTablesShown> logger)
        : this(IsDatabase(configuration) ? services.GetRequiredService<IVirtualTableStore>() : null, time, logger)
    {
    }

    internal VirtualTablesShown(IVirtualTableStore? store, TimeProvider time, ILogger<VirtualTablesShown> logger)
    {
        _store = store;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Writes <paramref name="room"/> of <paramref name="gameId"/> from now on: <paramref name="read"/> gives what it shows now, null
    /// while it has no round (any thread; it must not wait). A room tracked twice keeps the last reader.
    /// </summary>
    public void Track(short gameId, string room, Func<VirtualTableShown?> read)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(read);
        _rooms[(gameId, room)] = new Room(read);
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
            // The host ends: the colour taking over writes its own.
        }
    }

    /// <summary>ONE write of every room that changed since its last. The loop's body; tests take it by hand.</summary>
    internal async Task WriteAsync(CancellationToken cancellationToken)
    {
        try
        {
            var changed = new List<(Room Room, VirtualRoomShown Now)>();
            foreach (var ((gameId, name), room) in _rooms)
            {
                if (room.Read() is { } shown && !Same(room.Written, shown))
                {
                    changed.Add((room, new VirtualRoomShown(gameId, name, shown)));
                }
            }

            if (changed.Count == 0)
            {
                return;
            }

            await _store!.WriteAsync([.. changed.Select(one => one.Now)], cancellationToken).ConfigureAwait(false);
            foreach (var (room, now) in changed)
            {
                room.Written = now.Shown;
            }
        }
        catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.NotWritten(_logger, fault, heldBack);
            }
        }
    }

    private static bool Same(VirtualTableShown? written, VirtualTableShown now) =>
        written is not null && written.RoundId == now.RoundId && written.People == now.People && written.Gates.SequenceEqual(now.Gates);

    private static bool IsDatabase(IConfiguration configuration) =>
        string.Equals(configuration[BotSettingsCache.SourceKey], BotSettingsCache.DatabaseSource, StringComparison.OrdinalIgnoreCase);

    private sealed class Room(Func<VirtualTableShown?> read)
    {
        public Func<VirtualTableShown?> Read { get; } = read;

        public VirtualTableShown? Written { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "What the virtual tables show was not written for the admin pages; tried again in 2 s; {HeldBack} more since the last line")]
        public static partial void NotWritten(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>The virtual tables' store and writer, one for every game of the host.</summary>
internal static class VirtualTablesShownHosting
{
    public static IServiceCollection AddVirtualTablesShown(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IVirtualTableStore, VirtualTableStore>();
        if (services.All(descriptor => descriptor.ServiceType != typeof(VirtualTablesShown)))
        {
            services.AddSingleton<VirtualTablesShown>();
            services.AddHostedService(provider => provider.GetRequiredService<VirtualTablesShown>());
        }

        return services;
    }
}

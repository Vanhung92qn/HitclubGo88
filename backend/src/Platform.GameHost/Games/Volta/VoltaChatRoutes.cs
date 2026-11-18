using System.Collections.Frozen;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// The Volta chat's socket on the game host (<c>/ws/sport</c>, the get-bid's <c>ws_sport_domain</c>; docs/HOP-DONG-VOLTA.md §10): ONE for
/// both versions, mapped once by the core (<see cref="ILiveRoutes"/>) whichever versions the host serves. A page names its room in its
/// messages; the rooms are those the versions registered (<see cref="VoltaChatRoom"/>) and the core's live chat has.
/// </summary>
internal sealed class VoltaChatRoutes(IEnumerable<VoltaChatRoom> rooms, ILivestreamChat chat) : ILiveRoutes
{
    /// <summary>The get-bid's <c>ws_sport_domain</c> (backend/src/Platform.Api/ClientConfig/ClientConfigEndpoints.cs).</summary>
    public const string Socket = "/ws/sport";

    private readonly FrozenDictionary<string, short> _rooms = rooms
        .Where(room => chat.RoomOf(room.GameId) is not null)
        .ToFrozenDictionary(room => room.Name, room => room.GameId, StringComparer.Ordinal);

    /// <summary>A version's chat on the host: its room under the core's live chat, and the family's socket (added once).</summary>
    public static IServiceCollection Add(IServiceCollection services, VoltaChatRoom room, LivestreamChatRules rules)
    {
        services.AddSingleton(room);
        services.AddSingleton(new LivestreamChatRoom(room.GameId, C5RoomId: null, rules));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILiveRoutes, VoltaChatRoutes>());
        return services;
    }

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Map(Socket, ServeAsync).RequireRateLimiting(LiveRoutes.AddressPolicy);
    }

    /// <summary>One chat socket: its login the first message, within the host's cap and not while it drains.</summary>
    private async Task ServeAsync(
        HttpContext http, IIdentityService identity, DatabaseWork database, SocketCapacity capacity, SocketDrain drain, C5LiveSockets sockets,
        TimeProvider time, ILoggerFactory loggers)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var page = new VoltaChatSocket(socket, _rooms, chat, identity, database, time, loggers.CreateLogger<VoltaChatSocket>());
        using var membership = sockets.Join(page);
        await page.RunAsync(http.RequestAborted);
    }
}

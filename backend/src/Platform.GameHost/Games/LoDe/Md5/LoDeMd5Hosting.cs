using System.Net.WebSockets;
using System.Threading.RateLimiting;
using Games.LoDe;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Siêu Tốc MD5 (2303) in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-LO-DE.md §5–§8): the family's stores, this
/// game's store (<see cref="LoDeMd5Store"/>), its draw driver (a drain participant: it hands its lease over), the narrator its sockets
/// are told from, the REST under <see cref="LoDeMd5Rest.Prefix"/>, the socket at <see cref="LoDeMd5Rest.SocketPath"/>, and its chat on the
/// minigame socket (<see cref="LoDeMd5Chat"/>, §9; its command declared by the dialect: ZoneCommands.ForGenerationB) — a room of the core's
/// live chat, where its virtual table's guests talk while the switch is on (<see cref="LoDeMd5GuestChatter"/>). Registered by the portal's
/// games alone (SocketDialects.AddPortalGames, the portals' table WireDialects.GamesOf): Sunwin's host has no 2303.
/// </summary>
internal static class LoDeMd5Hosting
{
    private const string AddressPolicy = "lode-md5-address";

    public static IServiceCollection AddLoDeMd5(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        // Tài Xỉu registers the one store of the switches; Lô Đề's drivers read the same.
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        // The family's stores, for every game of it: the game is a parameter of every call.
        services.TryAddSingleton<LoDeDrawStore>();
        services.TryAddSingleton<LoDeHistoryStore>();
        return services
            .AddSingleton<LoDeMd5Store>()
            .AddSingleton(LoDeMd5Options.Production)
            .AddSingleton(provider => new LoDeMd5Driver(
                provider.GetRequiredService<LoDeDrawStore>(),
                provider.GetRequiredService<LoDeMd5Store>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<LoDeMd5Options>(),
                // The cryptographic generator (CLAUDE.md rule 15): the sheet and the commitment's key. The admin's set result for a stream's
                // next draw is laid only while public sign-up is closed — the lab gate of every game's set result.
                new CryptoRandomSource(),
                IdentityOptions.RegistrationClosed(configuration),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<LoDeMd5Driver>>()))
            .AddHostedService(provider => provider.GetRequiredService<LoDeMd5Driver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LoDeMd5Driver>())
            .AddSingleton<LoDeMd5Narrator>()
            .AddHostedService(provider => provider.GetRequiredService<LoDeMd5Narrator>())
            // After the driver: the lease is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LoDeMd5Narrator>())
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredService<LoDeMd5Narrator>())
            .AddSingleton(new LivestreamChatRoom(LoDeMd5Chat.Game, C5RoomId: null, LoDeMd5Chat.Rules))
            .AddSingleton<LoDeMd5Chat>()
            .AddCrowdTimeline()
            .AddSingleton(LoDeMd5BotOptions.From(configuration))
            .AddSingleton<LoDeMd5Crowd>()
            .AddHostedService<LoDeMd5GuestChatter>()
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapLoDeMd5(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapLoDeMd5Rest();
        app.Map(LoDeMd5Rest.SocketPath, ServeSocketAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// One socket: a WebSocket upgrade within the host's cap and not while it drains, its player the URL's <c>token</c> (§6.1) — read
    /// BEFORE the upgrade: one that names no live login is a 401 (the client's socket closes, §6.1 "sai ⇒ đóng socket"). While it is open its
    /// login has the page open: its minigame zones listen to the game's chat (<see cref="LoDeMd5Chat.Open"/>).
    /// </summary>
    private static async Task ServeSocketAsync(
        HttpContext http,
        IIdentityService identity,
        DatabaseWork database,
        SocketCapacity capacity,
        SocketDrain drain,
        LoDeMd5Narrator narrator,
        LoDeMd5Chat chat,
        LoDeMd5Options options,
        TimeProvider time,
        ILoggerFactory loggers)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var place = capacity.TryTake();
        if (place is null || drain.IsDraining || narrator.IsDraining)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var token = http.Request.Query["token"].ToString();
        Session? player;
        try
        {
            player = token.Length == 0 ? null : await database.BoundedAsync(ct => identity.AuthenticateSocketAsync(token, ct), http.RequestAborted);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex))
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        if (player is null)
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = RealtimeEndpoints.KeepAlive, KeepAliveTimeout = RealtimeEndpoints.KeepAlive });
        var page = new LoDeMd5Socket(socket, player, narrator, options, time, loggers.CreateLogger<LoDeMd5Socket>());
        using var membership = narrator.Join(page);
        using var listening = chat.Open(player.LoginId);
        await page.RunAsync(http.RequestAborted);
    }
}

/// <summary>
/// Siêu Tốc MD5's endpoints, on a host whose portal serves the game (<see cref="PortalGames"/>): its services are the portal's games'
/// (SocketDialects.AddPortalGames), its REST and socket mapped here, after the realtime frame's map.
/// </summary>
internal sealed class LoDeMd5Module : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
    }

    public void MapEndpoints(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Services.GetRequiredService<PortalGames>().Serves(LoDeMd5Options.GameId))
        {
            app.MapLoDeMd5();
        }
    }
}

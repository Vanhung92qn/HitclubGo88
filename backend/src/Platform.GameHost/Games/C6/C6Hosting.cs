using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// The C6 framework in the game host (docs/cong/go88/HOP-DONG-AZTEC.md §3): the one socket at
/// <see cref="C6Wire.SocketPath"/> every C6 bundle opens, its registry and drain, and the bus that pushes the wallet on it.
/// Each game registers itself as an <see cref="IC6Game"/> BEFORE <see cref="AddC6"/>. Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the sockets' cap and the drain.
/// </summary>
internal static partial class C6Hosting
{
    private const string AddressPolicy = "c6-address";

    public static IServiceCollection AddC6(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IC6Game)))
        {
            throw new InvalidOperationException("No C6 game is registered before the C6 socket.");
        }

        return services
            .AddSingleton<C6Sockets>()
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<C6Sockets>())
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredService<C6Sockets>())
            .AddHostedService<C6Bus>()
            .AddC6Rest()
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapC6(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Map(C6Wire.SocketPath, ServeAsync).RequireRateLimiting(AddressPolicy);
        return app.MapC6Rest();
    }

    /// <summary>
    /// One C6 socket. 🔴 Unlike every other socket of the host, the token does NOT come in the opening request: the
    /// Centrifuge protocol carries it in the first <c>connect</c> command, after the upgrade (SS:36-43). So the upgrade is
    /// taken first and the login is read when that command arrives; a socket that never sends one, or sends a token that
    /// names no live login, is closed (<see cref="C6Socket.ConnectWithin"/>). The host's cap and its drain hold as for every
    /// socket.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        IC6Dialect dialect,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        C6Sockets sockets,
        ILedgerAccounts ledger,
        TimeProvider time,
        ILoggerFactory loggers)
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
        using var session = new C6Socket(socket, time, loggers.CreateLogger<C6Socket>());
        using var membership = sockets.Join(session);
        await session.RunAsync(
            async (token, cancellationToken) =>
            {
                var player = await gate.RunAsync(t => dialect.AuthenticateAsync(token, t), cancellationToken).ConfigureAwait(false);
                if (player is null)
                {
                    return null;
                }

                var balances = await gate.RunAsync(t => ledger.ReadPlayerBalancesAsync([player.PlayerId], t), cancellationToken)
                    .ConfigureAwait(false);
                var wallet = balances.Count == 1
                    ? balances[0]
                    : throw new InvalidOperationException($"Player {player.PlayerId} has no ledger accounts.");

                // The same atlas frame the Ktek bundles are given: the C6 avatar service looks the name up in an atlas of
                // "Avatar0".."Avatar59" and falls back to "Avatar0" for anything else (T836/C6_BrandAvatarService.ts:20-34).
                return new C6Connected(
                    player,
                    AvatarNames.Of(AvatarNames.IdFor(player.PlayerId, player.AvatarId)),
                    wallet.Gold);
            },
            http.RequestAborted);
    }
}

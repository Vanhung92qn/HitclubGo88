using Games.BanCa;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Protocol.BanCa;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá in the game host (docs/THIET-KE-BAN-CA.md §4): the one path <c>/ws/banca</c> the fish bundle opens for its lobby
/// (<c>IPMaster88</c>) and its desks (1006's <c>url</c>), told apart by the subprotocol it offers — a lobby's token, read as the
/// portal's dialect reads it (<see cref="IBanCaDialect"/>), a desk's ticket. A literal path: routing prefers it to the realtime
/// gateway's <c>/ws/{endpoint}</c>. Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the
/// database door, the sockets' cap and the drain.
/// </summary>
internal static partial class BanCaHosting
{
    private const string AddressPolicy = "banca-address";

    public static IServiceCollection AddBanCa(this IServiceCollection services, IConfiguration configuration)
    {
        var realtime = RealtimeOptions.FromConfiguration(configuration);
        services.TryAddSingleton<BanCaSessionStore>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.AddCrowdTimeline();
        return services
            // The version the portal's fish bundle plays, its dialect's (SocketDialects): its lobbies, jackpots, crowd and history.
            .AddSingleton(provider => new BanCaVersion(provider.GetRequiredService<IBanCaDialect>().GameId))
            .AddSingleton(BanCaOptions.FromConfiguration(configuration))
            .AddSingleton<BanCaDesks>()
            .AddHostedService(provider => provider.GetRequiredService<BanCaDesks>())
            // The desks drain BEFORE the sockets: every seat writes what waits, then the sockets go (1012, no 3000).
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<BanCaDesks>())
            .AddSingleton<BanCaSockets>()
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<BanCaSockets>())
            // The login sweep checks its sockets' logins too (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5).
            .AddSingleton<ISweptSocketBook>(provider => provider.GetRequiredService<BanCaSockets>())
            .AddSingleton<IGameBanBook>(provider => provider.GetRequiredService<BanCaSockets>())
            .AddHostedService<BanCaBus>()
            .AddHostedService<BanCaSweeper>()
            .AddHostedService<BanCaJackpotSeeder>()
            .AddSingleton<BanCaJackpots>()
            .AddHostedService<BanCaJackpotPump>()
            .AddSingleton(BanCaBotOptions.FromConfiguration(configuration))
            .AddSingleton<BanCaCrowd>()
            .AddHostedService<BanCaCrowdRoster>()
            .AddSingleton<BanCaVirtualHistory>()
            .AddSingleton(provider => new BanCaServices(
                provider.GetRequiredService<BanCaSessionStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BanCaOptions>(),
                provider.GetRequiredService<TimeProvider>())
            {
                Draws = provider.GetRequiredService<IRandomSource>(),
                JackpotOf = (game, room) => provider.GetRequiredService<BanCaJackpots>().AmountOf(game, room),
                GodJackpotOf = (game, pot) => provider.GetRequiredService<BanCaJackpots>().GodAmountOf(game, pot),
                Banned = (player, game) => provider.GetService<PlayerRestrictions>()?.Refusal(player, game),
                LeversOn = () => IdentityOptions.RegistrationClosed(configuration),
                Crowd = provider.GetRequiredService<BanCaCrowd>(),
                Wire = provider.GetRequiredService<IBanCaDialect>().Wire,
            })
            .AddRateLimiter(limiter => limiter.AddPolicy(
                AddressPolicy,
                http => RateLimitPartition.GetTokenBucketLimiter(ClientAddress.PartitionOf(http), _ => RealtimeEndpoints.OpeningsBucket(realtime))));
    }

    /// <summary>After <see cref="RealtimeEndpoints.MapRealtimeEndpoints"/>, which adds the rate limiter and the WebSockets.</summary>
    public static WebApplication MapBanCa(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Map(BanCaWire.Path, ServeAsync).RequireRateLimiting(AddressPolicy);

        // The jackpot history at the version's path (docs/HOP-DONG-BAN-CA.md §13, HĐ-B §7): no Authorization from the client; one bucket
        // per address, as the sockets'.
        app.MapGet(app.Services.GetRequiredService<IBanCaDialect>().Wire.JackpotHistoryPath, BanCaRest.JackpotsAsync).RequireRateLimiting(AddressPolicy);
        return app;
    }

    /// <summary>
    /// One socket. The credential is checked through the host's database door BEFORE the upgrade, and the socket is accepted
    /// with the very subprotocol it offered — a browser drops a WebSocket whose answer does not name it (docs §2.3). A
    /// credential that does not authenticate is accepted all the same and told 3000 <c>{code:2}</c>: refused at the upgrade,
    /// the client would retry five times. A database that cannot answer: accepted and closed (1013), the client reconnects.
    /// </summary>
    private static async Task ServeAsync(
        HttpContext http,
        IIdentityService identity,
        IBanCaDialect dialect,
        DatabaseGate gate,
        SocketCapacity capacity,
        SocketDrain drain,
        BanCaSockets sockets,
        BanCaServices services,
        BanCaDesks desks,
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

        var offered = http.WebSockets.WebSocketRequestedProtocols is [var only] ? only : null;
        var credential = BanCaCredential.Read(offered);
        Admission admission;
        using (var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time))
        using (var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token))
        {
            try
            {
                admission = await AdmitAsync(credential, dialect, identity, gate, services.Store, bounded.Token);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                Log.AdmissionFailed(loggers.CreateLogger(typeof(BanCaHosting).FullName!), ex);
                admission = Admission.TryAgain;
            }
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
        {
            SubProtocol = offered,
            KeepAliveInterval = RealtimeEndpoints.KeepAlive,
            KeepAliveTimeout = RealtimeEndpoints.KeepAlive,
        });
        var connection = new BanCaConnection(socket, time, loggers.CreateLogger<BanCaConnection>());
        switch (admission)
        {
            case { Player: { } player }:
            {
                var deskUrl = $"wss://{http.Request.Host.ToUriComponent()}{BanCaWire.Path}";
                var lobby = new BanCaLobby(connection, player, dialect, deskUrl, services, loggers.CreateLogger<BanCaLobby>());
                using var membership = sockets.Join(lobby);
                await connection.RunAsync(lobby, http.RequestAborted);
                break;
            }

            case { Desk: { } banned } when services.Banned(banned.PlayerId, banned.GameId) is not null:
                // A desk's ticket of a session its player was banned during (gate G6): kicked as in maintenance — the client stops for good;
                // the session closes as a seat left (its escrow back to the wallet).
                await connection.RunAsync(new BanCaRefusal(connection, BanCaWire.KickCodes.Maintenance, Closing.LoginEnded), http.RequestAborted);
                break;

            case { Desk: { } session }:
            {
                var desk = new BanCaDeskSocket(connection, session, desks, dialect.Wire, services, loggers.CreateLogger<BanCaDeskSocket>());
                using var membership = sockets.Join(desk);
                await connection.RunAsync(desk, http.RequestAborted);
                break;
            }

            case { Transient: true }:
                await connection.RunAsync(new BanCaClose(connection, Closing.TryAgainLater), http.RequestAborted);
                break;

            default:
                await connection.RunAsync(new BanCaRefusal(connection, BanCaWire.KickCodes.Unauthenticated, Closing.NoLogin), http.RequestAborted);
                break;
        }
    }

    /// <summary>
    /// A lobby's token as the portal's dialect reads it (unknown, expired, or its login ended: refused); a desk's ticket through its
    /// session — open, and its login still live.
    /// </summary>
    private static async Task<Admission> AdmitAsync(
        BanCaCredential credential, IBanCaDialect dialect, IIdentityService identity, DatabaseGate gate, BanCaSessionStore store, CancellationToken cancellationToken)
    {
        switch (credential.Kind)
        {
            case BanCaCredentialKind.Lobby:
                var player = await gate.RunAsync(ct => dialect.AdmitLobbyAsync(credential.Value, ct), cancellationToken);
                return player is null ? Admission.Refused : new Admission(player, null, false);

            case BanCaCredentialKind.Desk:
                var session = await gate.RunAsync(ct => store.FindByTicketAsync(BanCaCredential.HashOf(credential.Value), ct), cancellationToken);
                if (session is not { Open: true })
                {
                    return Admission.Refused;
                }

                var logins = await gate.RunAsync(ct => identity.CheckLoginsAsync([session.LoginId], ct), cancellationToken);
                return logins.TryGetValue(session.LoginId, out var end) && end == LoginEnd.None ? new Admission(null, session, false) : Admission.Refused;

            default:
                return Admission.Refused;
        }
    }

    /// <summary>Who the socket is: a lobby's player, a desk's session, neither (refused), or not known now (the database).</summary>
    private sealed record Admission(Session? Player, BanCaSessionRow? Desk, bool Transient)
    {
        public static readonly Admission Refused = new(null, null, false);

        public static readonly Admission TryAgain = new(null, null, true);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bắn Cá socket's credential could not be checked: accepted and closed with 1013, the client reconnects")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception);
    }
}

/// <summary>A socket closed at once without a word (1013 after a database that could not answer): the client reconnects in 2 s.</summary>
internal sealed class BanCaClose(BanCaConnection connection, Closing closing) : IBanCaProtocol
{
    public Closing? OnRequest(BanCaRequest request) => null;

    public Task RunAsync(CancellationToken stop)
    {
        _ = connection.CloseAsync(closing);
        return Task.CompletedTask;
    }

    public void Released()
    {
    }
}

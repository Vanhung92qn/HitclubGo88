using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Volta;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live;

public static class LiveServiceCollectionExtensions
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    /// <summary>
    /// Registers the live feeds of the nine live games (docs/THIET-KE-LIVE.md §4.2): the C5 provider (the seven StreamingTP
    /// tables of <see cref="C5GameOptions.All"/> — agent tokens minted from the seed's access token) and, only with
    /// <c>Live:Sunwin:Enabled</c>, the Sunwin provider (Tài Xỉu 305, Xóc Đĩa 306 — the seed's auth frame and socket URLs; §4.7:
    /// one process only holds those sockets), each run in isolation by the <see cref="LiveIngestionEngine"/> and writing the
    /// round mirror <c>game.live_round</c>. ONE process runs it: the worker. Reads the <c>Live</c> section NOW — a host with it
    /// off registers nothing; with it on and no <c>Live:SeedDirectory</c> it dies at startup. Requires <c>AddPlatformDatabase</c>
    /// and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveIngestion(this IServiceCollection services, IConfiguration configuration)
    {
        var options = BindOptions(services, configuration);
        if (!options.Enabled)
        {
            return services;
        }

        AddLiveSeed(services);
        services.TryAddSingleton<ILiveRoundStore, LiveRoundStore>();
        services.TryAddSingleton<C5AuthClient>();
        services.TryAddSingleton<C5FeedClient>();
        AddC5Http(services);

        // Each provider owns its games end to end and runs in its own supervised task: one feed that dies or hangs never
        // stops another (LiveIngestionEngine).
        if (options.Sunwin.Enabled)
        {
            // Only where Live:Sunwin:Enabled: another process opening the seed's Sunwin sockets mutes this one's (§4.7).
            services.TryAddSingleton<SunwinFeedClient>();
            services.AddSingleton<ILiveStreamProvider>(sp => new SunwinLiveProvider(
                sp.GetRequiredService<SunwinFeedClient>(), sp.GetRequiredService<LiveSeedFile>(), options.Sunwin.FeedGames));
        }

        services.AddSingleton<ILiveStreamProvider>(sp => new C5LiveProvider(
            C5GameOptions.All, sp.GetRequiredService<C5AuthClient>(), sp.GetRequiredService<C5FeedClient>(),
            sp.GetRequiredService<LiveSeedFile>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<C5LiveProvider>>()));
        AddVolta(services, options.Volta);
        services.TryAddSingleton<LiveIngestionEngine>();
        services.AddHostedService<LiveIngestionService>();
        return services;
    }

    /// <summary>
    /// Registers the video-ticket broker (docs/THIET-KE-LIVE.md §6.3, C3a.2): the <see cref="LiveTokenVault"/>, the
    /// <see cref="SunwinAuthClient"/> and the <see cref="C5VideoClient"/> over their named HttpClients (through the proxy), and the
    /// <see cref="LiveTokenBroker"/>. ONE process runs it: the worker. Registers nothing unless <c>Live:Enabled</c> and
    /// <c>Live:Video:Enabled</c>; it takes the seed's access token. Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveTokenBroker(this IServiceCollection services, IConfiguration configuration)
    {
        var options = BindOptions(services, configuration);
        if (!options.Enabled || !options.Video.Enabled)
        {
            return services;
        }

        AddLiveSeed(services);
        services.AddHttpClient(SunwinAuthClient.ClientName, client =>
        {
            client.BaseAddress = new Uri(options.Sunwin.AuthApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            // Origin/Referer are stamped per request by SunwinAuthClient from the resolver (the web domain rotates, §6).
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
        }).ConfigurePrimaryHttpMessageHandler(ProxiedHandler);

        AddC5Http(services);
        services.TryAddSingleton<LiveTokenVault>();
        services.TryAddSingleton<SunwinAuthClient>();
        services.TryAddSingleton<C5VideoClient>();
        services.AddHostedService<LiveTokenBroker>();
        return services;
    }

    /// <summary>
    /// The C5 traffic's named HttpClient (the agent-token mint, the feeds' API, the video mint), through the proxy. Once only: the
    /// feeds and the broker both need it, and a second registration would add its default headers a second time (a doubled
    /// User-Agent on every C5 call).
    /// </summary>
    private static void AddC5Http(IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(C5HttpRegistered)))
        {
            return;
        }

        services.AddSingleton<C5HttpRegistered>();
        services.AddHttpClient(C5AuthClient.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        }).ConfigurePrimaryHttpMessageHandler(ProxiedHandler);
    }

    /// <summary>The mark that the C5 HttpClient is registered (<see cref="AddC5Http"/>).</summary>
    private sealed class C5HttpRegistered;

    /// <summary>
    /// The Volta lane's feeds (docs/THIET-KE-VOLTA.md §B.5.4), each under its own switch: Volta 313 and Volta S 325 as isolated providers,
    /// minting their Volta token from the seed's access token and writing the round mirror and the pages' display tables
    /// (<see cref="IVoltaMatchSink"/>). Through the proxy, like every upstream call of the lane.
    /// </summary>
    private static void AddVolta(IServiceCollection services, LiveOptions.VoltaOptions volta)
    {
        if (!volta.Any)
        {
            return;
        }

        services.TryAddSingleton<IVoltaMatchSink, VoltaMatchStore>();
        services.TryAddSingleton<VoltaFeedClient>();
        services.AddHttpClient(VoltaFeedClient.DefaultClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        }).ConfigurePrimaryHttpMessageHandler(ProxiedHandler);
        if (volta.Classic.Enabled)
        {
            services.TryAddSingleton<VoltaLiveState>();
            services.TryAddSingleton<VoltaFeedWebSocket>();
            services.AddSingleton<ILiveStreamProvider>(sp => new VoltaLiveProvider(
                VoltaLiveOptions.Default, sp.GetRequiredService<VoltaFeedClient>(), sp.GetRequiredService<VoltaFeedWebSocket>(),
                sp.GetRequiredService<IAccessTokenSource>(), sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<VoltaLiveProvider>>()));
        }

        if (volta.Balance.Enabled)
        {
            services.TryAddSingleton<VoltaBalanceLiveState>();
            services.TryAddSingleton<VoltaBalanceFeedClient>();
            services.TryAddSingleton<VoltaBalanceFeedWebSocket>();
            services.AddSingleton<ILiveStreamProvider>(sp => new VoltaBalanceLiveProvider(
                VoltaBalanceLiveOptions.Default, sp.GetRequiredService<VoltaFeedClient>(), sp.GetRequiredService<VoltaBalanceFeedClient>(),
                sp.GetRequiredService<VoltaBalanceFeedWebSocket>(), sp.GetRequiredService<IAccessTokenSource>(),
                sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<VoltaBalanceLiveProvider>>()));
        }
    }

    /// <summary>
    /// Registers only the <see cref="LiveTokenVault"/> for a process that READS the tickets the broker keeps (the game host
    /// serving the client's video-token request). Requires <c>AddPlatformDatabase</c>.
    /// </summary>
    public static IServiceCollection AddLiveTokenVault(this IServiceCollection services)
    {
        services.TryAddSingleton<LiveTokenVault>();
        return services;
    }

    /// <summary>
    /// Registers the hourly <see cref="LiveAgentTicketSweep"/> of the C5 pages' expired agent tickets. ONE process runs it: the worker,
    /// whatever <c>Live:Enabled</c> is (the Api issues tickets either way). Requires <c>AddPlatformDatabase</c> and a
    /// <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveAgentTicketSweep(this IServiceCollection services)
    {
        services.TryAddSingleton<LiveAgentTickets>();
        services.AddHostedService<LiveAgentTicketSweep>();
        return services;
    }

    /// <summary>
    /// Registers the hourly <see cref="Chat.LivestreamChatSweep"/> of the live rooms' lines past their seven days (V386). ONE process runs
    /// it: the worker. Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLivestreamChatSweep(this IServiceCollection services)
    {
        services.TryAddSingleton<Chat.LivestreamChatStore>();
        services.AddHostedService<Chat.LivestreamChatSweep>();
        return services;
    }

    /// <summary>
    /// Registers the <see cref="Money.LiveSunwinPopRecorder"/> (live-core-7): every Sunwin jackpot pop of 305 and 306 the mirror holds,
    /// recorded once for the clients' jackpot history. ONE process runs it: the worker. Registers nothing when <c>Live:Mode</c> is Off (nothing
    /// fills the mirror then). Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveSunwinPopRecorder(this IServiceCollection services, IConfiguration configuration)
    {
        // The mirror is filled by the feeds (Upstream) or by a relay (Relay, the lead's Q-R6): a receiving server records its pops too.
        if (BindOptions(services, configuration).EffectiveMode == LiveMode.Off)
        {
            return services;
        }

        services.TryAddSingleton<Money.ILiveRulesCatalog, Money.LiveRulesCatalog>();
        services.AddHostedService<Money.LiveSunwinPopRecorder>();
        return services;
    }

    /// <summary>
    /// Registers a relay's receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): the <see cref="Relay.LiveRelayClient"/> loop over its
    /// named HttpClient (no proxy: it calls our own source, not an operator), the <see cref="Relay.LiveRelayApplier"/> and the stores it writes
    /// through. ONE process runs it: the worker. Registers nothing unless <c>Live:Mode</c> is Relay — whose validation (LiveOptions.Validate)
    /// refuses the feeds, the broker and a seed beside it, at startup. Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveRelayClient(this IServiceCollection services, IConfiguration configuration)
    {
        if (BindOptions(services, configuration).EffectiveMode != LiveMode.Relay)
        {
            return services;
        }

        services.TryAddSingleton<LiveRoundStore>();
        services.TryAddSingleton<LiveTokenVault>();
        services.TryAddSingleton<VoltaMatchStore>();
        services.TryAddSingleton<Relay.LiveRelayApplier>();
        services.AddHttpClient(Relay.LiveRelayClient.ClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            // A line a call would be a line a second; the key rides a header no handler logs anyway.
            .RemoveAllLoggers();
        services.AddHostedService<Relay.LiveRelayClient>();
        return services;
    }

    /// <summary>
    /// The relogin's seed, read from <c>Live:SeedDirectory</c> and re-read every 8 s (<see cref="LiveSeedFile"/>), as the Sunwin
    /// feeds' seed source and the C5 feeds' and the broker's access-token source. Idempotent.
    /// </summary>
    private static void AddLiveSeed(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new LiveSeedFile(
            sp.GetRequiredService<IOptions<LiveOptions>>().Value.SeedDirectory, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LiveSeedFile>>()));
        services.TryAddSingleton<IFeedSeedSource>(sp => sp.GetRequiredService<LiveSeedFile>());
        services.TryAddSingleton<IAccessTokenSource>(sp => sp.GetRequiredService<LiveSeedFile>());
        services.AddHostedService<LiveSeedReloader>();
    }

    private static System.Net.Http.SocketsHttpHandler ProxiedHandler(IServiceProvider sp)
    {
        var proxy = sp.GetRequiredService<SunwinProxy>();
        return new System.Net.Http.SocketsHttpHandler { Proxy = proxy.Proxy, UseProxy = proxy.Proxy is not null };
    }

    /// <summary>
    /// Binds and validates the <c>Live</c> options once (idempotent across the lane's several registrations). A host with
    /// <c>Live:Enabled</c> and an incomplete section dies here, at startup.
    /// </summary>
    private static LiveOptions BindOptions(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(LiveOptions.SectionName).Get<LiveOptions>() ?? new LiveOptions();
        options.Validate();
        services.TryAddSingleton(Options.Create(options));
        if (options.Enabled)
        {
            services.TryAddSingleton(SunwinProxy.From(options.ProxyUrl));
            services.AddLiveConfigResolver(new LiveConfigSource(options.Sunwin.ConfigUrl, options.Sunwin.Brand, options.Sunwin.ConfigRefreshInterval));
        }

        return options;
    }

    /// <summary>
    /// Registers the <see cref="LiveConfigResolver"/>, its own direct (un-proxied) HttpClient and the background refresher
    /// that keeps the current web domain fresh (docs/NHIEM-VU-GAME-LIVESTREAM.md §6). Idempotent across the lane's several
    /// registrations: a second call is a no-op, so only one refresher runs. The config fetch does NOT go through the proxy —
    /// it must stay reachable (GitHub) exactly when the Sunwin domain is blocked. The monitor tool calls it directly too.
    /// </summary>
    public static IServiceCollection AddLiveConfigResolver(this IServiceCollection services, LiveConfigSource source)
    {
        if (services.Any(d => d.ServiceType == typeof(LiveConfigResolver)))
        {
            return services;
        }

        services.AddSingleton<LiveConfigResolver>();
        services.AddSingleton(source);
        services.AddHttpClient(LiveConfigResolver.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        });
        services.AddHostedService<LiveConfigRefresher>();
        return services;
    }
}

/// <summary>Runs the isolated live ingestion engine in the worker — every provider (Sunwin, C5) independently.</summary>
public sealed class LiveIngestionService(LiveIngestionEngine engine) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => engine.RunAsync(stoppingToken);
}

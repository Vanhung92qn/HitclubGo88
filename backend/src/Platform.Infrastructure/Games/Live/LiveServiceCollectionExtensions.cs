using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Platform.Infrastructure.Games.Live;

public static class LiveServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Live lane's token broker and the pieces it needs (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2): the
    /// <see cref="LiveTokenVault"/>, the <see cref="SunwinAuthClient"/> over a named HttpClient, and the
    /// <see cref="LiveTokenBroker"/> background service. ONE process runs it: the worker. Reads the <c>Live</c> section NOW —
    /// a host with <c>Live:Enabled</c> but no seed dies at startup; a host with it off keeps nothing. Requires
    /// <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveTokenBroker(this IServiceCollection services, IConfiguration configuration)
    {
        var options = BindOptions(services, configuration);

        services.AddHttpClient(SunwinAuthClient.ClientName, client =>
        {
            client.BaseAddress = new Uri(options.Sunwin.AuthApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            // Origin/Referer are stamped per request by SunwinAuthClient from the resolver (the web domain rotates, §6).
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
        }).ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var p = sp.GetRequiredService<SunwinProxy>();
            return new System.Net.Http.SocketsHttpHandler { Proxy = p.Proxy, UseProxy = p.Proxy is not null };
        });

        services.TryAddSingleton<LiveTokenVault>();
        services.AddSingleton<SunwinAuthClient>();
        services.AddHostedService<LiveTokenBroker>();
        return services;
    }

    /// <summary>
    /// Registers the Sunwin live feed (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3): the <see cref="LiveRoundStore"/>, the
    /// <see cref="SunwinFeedClient"/>, and the <see cref="SunwinFeed"/> background service that keeps the round mirror
    /// current for Tài Xỉu (305) and Xóc Đĩa (306). ONE process runs it: the worker. OFF unless <c>Live:Enabled</c>; a game
    /// with no auth frame seeded is skipped. Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddSunwinFeed(this IServiceCollection services, IConfiguration configuration)
    {
        BindOptions(services, configuration);
        services.TryAddSingleton<ILiveRoundStore, LiveRoundStore>();
        services.TryAddSingleton<SunwinFeedClient>();
        services.AddHostedService<SunwinFeed>();
        return services;
    }

    /// <summary>
    /// Registers only the <see cref="LiveTokenVault"/> for a process that READS the tokens the broker keeps (the game host
    /// serving the client's video-token request, the feed sending the WS auth). Requires <c>AddPlatformDatabase</c>.
    /// </summary>
    public static IServiceCollection AddLiveTokenVault(this IServiceCollection services)
    {
        services.TryAddSingleton<LiveTokenVault>();
        return services;
    }

    /// <summary>
    /// Binds and validates the <c>Live</c> options once (idempotent across the lane's several registrations). A host with
    /// <c>Live:Enabled</c> and a missing seed dies here, at startup.
    /// </summary>
    private static LiveOptions BindOptions(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(LiveOptions.SectionName).Get<LiveOptions>() ?? new LiveOptions();
        options.Validate();
        services.TryAddSingleton(Options.Create(options));
        services.TryAddSingleton(SunwinProxy.From(options.ProxyUrl));
        services.AddLiveConfigResolver(new LiveConfigSource(options.Sunwin.ConfigUrl, options.Sunwin.Brand, options.Sunwin.ConfigRefreshInterval));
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
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        });
        services.AddHostedService<LiveConfigRefresher>();
        return services;
    }
}

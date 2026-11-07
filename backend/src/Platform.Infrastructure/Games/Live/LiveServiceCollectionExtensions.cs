using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(LiveOptions.SectionName).Get<LiveOptions>() ?? new LiveOptions();
        options.Validate();
        services.AddSingleton(Options.Create(options));

        services.AddHttpClient(SunwinAuthClient.ClientName, client =>
        {
            client.BaseAddress = new Uri(options.Sunwin.AuthApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", options.Sunwin.WebOrigin);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", options.Sunwin.WebOrigin + "/");
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Locale", "vi");
        });

        services.AddSingleton<LiveTokenVault>();
        services.AddSingleton<SunwinAuthClient>();
        services.AddHostedService<LiveTokenBroker>();
        return services;
    }

    /// <summary>
    /// Registers only the <see cref="LiveTokenVault"/> for a process that READS the tokens the broker keeps (the game host
    /// serving the client's video-token request, the feed sending the WS auth). Requires <c>AddPlatformDatabase</c>.
    /// </summary>
    public static IServiceCollection AddLiveTokenVault(this IServiceCollection services)
    {
        services.AddSingleton<LiveTokenVault>();
        return services;
    }
}

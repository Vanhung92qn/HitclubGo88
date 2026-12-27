using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live;

public static class LiveServiceCollectionExtensions
{
    /// <summary>
    /// Registers only the <see cref="LiveTokenVault"/> for a process that READS the tickets the relay keeps (the game host
    /// serving the client's video-token request). Requires <c>AddPlatformDatabase</c>.
    /// </summary>
    public static IServiceCollection AddLiveTokenVault(this IServiceCollection services)
    {
        services.TryAddSingleton<LiveTokenVault>();
        return services;
    }

    /// <summary>
    /// Registers the hourly <see cref="LiveAgentTicketSweep"/> of the C5 pages' expired agent tickets. ONE process runs it: the worker,
    /// whatever <c>Live:Mode</c> is (the Api and the game hosts issue tickets either way). Requires <c>AddPlatformDatabase</c> and a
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
    /// Registers the <see cref="Money.LiveSunwinPopRecorder"/> (live-core-7): every upstream jackpot pop of the live games with a jackpot
    /// (<see cref="Money.LiveJackpotStore.Games"/>) the relayed mirror holds, recorded once for the clients' jackpot history. ONE process runs
    /// it: the worker. Registers nothing unless <c>Live:Mode</c> is Relay (nothing fills the mirror otherwise). Requires
    /// <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveSunwinPopRecorder(this IServiceCollection services, IConfiguration configuration)
    {
        if (BindOptions(services, configuration).EffectiveMode != LiveMode.Relay)
        {
            return services;
        }

        services.TryAddSingleton<Money.ILiveRulesCatalog, Money.LiveRulesCatalog>();
        services.AddHostedService<Money.LiveSunwinPopRecorder>();
        return services;
    }

    /// <summary>
    /// Registers a relay's receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): the <see cref="Relay.LiveRelayClient"/> loop over its
    /// named HttpClient, the <see cref="Relay.LiveRelayApplier"/> and the stores it writes through. ONE process runs it: the worker.
    /// Registers nothing unless <c>Live:Mode</c> is Relay; a relay's settings under another mode stop the worker at startup
    /// (<see cref="LiveOptions.Validate"/>). Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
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
    /// Registers the <see cref="Board.LiveBoardClient"/>: the rounds of 2305 and 2306 from the livestream page's board. ONE process runs it: the
    /// worker. Registers nothing while <c>Live:Board:Url</c> is empty; one that is no origin stops the worker at startup
    /// (<see cref="LiveOptions.Validate"/>). Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLiveBoardClient(this IServiceCollection services, IConfiguration configuration)
    {
        if (!BindOptions(services, configuration).Board.IsSet)
        {
            return services;
        }

        services.TryAddSingleton<LiveRoundStore>();
        services.TryAddSingleton<ILiveRoundStore>(provider => provider.GetRequiredService<LiveRoundStore>());
        services.TryAddSingleton<Money.ILiveRulesCatalog, Money.LiveRulesCatalog>();
        services.TryAddSingleton<Money.LiveSourceJackpotStore>();
        services.AddHttpClient(Board.LiveBoardClient.ClientName, client =>
            {
                client.Timeout = Board.LiveBoardClient.Patience;
                client.MaxResponseContentBufferSize = Board.LiveBoardClient.MostBytes;
            })
            // A line a call would be a line a second.
            .RemoveAllLoggers();
        services.AddHostedService<Board.LiveBoardClient>();
        return services;
    }

    /// <summary>
    /// The <c>Live</c> options, bound, validated and registered: an incomplete or contradictory section stops the host here, at startup.
    /// </summary>
    private static LiveOptions BindOptions(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.GetSection(LiveOptions.SectionName).Get<LiveOptions>() ?? new LiveOptions();
        options.Validate();
        services.TryAddSingleton(Options.Create(options));
        return options;
    }
}

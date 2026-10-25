using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Infrastructure.Outbox;

public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbox relay as a hosted service (settings from the <c>Outbox</c> section) and the backlog
    /// monitor. Handlers are registered one by one with <see cref="AddOutboxHandler{THandler}"/>.
    /// Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddOutboxRelay(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<OutboxRelayOptions>().Bind(configuration.GetSection(OutboxRelayOptions.SectionName));
        services.TryAddSingleton<OutboxMonitor>();
        services.AddSingleton<OutboxRelay>();
        services.AddHostedService(provider => provider.GetRequiredService<OutboxRelay>());
        return services;
    }

    /// <summary>
    /// Registers the worker's pruning of delivered outbox messages (settings from the <c>OutboxPrune</c> section): a hosted
    /// timer, and the <see cref="OutboxPruner"/> its one-shot command uses too. Requires <c>AddPlatformDatabase</c> and a
    /// <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddOutboxPruning(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<OutboxPruneOptions>().Bind(configuration.GetSection(OutboxPruneOptions.SectionName));
        services.TryAddSingleton<OutboxPruner>();
        services.AddHostedService<OutboxPruneService>();
        return services;
    }

    /// <summary>Registers the handler of ONE topic. Two handlers for the same topic stop the relay at startup.</summary>
    public static IServiceCollection AddOutboxHandler<THandler>(this IServiceCollection services)
        where THandler : class, IOutboxHandler
    {
        services.AddSingleton<IOutboxHandler, THandler>();
        return services;
    }
}

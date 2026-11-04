using Microsoft.Extensions.DependencyInjection;

namespace Platform.Infrastructure.Tables;

public static class TableStoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the card tables' store — ONE instance behind the three interfaces of seam 1. Requires
    /// <c>AddPlatformDatabase</c>, <c>AddPlatformLedger</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddCardTableStore(this IServiceCollection services)
    {
        services.AddSingleton<CardTableStore>();
        services.AddSingleton<ITableMoney>(provider => provider.GetRequiredService<CardTableStore>());
        services.AddSingleton<ISeatRegistry>(provider => provider.GetRequiredService<CardTableStore>());
        services.AddSingleton<ITableSlots>(provider => provider.GetRequiredService<CardTableStore>());
        return services;
    }

    /// <summary>
    /// The worker's resolver of rounds in doubt (<see cref="DoubtResolverService"/>) and the store it asks. Requires
    /// <c>AddPlatformDatabase</c>, <c>AddPlatformLedger</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddCardTableDoubtResolver(this IServiceCollection services)
    {
        services.AddCardTableStore();
        services.AddHostedService<DoubtResolverService>();
        return services;
    }

    /// <summary>
    /// The worker's carrying out of the admin's void orders (<see cref="CardVoidOrderService"/>, V211). Requires
    /// <see cref="AddCardTableStore"/> (or <see cref="AddCardTableDoubtResolver"/>) before it.
    /// </summary>
    public static IServiceCollection AddCardVoidOrders(this IServiceCollection services)
    {
        services.AddHostedService<CardVoidOrderService>();
        return services;
    }
}

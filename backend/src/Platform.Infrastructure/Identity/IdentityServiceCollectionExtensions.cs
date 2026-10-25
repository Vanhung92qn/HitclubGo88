using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IIdentityService"/>. Requires <c>AddPlatformDatabase</c> and <c>AddPlatformLedger</c>.
    /// Reads <see cref="IdentityOptions"/> NOW: a host without a valid sign-up grant dies at startup.
    /// </summary>
    public static IServiceCollection AddPlatformIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(IdentityOptions.FromConfiguration(configuration));
        services.AddSingleton<PasswordHashing>();
        services.AddSingleton<SignInThrottle>();
        services.AddSingleton<IIdentityService, PostgresIdentityService>();
        return services;
    }

    /// <summary>Deletes expired credentials and long-ended logins (one host runs it: the worker).</summary>
    public static IServiceCollection AddIdentityHousekeeping(this IServiceCollection services) =>
        services.AddHostedService<IdentityHousekeeping>();

    /// <summary>
    /// Keeps every bot's login alive every half hour, whichever games are on (<see cref="BotLoginKeeper"/>; one host runs it:
    /// the worker). Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddBotLoginKeeping(this IServiceCollection services) =>
        services.AddHostedService<BotLoginKeeper>();
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IIdentityService"/>. Requires <c>AddPlatformDatabase</c> and <c>AddPlatformLedger</c>.
    /// Reads <see cref="IdentityOptions"/> NOW: a host without a valid sign-up grant, or with a colour-captcha share outside 0 to 100,
    /// dies at startup. <see cref="CaptchaKinds"/> is registered on its own so the captcha's code takes that one number and no setting
    /// (Platform.Architecture.Tests, GenerationBCaptchaTests).
    /// </summary>
    public static IServiceCollection AddPlatformIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        var options = IdentityOptions.FromConfiguration(configuration);
        services.AddSingleton(options);
        services.AddSingleton(options.CaptchaKinds);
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

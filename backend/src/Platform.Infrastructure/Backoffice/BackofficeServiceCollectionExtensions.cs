using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public static class BackofficeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the admin panel's authentication (<see cref="BackofficeAuth"/>). Requires <c>AddPlatformDatabase</c> and a
    /// <see cref="TimeProvider"/> (both from <c>AddPlatformDefaults</c>). Reads <see cref="BackofficeOptions"/> NOW: a host
    /// without a valid TOTP sealing key dies at startup.
    /// </summary>
    public static IServiceCollection AddBackofficeAdmin(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(BackofficeOptions.FromConfiguration(configuration));
        services.AddSingleton<PasswordHashing>();
        services.AddSingleton<SignInThrottle>();
        services.AddSingleton<TotpSecretProtector>();
        services.AddSingleton<BackofficeAuth>();
        services.AddSingleton<PlayerDirectory>();
        services.AddSingleton<MoneyAdjustmentAdmin>();
        services.AddSingleton<LobbyPostingAdmin>();
        services.AddSingleton<GameAdmin>();
        services.AddSingleton<GameResultAdmin>();
        services.AddSingleton<GameAutoLoseAdmin>();
        services.AddSingleton<BauCuaResultAdmin>();
        services.AddSingleton<XocDiaResultAdmin>();
        services.AddSingleton<RongHoResultAdmin>();
        services.AddSingleton<AviatorCrashAdmin>();
        services.AddSingleton<SunRongResultAdmin>();
        services.AddSingleton<QilinResultAdmin>();
        services.AddSingleton<BaccaratResultAdmin>();
        services.AddSingleton<RouletteResultAdmin>();
        services.AddSingleton<XengResultAdmin>();
        services.AddSingleton<KenoResultAdmin>();
        services.AddSingleton<LoDeResultAdmin>();
        services.AddSingleton<SlotAdmin>();
        services.AddSingleton<Cc30SlotAdmin>();
        services.AddSingleton<SlotSectionAdmin>();
        services.AddSingleton<JackpotPopAdmin>();
        services.AddSingleton<CardDealAdmin>();
        services.AddSingleton<CardBotAdmin>();
        services.AddSingleton<CardTablesAdmin>();
        services.AddSingleton<CardRoundsAdmin>();
        services.AddSingleton<CardStatsAdmin>();
        services.AddSingleton<CardTableActionsAdmin>();
        services.AddSingleton<CardOperationsAdmin>();
        services.AddSingleton<TrenDuoiAdmin>();
        services.AddSingleton<BanCaAdmin>();
        services.AddSingleton<SicboResultAdmin>();
        services.AddSingleton<XiDachResultAdmin>();
        services.AddSingleton<PokerAofAdmin>();
        services.AddSingleton<ChanAdmin>();
        services.AddSingleton<CoUpAdmin>();
        services.AddSingleton<BotAdmin>();
        return services;
    }
}

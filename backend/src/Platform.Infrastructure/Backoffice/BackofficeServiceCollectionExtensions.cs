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
        // Giftcodes (docs/THIET-KE-GIFTCODE.md §8): campaigns, codes, uses.
        services.AddSingleton<GiftcodeAdmin>();
        services.AddSingleton<LobbyPostingAdmin>();
        // The ticker's lines ("Notify", V483), checked with the site's domain exactly as the game hosts show them.
        services.AddSingleton(provider => new LobbyNotifyAdmin(
            provider.GetRequiredService<Npgsql.NpgsqlDataSource>(),
            Platform.Infrastructure.Lobby.LobbyTickerLines.DomainOf(configuration[Platform.Infrastructure.Hosting.PublicOrigin.ConfigurationKey])));
        // The lobby's banners and customer-care links ("Banner & CSKH", V530, V531).
        services.AddSingleton<LobbyBannerAdmin>();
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
        // The house funds of the games only some portals serve (V582): the endpoint pages a fund the portal serves alone.
        services.AddSingleton<HouseFundAdmin>();
        services.AddSingleton<SicboResultAdmin>();
        services.AddSingleton<XiDachResultAdmin>();
        services.AddSingleton<PokerAofAdmin>();
        services.AddSingleton<ChanAdmin>();
        services.AddSingleton<CoUpAdmin>();
        services.AddSingleton<BotAdmin>();
        // The players' Telegram bot (V490): the page seals the token with TELEGRAM_BOT_KEY; without the key it says so and seals nothing.
        services.AddSingleton(TelegramOptions.FromConfiguration(configuration));
        services.AddSingleton<TelegramTokenSealer>();
        services.AddSingleton<TelegramBotAdmin>();
        // The players' phones on the admin's page (V491, Phase 2): through phone_admin's definer functions only.
        services.AddSingleton<PhoneAdmin>();
        // The player detail page (V540, docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): admin_board_reader's reads of one player.
        services.AddSingleton<PlayerDetailAdmin>();
        // Its writes (V541, part B1): lock, unlock, forced logout, a new password, a new name, closing for good.
        services.AddSingleton<PlayerAccountAdmin>();
        // Hệ thống › Bảo trì (step 15): the nightly maintenance's reports and the newest runs, read as backoffice_app (V512, V513).
        services.AddSingleton<MaintenanceAdmin>();
        services.AddSingleton<ServerAdmin>();
        // Hệ thống › Cảnh báo vận hành (V556): the operations bot's token and healthchecks.io's ping URL, sealed here with TELEGRAM_BOT_KEY.
        services.AddSingleton<Platform.Infrastructure.Maintenance.OpsSecrets>();
        services.AddSingleton<OpsAlertAdmin>();
        // Hệ thống › Tác vụ nền (V560): the compaction's and the retention's orders, through background_task_admin's definer function.
        services.AddSingleton<BackgroundTaskAdmin>();
        // Hệ thống › Nhật ký kiểm toán (B8): audit.event read as backoffice_app, filtered; no write.
        services.AddSingleton<AuditAdmin>();
        // Hệ thống › Lịch bảo trì (V561): the maintenance windows and their pass list, through maintenance_admin's definer functions.
        services.AddSingleton<MaintenanceScheduleAdmin>();
        return services;
    }
}

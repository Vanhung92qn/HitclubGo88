using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public static class BackofficeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the admin panel's authentication (<see cref="BackofficeAuth"/>) and the shell's back-office services. Requires <c>AddPlatformDatabase</c> and a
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
        // The lobby's season and the links of its support menu ("Mùa & link sảnh", V830).
        services.AddSingleton<LobbyLookAdmin>();
        // The quests' catalog and the rewards paid ("Nhiệm vụ", V841 over V775).
        services.AddSingleton<QuestCatalogAdmin>();
        // The promotion budget the quests are paid out of ("Quỹ khuyến mãi", V842 over V775): the page writes the move, the worker moves.
        services.AddSingleton<PromoBudgetAdmin>();
        services.AddSingleton<GameAdmin>();
        services.AddSingleton<GameAutoLoseAdmin>();
        // Each game's own back-office services (its set result, board, levers…) are its admin block's (Platform.Admin, IAdminModule;
        // docs/KE-HOACH-TAI-CAU-TRUC.md step B3): registered by the admin host's list of blocks, not here.
        services.AddSingleton<JackpotPopAdmin>();
        // Tài Xỉu MD5's board (V770), a game only some portals serve: the endpoint pages it where the portal serves it alone.
        services.AddSingleton<TaiXiuMd5Admin>();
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

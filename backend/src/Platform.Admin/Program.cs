using Platform.Admin;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Infrastructure.Persistence;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

// The games' admin blocks (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3 item 6, step B3): each registers its back-office services and maps its
// endpoints, in this order. Adding or taking away a game's admin is adding or taking away a line here; the shell's own pages are mapped
// below as they are.
IAdminModule[] games =
[
    new TaiXiuAdminModule(),
    new BauCuaAdminModule(),
    new XocDiaAdminModule(),
    new BaccaratAdminModule(),
    new RongHoKtekAdminModule(),
    new KenoTwentyOfEightyAdminModule(),
    new NumberGameAdminModule(),
    new BatMonAdminModule(),
    new LiveJackpotAdminModule(),
    new TamHoaAdminModule(),
    new DaoVangAdminModule(),
    new LongTuAdminModule(),
    new RussianRouletteAdminModule(),
    new AviatorAdminModule(),
    new LoDeAdminModule(),
    new LoDeMd5AdminModule(),
    new SlotsAdminModule(),
    new CardTablesAdminModule(),
    new TrenDuoiAdminModule(),
    new BanCaAdminModule(),
    new SicboAdminModule(),
    new XiDachAdminModule(),
    new PlinkoAdminModule(),
    new HacHongAdminModule(),
];

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
builder.AddAdminAuthEndpoints();
builder.AddModules(games);
builder.Services.AddOpenApi();
builder.Services.AddSingleton<BotOverviewCache>();

var app = builder.Build();

// One-off setup before the server starts: create the first admin and print its otpauth:// URI, then exit.
if (AdminBootstrap.IsRequested(args))
{
    // Before it writes, as the host checks before it starts (PortalGuard): the database must be this portal's.
    try
    {
        await app.Services.GetRequiredService<PortalGuard>().CheckAsync(CancellationToken.None);
    }
    catch (PortalRefusedException refused)
    {
        await Console.Error.WriteLineAsync($"Refusing the database, so no admin was created: {refused.Reason}");
        return PortalStamp.RefusedExitCode;
    }

    return await AdminBootstrap.RunAsync(app.Services, args);
}

app.UsePlatformForwardedHeaders();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapPlatformHealth();
app.MapAdminAuthEndpoints();
app.MapAdminPlayerEndpoints();
app.MapAdminPlayerDetailEndpoints();
app.MapAdminPlayerAccountEndpoints();
app.MapAdminMoneyRequestEndpoints();
app.MapAdminGiftcodeEndpoints();
app.MapAdminNewsMailEndpoints();
app.MapAdminLobbyBannerEndpoints();
app.MapAdminLobbyLookEndpoints();
app.MapAdminQuestEndpoints();
app.MapAdminPromoBudgetEndpoints();
app.MapAdminGameEndpoints();
app.MapModules(games);
app.MapAdminBotEndpoints();
app.MapAdminTelegramBotEndpoints();
app.MapAdminMaintenanceEndpoints();
app.MapAdminServerEndpoints();
app.MapAdminPortalGameEndpoints();
app.MapAdminTaiXiuMd5Endpoints();
app.MapAdminOpsAlertEndpoints();
app.MapAdminBackgroundTaskEndpoints();
app.MapAdminAuditEndpoints();
app.MapAdminMaintenanceScheduleEndpoints();
// The OpenAPI document describes the admin API; it must not be public on an origin whose auth is a cookie the browser
// sends anyway. Serve it only in Development (where the SPA's typed client is generated from it); production never exposes it.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
app.MapFallbackToFile("index.html");

await app.RunAsync();
return 0;

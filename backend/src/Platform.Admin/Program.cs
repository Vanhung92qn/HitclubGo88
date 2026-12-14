using Platform.Admin;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
builder.AddAdminAuthEndpoints();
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
app.MapAdminGameEndpoints();
app.MapAdminSlotEndpoints();
app.MapAdminCc30SlotEndpoints();
app.MapAdminSlotSectionEndpoints();
app.MapAdminCardDealEndpoints();
app.MapAdminCardBotEndpoints();
app.MapAdminCardTableEndpoints();
app.MapAdminCardActionEndpoints();
app.MapAdminTrenDuoiEndpoints();
app.MapAdminBanCaEndpoints();
app.MapAdminSicboEndpoints();
app.MapAdminXiDachEndpoints();
app.MapAdminPokerAofEndpoints();
app.MapAdminChanEndpoints();
app.MapAdminCoUpEndpoints();
app.MapAdminBotEndpoints();
app.MapAdminTelegramBotEndpoints();
app.MapAdminMaintenanceEndpoints();
app.MapAdminServerEndpoints();
app.MapAdminPortalGameEndpoints();
app.MapAdminHouseFundEndpoints();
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

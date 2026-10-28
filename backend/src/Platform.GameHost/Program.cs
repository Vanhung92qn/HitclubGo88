using Platform.GameHost.Games;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
builder.Services.AddPlatformIdentity(builder.Configuration);
builder.Services.AddRealtimeEndpoints(builder.Configuration);
builder.Services.AddCardTables(builder.Configuration);
builder.Services.AddSicbo(builder.Configuration);
builder.Services.AddSicboBots(builder.Configuration);
builder.Services.AddSicboRest();
builder.Services.AddBauCuaLocThu(builder.Configuration);
builder.Services.AddBauCuaClassic(builder.Configuration);
builder.Services.AddXocDiaTuLinh();
builder.Services.AddXocDiaClassic();
builder.Services.AddRongHo(builder.Configuration);
builder.Services.AddLoDeSieuToc(builder.Configuration);

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapRealtimeEndpoints();
app.MapSicbo();
app.MapSicboRest();
app.MapLoDeSieuToc();

await app.RunAsync();
return 0;

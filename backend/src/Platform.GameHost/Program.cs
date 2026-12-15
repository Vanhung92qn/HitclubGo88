using Platform.GameHost.Games.TrenDuoi;
using Platform.GameHost.Games;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Baccarat;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.Blackjack;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Chan;
using Platform.GameHost.Games.Keno;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Games.Roulette;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.SunRong;
using Platform.GameHost.Games.Qilin;
using Platform.GameHost.Games.Xeng;
using Platform.GameHost.Games.CoUp;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Poker.Aof;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;

if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformDefaults();
// The bot settings first: their reader starts, and reads, before any game (docs/THIET-KE-QUAN-LY-BOT.md §5).
builder.Services.AddBotSettings();
builder.Services.AddBotChatTails();
builder.Services.AddPlatformIdentity(builder.Configuration);
builder.Services.AddRealtimeEndpoints(builder.Configuration);
builder.Services.AddCardTables(builder.Configuration);
builder.Services.AddSicbo(builder.Configuration);
builder.Services.AddSicboBots(builder.Configuration);
builder.Services.AddSicboRest();
builder.Services.AddBaccarat(builder.Configuration);
builder.Services.AddBaccaratRest();
builder.Services.AddRoulette(builder.Configuration);
builder.Services.AddRouletteRest();
builder.Services.AddXeng(builder.Configuration);
builder.Services.AddXengRest();
builder.Services.AddKeno(builder.Configuration);
builder.Services.AddKenoRest();
builder.Services.AddXiDach();
builder.Services.AddCoUp();
builder.Services.AddXiDachRest();
builder.Services.AddCc30Slots();
builder.Services.AddPokerAof();
builder.Services.AddChan();
// The nine live games' money (docs/THIET-KE-LIVE.md §5): a driver per game whose rules are given; nothing runs before then.
builder.Services.AddLiveMoney(builder.Configuration);
// The C5 live pages' game socket (docs/THIET-KE-LIVE.md §6.2), after the live money: its round drivers drain before its sockets go.
builder.Services.AddC5Live(builder.Configuration);
// After every cc30 game (Cc30Hosting): the games' rounds are handed over before the sockets are told to go.
builder.Services.AddCc30(builder.Configuration);
builder.Services.AddCc30Rest();
builder.Services.AddBauCuaLocThu(builder.Configuration);
builder.Services.AddBauCuaClassic(builder.Configuration);
builder.Services.AddXocDiaTuLinh();
builder.Services.AddXocDiaClassic(XocDiaClassicVersion.Classic);
builder.Services.AddRongHo(builder.Configuration);
builder.Services.AddAviator(builder.Configuration);
builder.Services.AddSunRong(builder.Configuration);
builder.Services.AddQilin(builder.Configuration);
builder.Services.AddBlackjack();
builder.Services.AddLoDeSieuToc(builder.Configuration);
builder.Services.AddLoDeClassic(builder.Configuration);
builder.Services.AddTrenDuoi(builder.Configuration);
builder.Services.AddBanCa(builder.Configuration);

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapRealtimeEndpoints();
app.MapCc30();
app.MapC5Live();
// The live lanes' own routes (ILiveRoutes, live-core-12): each registered by its game's line in LiveGameCatalog.
app.MapLiveRoutes();
app.MapCc30Rest();
app.MapSicboRest();
app.MapLoDeSieuToc();
app.MapLoDeClassic();
app.MapBaccaratRest();
app.MapRouletteRest();
app.MapXengRest();
app.MapKenoRest();
app.MapXiDachRest();
app.MapChanRest();
app.MapCoUpRest();
app.MapCc30SlotRest();
app.MapPokerAofRest();
app.MapBanCa();

await app.RunAsync();
return 0;

using Platform.GameHost;
using Platform.GameHost.Games.TrenDuoi;
using Platform.GameHost.Games;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.BauCua.Mini;
using Platform.GameHost.Games.Baccarat;
using Platform.GameHost.Games.Baccarat.Classic;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.RongHo.Ktek;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.Sicbo.Dragon;
using Platform.GameHost.Games.Sicbo.Super;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;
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

// The host's blocks (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): their services added in this order, then their endpoints mapped in this order.
// The order is the services' order: a hosted service starts in it, a drain participant drains in it, a game is listed in its registry
// (the cc30 games, the card tables, the Dual and house games) in it.
IGameHostModule[] modules =
[
    // The realtime frame FIRST: its map is the only one that adds middleware (the rate limiter, the WebSockets), which every endpoint
    // must stand behind, and every game is composed over its services.
    new RealtimeModule(),
    // Inside the frame, before its second half: Tài Xỉu (docs/THIET-KE-P5.md) and the mini slots.
    new TaiXiuModule(),
    new MiniSlotsModule(),
    new RealtimeGatewaysModule(),
    // The card tables, behind their one switch (Tables:Slot): none of their blocks without it.
    .. CardTableModules.Of(builder.Configuration),
    new SicboModule(),
    // The generation-B clients' Sicbo Dragon (2407): on every host, its switch closed until the owner opens it.
    new SicboDragonModule(),
    // …and their Sicbo Super (3407, ktek_rng_3932), the same way.
    new SicboSuperModule(),
    // The generation-B clients' Rồng Hổ (2507, the Ktek bundle ktek_rng_3919): on every host, its switch closed until the owner opens it.
    new RongHoKtekModule(),
    new BaccaratModule(),
    // The generation-B clients' Baccarat Classic (2420): on a portal that serves it; its switch closed until the owner opens it.
    new BaccaratClassicModule(),
    // Xì Dách 2422's top winners, on a portal that serves it (its services are the portal's games', composed by the realtime frame).
    new XiDachAutoDrawTo21Module(),
    new Cc30SlotsModule(),
    // The generation-B clients' Bau Cua Mini (4012, the Ktek bundle ktmn_5998), a cc30 game: on every host, its switch
    // closed until the owner opens it.
    new BauCuaMiniModule(),
    // The live games' money (docs/THIET-KE-LIVE.md §5): a driver per game whose rules are given; nothing runs before then.
    new LiveModule(),
    // The C5 live pages' game socket (docs/THIET-KE-LIVE.md §6.2), after the live money: its round drivers drain before its sockets go.
    new C5LiveModule(),
    // After every cc30 game (Cc30Hosting): the games' rounds are handed over before the sockets are told to go.
    new Cc30Module(),
    // After every C6 game (C6Hosting): the Centrifuge socket Kho Báu Aztec (635) is played beside, and its REST. On a host
    // whose portal has no C6 client it adds and maps nothing.
    new C6Module(),
    // The generation-B clients' Bầu Cua (2012): on every host, its switch closed until the owner opens it.
    new BauCuaFourReelsModule(),
    // The generation-B clients' Xóc Đĩa (2009): on every host, its switch closed until the owner opens it.
    new XocDiaSevenGatesModule(),
    new AviatorModule(),
    new LoDeClassicModule(),
    // Siêu Tốc MD5 (2303): mapped on a portal that serves it (PortalGames); its services are the portal games' (SocketDialects).
    new LoDeMd5Module(),
    new TrenDuoiModule(),
    new BanCaModule(),
];
builder.AddModules(modules);

var app = builder.Build();
app.UsePlatformForwardedHeaders();
app.MapPlatformHealth();
app.MapModules(modules);

// Where the process is this host's own: a test's runs many hosts, and is never ended for one of them.
using var deadline = System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly
    ? new StopDeadline(StopDeadline.Limit, StopDeadline.EndProcess, app.Lifetime.ApplicationStopping)
    : null;
await app.RunAsync();
return 0;

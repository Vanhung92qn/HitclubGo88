using System.Globalization;
using System.Text.Json;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Games.Volta.Balance;
using Microsoft.Extensions.Primitives;
using Npgsql;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

using Platform.Api.Live;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Api.ClientConfig;

/// <summary>
/// The three backend calls the client makes before login (P2): <c>distributor?command=regdis</c>,
/// <c>acs?command=get-bid</c> and the public jackpot list. All anonymous, all JSON, all <c>Cache-Control: no-store</c>.
/// The jackpot list alone reads the database, and only while a game's jackpot runs (<see cref="PublicJackpots"/>).
/// </summary>
/// <remarks>
/// The client sends an <c>Authorization</c> header that is empty before login (GameHTTPNetwork.ts:145) and, on calls
/// where it sets none, the browser may attach the lab gate's Basic credentials. These routes read no credentials at
/// all, so no header value can turn them into a 401.
/// </remarks>
public static class ClientConfigEndpoints
{
    public const string DistributorPath = "/gw/distributor";
    public const string AcsPath = "/gw/acs";
    public const string JackpotsPath = "/api100/gameapi/public/jackpot/all";

    /// <summary>
    /// Parses <c>Platform:PublicOrigin</c>, <c>Tables:Servers</c>, <c>Tables:Slot</c> and the jackpots' switches
    /// (<see cref="JackpotSwitch.On"/>) NOW: a host without a valid origin, with a table server's slot that is none, or with a
    /// switch that is not true or false, dies at startup.
    /// </summary>
    public static WebApplicationBuilder AddClientConfig(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var origin = PublicOrigin.Parse(builder.Configuration[PublicOrigin.ConfigurationKey]);
        var tableSlots = TableServers.ParseSlots(builder.Configuration[TableServers.ServersKey], builder.Configuration[TableServers.SlotKey]);
        builder.Services.AddSingleton(new BootReplies(origin, tableSlots));
        // get-bid's telegramBot, over the paygate's TelegramBotGate (AddPhoneVerification); its customer-care links (V531).
        builder.Services.AddSingleton<GetBidTelegramBot>();
        builder.Services.AddSingleton<LobbyBannerStore>();
        builder.Services.AddSingleton<GetBidSupportLinks>();
        var jackpots = JackpotSwitch.On(builder.Configuration);
        builder.Services.AddSingleton(provider =>
        {
            var dataSource = provider.GetRequiredService<NpgsqlDataSource>();
            return new PublicJackpots(
                jackpots,
                new JackpotStore(dataSource),
                new SlotPoolReader(dataSource),
                new AviatorHistoryStore(dataSource, PublicJackpots.AviatorGameId),
                new SunRongHistoryStore(dataSource, PublicJackpots.SunRongGameId),
                new QilinHistoryStore(dataSource, PublicJackpots.QilinGameId),
                new KenoHistoryStore(dataSource, PublicJackpots.KenoGameId),
                new TaiXiuClassicJackpotHistoryStore(dataSource));
        });
        // The cc30 slot family's pools for its icons (Cc30SlotPoolReader.ReadIconPoolsAsync).
        builder.Services.AddSingleton(provider => new Cc30SlotPoolReader(provider.GetRequiredService<NpgsqlDataSource>()));
        // Bắn Cá's larger jackpot for its icon (BanCaJackpotReader.ReadIconPoolAsync).
        builder.Services.AddSingleton(provider => new BanCaJackpotReader(provider.GetRequiredService<NpgsqlDataSource>()));
        // The live games' Sunwin jackpots for their icons (LiveJackpotIcons.ReadIconPoolsAsync; live-core-6).
        builder.Services.AddSingleton(provider => new LiveJackpotIcons(provider.GetRequiredService<NpgsqlDataSource>()));
        // Volta S's provider jackpot for its icon, display only (VoltaMatchStore.ReadIconJackpotAsync).
        builder.Services.AddSingleton(provider => new VoltaMatchStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return builder;
    }

    public static WebApplication MapClientConfigEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var replies = app.Services.GetRequiredService<BootReplies>();
        var jackpots = app.Services.GetRequiredService<PublicJackpots>();

        // GameConfigManager.ts:244-247: host_domain + "distributor?command=regdis&bundle=…&appName=…".
        app.MapGet(DistributorPath, (HttpContext http) =>
            WriteAsync(http, CommandIs(http, "regdis") ? replies.Regdis : replies.UnknownCommand));

        // GameConfigManager.ts:249-252: host_domain + "acs?command=get-bid&distId=…&versionId=…&platformId=…&appId=…".
        // distId/appId echo regdis and versionId/platformId only select a config upstream; one config serves all.
        // Its telegramBot (client patch #63) and its customer-care links (V531) are the keys read from the database, and never a reason to
        // fail (GetBidTelegramBot, GetBidSupportLinks): both are read at once, each within its own budget.
        var telegram = app.Services.GetRequiredService<GetBidTelegramBot>();
        var support = app.Services.GetRequiredService<GetBidSupportLinks>();
        app.MapGet(AcsPath, async (HttpContext http) =>
        {
            if (!CommandIs(http, "get-bid"))
            {
                await WriteAsync(http, replies.UnknownCommand);
                return;
            }

            var bot = telegram.NameAsync(http.RequestAborted);
            var links = support.LinksAsync(http.RequestAborted);
            await Task.WhenAll(bot, links);
            await WriteAsync(http, replies.GetBidFor(await bot, await links));
        });

        // GameConfigManager.ts:619-621: api100 + "/gameapi/public/jackpot/all", api100 = "/api100" (endpoints.json).
        app.MapGet(JackpotsPath, (HttpContext http) => JackpotsAsync(
            http, replies, jackpots, app.Services.GetRequiredService<TrenDuoiHistoryStore>(), app.Services.GetRequiredService<Cc30SlotPoolReader>(),
            app.Services.GetRequiredService<BanCaJackpotReader>(), app.Services.GetRequiredService<LiveJackpotIcons>(),
            app.Services.GetRequiredService<VoltaMatchStore>()));

        return app;
    }

    /// <summary>
    /// The pools of the games whose jackpot runs, read once a boot by the client for its lobby icons (docs/HOP-DONG-BAU-CUA.md
    /// §10). None runs, or the pools could not be read: the empty list — code 0 either way, for any other code makes the client
    /// invent random jackpots (BEC:474-475).
    /// </summary>
    private static async Task JackpotsAsync(
        HttpContext http, BootReplies replies, PublicJackpots jackpots, TrenDuoiHistoryStore trenDuoi, Cc30SlotPoolReader cc30Slots, BanCaJackpotReader banCa,
        LiveJackpotIcons live, VoltaMatchStore volta)
    {
        IReadOnlyList<JackpotPool> pools = [];
        IReadOnlyList<SlotPool> slots;
        IReadOnlyList<JackpotEntry> stakes;
        try
        {
            pools = await jackpots.ReadPoolsAsync(http.RequestAborted);

            slots = await jackpots.Slots.ReadAsync(http.RequestAborted);
            stakes = [.. (await trenDuoi.ReadIconPoolsAsync(http.RequestAborted)).Select(pool => new JackpotEntry(TrenDuoiOptions.GameId, "206", pool.Stake, pool.Amount))];
            // A cc30 slot: one entry a bet level, its GRAND; the client orders them by bet level (Cc30SlotPoolReader.ReadIconPoolsAsync).
            stakes = [.. stakes, .. (await cc30Slots.ReadIconPoolsAsync(http.RequestAborted)).Select(pool => new JackpotEntry(pool.GameId, pool.GameId.ToString(CultureInfo.InvariantCulture), pool.BetLevel, pool.Amount))];
            // Bắn Cá: one entry, its larger jackpot (FullScreenGameItemView: the icon's one label); none while its switch is closed. The
            // icon of this client is Thiềm Thừ's, the version it plays.
            if (await banCa.ReadIconPoolAsync(BanCaThiemThuRules.GameId, http.RequestAborted) is long fish)
            {
                stakes = [.. stakes, new JackpotEntry(BanCaThiemThuRules.GameId, "400", 0, fish)];
            }

            // A live game with a jackpot (305, 306): one entry, the Sunwin jackpot of its newest Dealer round; none while its switch is closed
            // or before the feed recorded one (live-core-6).
            stakes = [.. stakes, .. (await live.ReadIconPoolsAsync(http.RequestAborted)).Select(icon => new JackpotEntry(icon.GameId, icon.GameId.ToString(CultureInfo.InvariantCulture), 0, icon.Amount))];

            // Volta S (325): one entry, the provider's jackpot its own box shows — display only, never a pool of ours (Q-V7); none while its
            // switch is closed or before the feed saw one.
            if (await volta.ReadIconJackpotAsync(VoltaBalanceRules.Id, http.RequestAborted) is long voltaS)
            {
                stakes = [.. stakes, new JackpotEntry(VoltaBalanceRules.Id, "325", 0, voltaS)];
            }
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            await WriteAsync(http, replies.Jackpots);
            return;
        }

        await WriteAsync(http, BootReplies.JackpotsOf(pools, slots, stakes));
    }

    private static bool CommandIs(HttpContext http, string command) =>
        StringValues.Equals(http.Request.Query["command"], command);

    private static Task WriteAsync(HttpContext http, BootReply reply)
    {
        var response = http.Response;
        response.StatusCode = reply.StatusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength = reply.Body.Length;
        response.Headers.CacheControl = "no-store";
        return response.Body.WriteAsync(reply.Body, http.RequestAborted).AsTask();
    }
}

/// <summary>A pre-serialized reply: the boot replies depend only on configuration, so they are built once.</summary>
public sealed record BootReply(int StatusCode, ReadOnlyMemory<byte> Body);

/// <summary>The serialized boot replies for one public origin.</summary>
public sealed class BootReplies
{
    // Ids handed out by regdis. They are pasted unencoded into the get-bid URL (BEConfigLoaderView.ts:295), so they
    // stay plain [A-Za-z0-9]; get-bid accepts any value because one config serves every distributor.
    public const string DistributorId = "default";
    public const string ApplicationId = "web";

    // No naming policy: wire names come from the [JsonPropertyName] attributes alone (see BootWireModels.cs).
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    private readonly PublicOrigin _origin;
    private readonly IReadOnlyList<int>? _tableSlots;
    private volatile Kept? _kept;

    /// <param name="tableSlots">The table servers' slots (<see cref="TableServers.ParseSlots"/>); none: no card tables.</param>
    public BootReplies(PublicOrigin origin, IReadOnlyList<int>? tableSlots = null)
    {
        ArgumentNullException.ThrowIfNull(origin);

        _origin = origin;
        _tableSlots = tableSlots;
        Regdis = Ok(new RegdisReply(0, new RegdisData(DistributorId, ApplicationId)));
        GetBid = Ok(BuildGetBid(origin, tableSlots));
        Jackpots = Ok(new JackpotsReply(0, new JackpotsData([])));
        UnknownCommand = new BootReply(
            StatusCodes.Status400BadRequest,
            JsonSerializer.SerializeToUtf8Bytes(new UnknownCommandReply(400, "unknown command"), Json));
    }

    public BootReply Regdis { get; }

    /// <summary>get-bid with phone verification closed: <c>telegramBot</c> "".</summary>
    public BootReply GetBid { get; }

    /// <summary>
    /// get-bid naming <paramref name="telegramBot"/> and the customer-care <paramref name="support"/> links (nothing of either: <see cref="GetBid"/>).
    /// Both change only when the admin changes them, so the reply of the newest set is kept and the rest is serialized once a set, every other
    /// key byte for byte as in <see cref="GetBid"/>.
    /// </summary>
    public BootReply GetBidFor(string? telegramBot, SupportLinks? support = null)
    {
        var bot = telegramBot ?? "";
        var chat = support?.ChatUrl ?? "";
        var vipChat = support?.VipChatUrl ?? "";
        if (bot.Length == 0 && chat.Length == 0 && vipChat.Length == 0)
        {
            return GetBid;
        }

        if (_kept is { } kept && kept.Bot == bot && kept.Chat == chat && kept.VipChat == vipChat)
        {
            return kept.Reply;
        }

        var reply = Ok(BuildGetBid(_origin, _tableSlots, bot, chat, vipChat));
        _kept = new Kept(bot, chat, vipChat, reply);
        return reply;
    }

    public BootReply Jackpots { get; }

    public BootReply UnknownCommand { get; }

    /// <summary>
    /// The public jackpot list of <paramref name="pools"/>: one entry a game (<see cref="JackpotEntry"/>), its icon's amount —
    /// built at each call, for a pool changes every round.
    /// </summary>
    /// <param name="stakes">Games with a jackpot a stake (Trên Dưới): an entry a stake, which the client sorts by <c>betting</c> (BEC:505-513).</param>
    public static BootReply JackpotsOf(IReadOnlyList<JackpotPool> pools, IReadOnlyList<SlotPool> slots, IReadOnlyList<JackpotEntry>? stakes = null)
    {
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(slots);

        // A mini slot has one entry for each stake, and the icon's labels take their balances by it (BEC:505-513); closed, it is left out.
        return Ok(new JackpotsReply(0, new JackpotsData([
            .. pools.Select(pool => (object)new JackpotEntry(pool.GameId, pool.GameId.ToString(CultureInfo.InvariantCulture), 0, pool.Amount)),
            .. slots.Where(slot => slot.Open).Select(slot => (object)new JackpotEntry(slot.GameId, slot.GameId.ToString(CultureInfo.InvariantCulture), slot.Stake, slot.Amount)),
            .. stakes ?? [],
        ])));
    }

    /// <summary>
    /// The backend configuration of get-bid. WebSocket endpoints are absolute wss URLs without a query: the client
    /// runs every one of them through <c>new URL()</c> and sets <c>?token=</c> after login (LoginPopup.ts:413-428,
    /// 458-471); an empty or relative value throws there and the login hangs. The /ws/ paths are placeholders that
    /// P4 implements; services are absolute https bases on the same origin. <c>servers[]</c> names the table server of
    /// <paramref name="tableSlots"/> (<see cref="TableServers"/>); <c>telegramBot</c> is <paramref name="telegramBot"/>, <c>liveChatUrl</c> and
    /// <c>vipLiveChatUrl</c> the customer-care links (<see cref="GetBidFor"/>).
    /// </summary>
    public static GetBidReply BuildGetBid(
        PublicOrigin origin, IReadOnlyList<int>? tableSlots = null, string telegramBot = "", string liveChatUrl = "", string vipLiveChatUrl = "")
    {
        ArgumentNullException.ThrowIfNull(telegramBot);
        ArgumentNullException.ThrowIfNull(liveChatUrl);
        ArgumentNullException.ThrowIfNull(vipLiveChatUrl);
        ArgumentNullException.ThrowIfNull(origin);

        return new GetBidReply(0, new GetBidData(new BackendConfig(
            // The rules sheet of a card game: the client opens helpURL + its game id in a web view
            // (CardGameOptionsPopup.ts:93-96), a page Caddy serves from the server's repository (deploy/caddy/rules).
            GameRulesUrl: origin.Https("/rules/"),
            // The lobby's live-chat button (LobbyViewController.ts:495-525, BEConfigLoaderView.ts:316-317): the admin's links (V531,
            // GetBidSupportLinks); "" while unset — the client then reloads the page on a click, the original's way with an empty link.
            LiveChatUrl: liveChatUrl,
            VipLiveChatUrl: vipLiveChatUrl,
            Fanpage: "",
            TopSport: "",
            // The core's get-token of the live agent ticket (live-core-12): Volta asks sport_domain + "?command=get-token"
            // (VoltaConfig.ts:70, JVoltaConfig.ts:71 through GameConfigManager.getSportDomainURL), as every C5 page does with the
            // sport_domain of its CONFIG (LiveEndpoints.SportPath, the same URL with its slash).
            SportDomain: origin.Https(Live.LiveEndpoints.SportPath + "/"),
            LandingPageUrl: "",
            PhishingDomain: [],
            Hotlines: [],
            CardGameLobby: new CardGameLobby(
                JsonWebsocketEndpoint: origin.Wss("/ws/cardgame-json"),
                BinaryWebsocketEndpoint: origin.Wss("/ws/cardgame")),
            Servers: TableServers.For(origin, tableSlots ?? []),
            MiniGameServer: new MiniGameServer(
                WebsocketEndpoint: origin.Wss("/ws/minigame-json"),
                BinaryWebsocketEndpoint: origin.Wss("/ws/minigame")),
            // The classic Bầu Cua's path of house rooms only and its server id: the game host's HousePath("bc", {12}, 1012)
            // (Games/BauCua/Classic). Both change together.
            CardGameServer2: new CardGameServer2(Id: 1012, WebsocketEndpoint: origin.Wss("/ws/bc")),
            ShakediskWsUrl: origin.Wss("/ws/dual"),
            LivestreamConfigs: new LivestreamConfigs(
                EnablePopupPhissing: false,
                EnablePopupIdol: false,
                Tx88LivestreamWsUrl: origin.Wss("/ws/tx88-live"),
                TxLivestreamWsUrl: origin.Wss("/ws/tx-live"),
                XdLivestreamWsUrl: origin.Wss("/ws/xd-live")),
            IsShowEventPopup: false,
            Services: new BootServices(
                Id: origin.Https("/id"),
                Sa: origin.Https("/gw/sa/"),
                Paygate: origin.Https("/gw/paygate/"),
                Mission: origin.Https("/gw/mission"),
                Ca: origin.Https("/gw/ca/")),
            // A withdrawal request is sent at once, with no OTP: the paygate answers it (docs/THIET-KE-NAP-RUT.md §4).
            Use2Fa: false,
            LodeConfigs: new LodeConfigs(
                LodeEndpoint: origin.Https("/lode/"),
                LodesieutocEndpoint: origin.Https("/lodesieutoc"),
                LodeWsEndpoint: origin.Wss("/lode/live")),
            // Sun Rồng (gid 501) opens its socket here (SunRongXGame: zone "XGame" on the Dual socket, docs/HOP-DONG-SUN-RONG.md §11).
            DragonBallWsUrl: origin.Wss("/ws/dual"),
            WsSportDomain: origin.Wss("/ws/sport"),
            // The C5 live pages' sockets and video ticket (docs/THIET-KE-LIVE.md §6.2 step 5), the same URLs the Api's REST hands out.
            C5Config: new C5BootConfig(
                BauCuaLiveWsUrl: origin.Wss(LiveEndpoints.GameSocketPath),
                ChatWsUrl: origin.Wss(LiveEndpoints.ChatSocketPath),
                StreamTokenApiUrl: origin.Https(LiveEndpoints.StreamTokenPath)),
            NccGames: new EmptyObject(),
            SportConfigs: new EmptyObject(),
            TelegramBot: telegramBot)));
    }

    private static BootReply Ok<T>(T value) =>
        new(StatusCodes.Status200OK, JsonSerializer.SerializeToUtf8Bytes(value, Json));

    private sealed record Kept(string Bot, string Chat, string VipChat, BootReply Reply);
}

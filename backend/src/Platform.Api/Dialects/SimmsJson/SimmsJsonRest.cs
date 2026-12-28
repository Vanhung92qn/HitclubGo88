using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Api.Identity;
using Platform.Api.Live;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B clients' REST (Hitclub, Go88; step 2.1 of docs/cong/KE-HOACH-HITCLUB-GO88.md): the profile, the image captcha, login,
/// sign-up, the session check, logout and the safe's balance — contract: docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7; and the mini games'
/// bet history (Pha 3, SimmsJsonRest.History.cs), their jackpot history and ranking (SimmsJsonRest.Boards.cs), Tài Xỉu's ranking (SimmsJsonRest.Ranking.cs),
/// the inbox and the quests (ticket C, SimmsJsonRest.Inbox.cs, SimmsJsonRest.Quest.cs), the VIP profile (SimmsJsonRest.Loyalty.cs), the profile
/// popup's own account work (chat 03 of the fourth round, SimmsJsonRest.Account.cs), the rooms of the "Livestream" tile
/// (SimmsJsonRest.LiveCasino.cs). Names in the client:
/// [H] is the patched Hitclub client's <c>assets/scripts/</c> (Go88's patched client has the same code).
/// <list type="bullet">
/// <item>Every reply is HTTP 200 with <c>{status, code, message, …}</c>, rate limits included: the client reads a body only for HTTP
/// 200-399, and only then enables its buttons again ([H] T619/PopupDangNhap.ts, PopupDangKy.ts). The one exception is the session check's
/// unknown outcome (<see cref="VerifyAsync"/>).</item>
/// <item>An error of login or sign-up never has a <c>data</c> key: PopupDangKy takes any <c>data</c> for a success and reads
/// <c>data[0].token</c>.</item>
/// <item>A POST whose <c>Origin</c> is present and not the portal's is refused before anything runs: the captcha and sign-up go as
/// "simple" requests (no Content-Type, no preflight), which a page of another site could send from its visitors' browsers. Login also
/// needs a JSON Content-Type, as Sunwin's <c>/id</c>.</item>
/// <item>The login's three credentials: <c>session_id</c> = its refresh token, never rotated on this wire; <c>token</c> = a socket
/// signature; <c>token2</c> = its socket handle.</item>
/// <item>Never read, stored or logged: <c>sign</c>/<c>time</c> (the salt is in the client's code), <c>fg</c>/<c>fg_id</c>, the session
/// a captcha request may carry in <c>token</c> or <c>"x-token"</c>. Never logged: passwords, captcha answers and tokens, the session,
/// signatures, handles.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    public const string AuthPath = "/api/user/auth";
    public const string LoginPath = "/api/user/login";
    public const string RegisterPath = "/api/user/register";
    public const string VerifyPath = "/api/user/verify";
    public const string LogoutPath = "/api/user/logout";
    public const string SafeLoadPath = "/api/pay/safe-load";

    /// <summary>The header the client sends its session in after login ([H] T606/GameHTTPManager.ts).</summary>
    public const string SessionHeader = "X-TOKEN";

    /// <summary>[H] PopupDangNhap: 400 with <c>auth: 1</c> shows the captcha box (and asks a new image).</summary>
    public const int CaptchaRequiredCode = 400;

    /// <summary>[H] PopupDangNhap: 203 asks a new image, clears the box, toasts the message.</summary>
    public const int CaptchaWrongCode = 203;

    public const string CaptchaRequired = "Vui lòng nhập mã xác thực";

    public const string CaptchaWrong = "Mã xác thực không đúng";

    /// <summary>[H] PopupDangNhap:562-583: 271 asks the player for six digits and sends the whole login again (§2.11).</summary>
    public const int OtpRequiredCode = 271;

    public const string OtpAsked = "Vui lòng nhập mã Authenticator OTP.";

    public const string OtpWrong = "Mã OTP không đúng.";

    private const string Ok = "OK";
    private const string Fail = "FAIL";
    private const int OkCode = 200;
    private const int FailedCode = 1;
    private const int SessionEndedCode = 401;
    private const int ForeignOriginCode = 403;
    private const int TooManyRequestsCode = 429;

    private const string CaptchaPolicy = "genb-captcha";
    private const string AddressPolicy = "genb-address";
    private const int MaxBodyBytes = 16 * 1024;

    /// <summary>Display names drawn for one sign-up at most, when the ones drawn are taken.</summary>
    private const int DisplayNameTries = 4;

    // No naming policy: wire names come from the [JsonPropertyName] attributes alone.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    public static WebApplicationBuilder AddSimmsJsonRest(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var origin = PublicOrigin.Parse(builder.Configuration[PublicOrigin.ConfigurationKey]);
        builder.Services.AddSingleton(new SimmsJsonSite(origin));
        builder.Services.AddSingleton<LobbyLookStore>();
        builder.Services.AddSingleton<LobbyBannerStore>();
        builder.Services.AddSingleton<LobbyTickerStore>();
        builder.Services.AddSingleton<IBannerImageCache, BannerImageCache>();
        builder.Services.AddSingleton<BannerPictureReader>();
        builder.Services.AddSingleton<SimmsJsonProfiles>();
        builder.Services.AddPlatformIdentity(builder.Configuration);
        builder.Services.AddSingleton<SignupLimiter>();
        builder.Services.AddSingleton<ICaptchaRandom, SecureCaptchaRandom>();
        builder.Services.AddSingleton<ICaptchaStore, CaptchaStore>();
        builder.Services.AddSingleton<IDisplayNameSource, RandomDisplayNames>();
        // The safe, and its own limit, as Sunwin's paygate takes them: one PlayerSafe, 30 moves a player a minute.
        builder.Services.AddSingleton<Platform.Infrastructure.Lobby.PlayerSafe>();
        builder.Services.AddSingleton<Paygate.PaygateEndpoints.MoveLimiter>();
        // The players' authenticators (V821). Its sealing key is optional: with none the security tab says so and the host starts all the same.
        builder.Services.AddSingleton<PlayerTotpStore>();
        // The players' phone numbers, both ways to one (V824): the players' Telegram bot (AddPhoneVerification — its sealing key is
        // optional, and without it the bot is simply closed) and, while that is closed, the sandbox's own code into the inbox (V823).
        builder.Services.AddPhoneVerification(builder.Configuration);
        builder.Services.AddSingleton<PlayerPhoneStore>();
        builder.Services.AddSingleton<LoginOtpChallenges>();
        AddBetHistory(builder.Services);
        AddRanking(builder.Services);
        AddBauCuaBonusHistory(builder.Services);
        AddBatMonHistory(builder.Services);
        AddTamHoaHistory(builder.Services);
        AddHacHongHistory(builder.Services);
        AddRussianRouletteHistory(builder.Services);
        AddLongTuHistory(builder.Services);
        AddAviatorClassicHistory(builder.Services);
        AddDaoVangHistory(builder.Services);
        AddInbox(builder.Services);
        AddQuests(builder.Services);
        AddLiveCasino(builder.Services);
        builder.Services.AddLiveTokenVault();
        builder.Services.AddRateLimiter(options =>
        {
            // Per client address, as Sunwin's /id: generous, many players share an address behind a carrier's NAT. The client itself
            // waits 2 s between two captchas ([H] T024/CaptchaManager.ts canRequestCaptcha).
            options.AddPolicy(CaptchaPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientAddress.PartitionOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy(AddressPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientAddress.PartitionOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.OnRejected = (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                var reply = Error(TooManyRequestsCode, IdentityMessages.TooManyRequests);
                return new ValueTask(http.Request.Path == VerifyPath
                    ? WriteAsync(http, reply, cancellationToken, StatusCodes.Status503ServiceUnavailable)
                    : WriteAsync(http, reply, cancellationToken));
            };
        });
        return builder;
    }

    public static WebApplication MapSimmsJsonRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The rate limiter that applies its policies is the API's frame's (ApiFrameModule): a block's map adds endpoints only.
        var site = app.Services.GetRequiredService<SimmsJsonSite>();
        var profiles = app.Services.GetRequiredService<SimmsJsonProfiles>();
        var identity = app.Services.GetRequiredService<IIdentityService>();
        var pictures = app.Services.GetRequiredService<BannerPictureReader>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SimmsJsonRest).FullName!);

        foreach (var path in SimmsJsonProfile.Paths)
        {
            // GET with ?key=<now> (ignored); the demo overlay reads <path>demo the same way.
            app.MapGet(path, (HttpContext http) => WriteProfileAsync(http, profiles, path));
        }

        app.MapPost(AuthPath, (HttpContext http) => ReplyAsync(http, logger, IssueCaptchaAsync(http, site, http.RequestAborted)))
            .RequireRateLimiting(CaptchaPolicy);
        app.MapPost(LoginPath, (HttpContext http) => ReplyAsync(http, logger, LoginAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(RegisterPath, (HttpContext http) => ReplyAsync(http, logger, RegisterAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(VerifyPath, (HttpContext http) =>
                ReplyAsync(http, logger, VerifyAsync(http, identity, http.RequestAborted), StatusCodes.Status503ServiceUnavailable))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(LogoutPath, (HttpContext http) => ReplyAsync(http, logger, LogoutAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(SafeLoadPath, (HttpContext http) => ReplyAsync(http, logger, SafeLoadAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(UpdateInfoPath, (HttpContext http) => ReplyAsync(http, logger, UpdateInfoAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(SafeTransferPath, (HttpContext http) => ReplyAsync(http, logger, SafeTransferAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(VerifyDeviceWithdrawPath, (HttpContext http) => ReplyAsync(http, logger, VerifyDeviceWithdrawAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(TotpQrPath, (HttpContext http) => ReplyAsync(http, logger, TotpQrAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(TotpRegisterPath, (HttpContext http) => ReplyAsync(http, logger, TotpRegisterAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(TotpUnbindPath, (HttpContext http) => ReplyAsync(http, logger, TotpUnbindAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(OtpSettingPath, (HttpContext http) => ReplyAsync(http, logger, OtpSettingAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        // The phone popup reads {success, msg} and nothing else, so a failure of the host answers in ITS shape, not this dialect's.
        app.MapPost(PhoneSendOtpPath, (HttpContext http) =>
                ReplyAsync(http, logger, PhoneSendOtpAsync(http, site, identity, http.RequestAborted), busyReply: PhoneBusy))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(PhoneVerifyOtpPath, (HttpContext http) =>
                ReplyAsync(http, logger, PhoneVerifyOtpAsync(http, site, identity, http.RequestAborted), busyReply: PhoneBusy))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(BetHistoryPath, (HttpContext http) => ReplyAsync(http, logger, BetHistoryAsync(http, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(HistorySettingPath, (HttpContext http) => ReplyAsync(http, logger, HistorySettingAsync(http, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(HistorySettingPath, (HttpContext http) => ReplyAsync(http, logger, HistorySettingSaveAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(JackpotHistoryPath, (HttpContext http) => ReplyAsync(http, logger, JackpotHistoryAsync(http, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(TopPath, (HttpContext http) => ReplyAsync(http, logger, TopAsync(http, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(RankingWinsPath + "/{gid}/{period}/win", (HttpContext http, string gid, string period) =>
                ReplyAsync(http, logger, RankingWinsAsync(http, identity, gid, period, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(RankingJackpotsPath + "/{gid}/{period}", (HttpContext http, string gid, string period) =>
                ReplyAsync(http, logger, RankingJackpotsAsync(http, identity, gid, period, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(InboxUserPath, (HttpContext http) => ReplyAsync(http, logger, InboxUserAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(InboxSystemPath, (HttpContext http) => ReplyAsync(http, logger, InboxSystemAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(InboxReadPath, (HttpContext http) => ReplyAsync(http, logger, InboxReadAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(InboxDeletePath, (HttpContext http) => ReplyAsync(http, logger, InboxDeleteAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(InboxCountPath, (HttpContext http) => ReplyAsync(http, logger, InboxCountAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(QuestListPath, (HttpContext http) => ReplyAsync(http, logger, QuestsAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(QuestCountPath, (HttpContext http) => ReplyAsync(http, logger, QuestsAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(QuestRewardPath, (HttpContext http) => ReplyAsync(http, logger, QuestRewardAsync(http, site, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(LoyaltyProfilePath, (HttpContext http) => ReplyAsync(http, logger, LoyaltyProfileAsync(http, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(LiveCasinoListPath, (HttpContext http) => ReplyAsync(http, logger, LiveCasinoAsync(http, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapGet(FaqPath + "{name}", (HttpContext http, string name) => FaqImage(http, name));
        app.MapGet(BannerPath + "{name}", (HttpContext http, string name) => BannerImageAsync(http, pictures, name, logger));
        app.MapGet(C5PlayerPath + "{name}", (HttpContext http, string name) => C5PlayerFile(http, name));
        app.MapGet(LiveTvPath + "{name}", (HttpContext http, string name) => LiveTvFile(http, name));
        LiveEndpoints.MapLiveVideo(app, logger);
        return app;
    }

    /// <summary>
    /// <c>auth_url</c>, with or without <c>?register=get-captcha</c> (one kind of captcha serves login and sign-up: PopupDangKy starts it once
    /// per node and hands the kind back to login when it closes). Always a new image: the captcha shows at every login (the owner, 13/12).
    /// The body — <c>{fg_id}</c>, or the session in <c>token</c> or <c>"x-token"</c> ([H] CaptchaManager.requestNewCaptcha) — is not
    /// read. Reply: [H] CaptchaManager reads <c>auth</c> and <c>c.{color, token, b64, message}</c>; T024/Captcha.ts shows
    /// <c>"data:image/jpg;base64," + b64</c>, which a browser decodes as the PNG it is, and puts <c>message</c> in the label above it
    /// — the puzzle's own words, which say whether all the symbols are wanted or only those of one colour
    /// (<see cref="CaptchaPuzzle"/>).
    /// </summary>
    private static async Task<object> IssueCaptchaAsync(HttpContext http, SimmsJsonSite site, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var services = http.RequestServices;
        var issued = await services.GetRequiredService<ICaptchaStore>().IssueAsync(ct);
        var image = CaptchaPainter.Png(issued.Puzzle, services.GetRequiredService<ICaptchaRandom>());
        return new CaptchaReply(1, new CaptchaImage(0, issued.Token, Convert.ToBase64String(image), issued.Puzzle.Message));
    }

    /// <summary>
    /// [H] PopupDangNhap.requestLogin: in this order — no captcha in the body (an automatic login with a saved password, before any image)
    /// ⇒ 400 + <c>auth: 1</c>; the captcha spent and wrong, or unknown, expired, spent ⇒ 203; then the password sign-in, whose refusal
    /// (wrong password, locked, maintenance…) is code 1 with its words. The captcha is spent before the password is tried: one image is one
    /// guess. An account whose authenticator asks at login answers 271 instead (§2.11, <see cref="OtpGate"/>), on which the client sends the
    /// whole login again with six digits — and with a NEW image it has not answered, having thrown the first one away on that reply
    /// (PopupDangNhap:516-523). A call carrying a code for an account that owes one is the one case where no image is demanded
    /// (<see cref="LoginOtpChallenges"/>).
    /// </summary>
    private static async Task<object> LoginAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (!http.Request.HasJsonContentType() || await ReadFormAsync(http, ct) is not { } form)
        {
            return Error(FailedCode, IdentityMessages.Unsupported);
        }

        var challenges = http.RequestServices.GetRequiredService<LoginOtpChallenges>();
        var carriesCode = !string.IsNullOrEmpty(form.OtpCode);
        if (!(carriesCode && challenges.Stands(form.Username))
            && await CaptchaRefusalAsync(http, form, ct) is { } refused)
        {
            return refused;
        }

        var store = http.RequestServices.GetRequiredService<PlayerTotpStore>();
        var signedIn = await identity.SignInAsync(form.Username ?? "", form.Password ?? "", ClientOf(http), OtpGate(store, challenges, form), ct);
        if (!signedIn.Succeeded)
        {
            if (signedIn.Error!.Failure is IdentityFailure.OtpRequired)
            {
                return new OtpChallengeReply(Fail, OtpRequiredCode, signedIn.Error.Message, TotpType);
            }

            // Any other refusal ends what this account was owed — a wrong password among them, so a challenge is worth exactly one
            // password guess, as a fresh image is.
            challenges.Close(form.Username);
            return Error(FailedCode, signedIn.Error.Message);
        }

        // The login opened: this account owes nothing any more.
        challenges.Close(form.Username);

        // The security tab lives on this: a page that loads reads the tab's state from the login reply, nowhere else. A read that fails
        // throws on, and the player is told the system is busy — never a login that quietly says "no authenticator".
        var otp = await store.ReadAsync(signedIn.Value!.PlayerId, ct);
        // The account popup reads its number from here too, and a read that fails throws on rather than saying "no number".
        var phone = await PhoneOfAsync(http, signedIn.Value!.PlayerId, ct);
        return SignedInReply(signedIn.Value!, otp, phone);
    }

    /// <summary>
    /// The second factor of this login attempt, asked once the password is proved right and before any login opens (§2.11). Null for an
    /// account with no authenticator, or one whose radio button is "never at login" — the code still guards whatever the other two
    /// switches guard. <c>ALLOW_LOGIN_OTHER_DEVICE</c> asks EVERY time: this wire stores no fingerprint of a device (§2.7), so "a device
    /// seen before" is not a thing this server can know, and a switch it cannot honour it honours the strict way.
    /// </summary>
    private static LoginOtpGate OtpGate(PlayerTotpStore store, LoginOtpChallenges challenges, SimmsJsonForm form) =>
        async (playerId, ct) =>
        {
            if (await store.ReadAsync(playerId, ct) is not { } state || state.LoginAsk is OtpLoginAsk.Never)
            {
                return null;
            }

            if (string.IsNullOrEmpty(form.OtpCode))
            {
                challenges.Open(form.Username);
                return new IdentityError(IdentityFailure.OtpRequired, OtpAsked);
            }

            // Counted before the code is read, and whether or not it turns out right: a flood of guesses is a flood either way.
            if (!await challenges.TryGuessAsync(playerId, ct))
            {
                return new IdentityError(IdentityFailure.Throttled, IdentityMessages.Throttled);
            }

            if (await store.SpendLoginCodeAsync(playerId, form.OtpCode, ct))
            {
                return null;
            }

            // Another try: the popup asks again, and this account goes on owing a code rather than an image.
            challenges.Open(form.Username);
            return new IdentityError(IdentityFailure.OtpRequired, OtpWrong);
        };

    /// <summary>
    /// [H] PopupDangKy.requestLogin, a JSON body without a Content-Type. The captcha as at login, spent first even while sign-up is closed
    /// (then the right answer is told sign-up is closed, a wrong one 203); then the per-address sign-up limit; then
    /// <see cref="IIdentityService.SignUpAsync"/> — the player, its ledger accounts and the sign-up grant in one transaction, as
    /// create-account does. The client's <c>fullname</c> (= <c>username</c>) and <c>avatar</c> are not read: the display name is the
    /// server's (<see cref="IDisplayNameSource"/>), drawn again when taken. <c>aff_id</c> is the invite code, as Sunwin's <c>affId</c>.
    /// Any refusal: the client toasts the message and asks a new image.
    /// </summary>
    private static async Task<object> RegisterAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await ReadFormAsync(http, ct) is not { } form)
        {
            return Error(FailedCode, IdentityMessages.Unsupported);
        }

        if (await CaptchaRefusalAsync(http, form, ct) is { } refused)
        {
            return refused;
        }

        var services = http.RequestServices;
        // Closed on the private sandbox (deploy/compose.yml): accounts are the worker's create-account's, which does not pass here.
        if (!services.GetRequiredService<IdentityOptions>().RegistrationOpen)
        {
            return Error(FailedCode, IdentityMessages.RegistrationClosed);
        }

        using (var lease = await services.GetRequiredService<SignupLimiter>().AcquireAsync(ClientAddress.PartitionOf(http), ct))
        {
            if (!lease.IsAcquired)
            {
                return Error(TooManyRequestsCode, IdentityMessages.TooManyRequests);
            }
        }

        var names = services.GetRequiredService<IDisplayNameSource>();
        for (var attempt = 1; attempt <= DisplayNameTries; attempt++)
        {
            var signedUp = await identity.SignUpAsync(
                new SignupRequest(form.Username ?? "", form.Password ?? "", names.Draw(), form.AffId, ClientOf(http)), ct);
            if (signedUp.Succeeded)
            {
                return SignedInReply(signedUp.Value!);
            }

            // About the name drawn, not about the request: another name is another try.
            if (signedUp.Error!.Failure is not (IdentityFailure.DisplayNameTaken or IdentityFailure.DisplayNameSameAsUsername))
            {
                return Error(FailedCode, signedUp.Error.Message);
            }
        }

        return Error(FailedCode, IdentityMessages.Busy);
    }

    /// <summary>
    /// <c>verify_token_url?token=&lt;session_id&gt;&amp;fg=…</c>, no header: at page load ([H] T592/LoadingScene.checkLoginWithSession_id) and
    /// whenever the card socket connects ([H] T643/WSCardGameHandle.ts). A live session ⇒ the login reply's <c>data</c>, with a new
    /// <c>token</c>; an ended or locked one ⇒ <c>{status: "FAIL", code: 401, message, data: []}</c> — the empty array sends the page to the
    /// login screen, and the socket's handler signs the player out. An outcome the server does not know (the database failed, the
    /// address's limit) is an HTTP 503, not an answer: WSCardGameHandle signs out on a reply without <c>data</c> as on an empty one, but does
    /// nothing on an HTTP error (onVerifyTokenError) — a moment of trouble must not end a live session. LoadingScene shows the login screen
    /// on either.
    /// </summary>
    private static async Task<object> VerifyAsync(HttpContext http, IIdentityService identity, CancellationToken ct)
    {
        var verified = await identity.VerifySessionAsync(http.Request.Query["token"].ToString(), ct);
        if (!verified.Succeeded)
        {
            return new VerifyRefusedReply(Fail, SessionEndedCode, verified.Error!.Message, []);
        }

        var session = verified.Value!;
        var (otps, switches) = OtpOf(await http.RequestServices.GetRequiredService<PlayerTotpStore>().ReadAsync(session.PlayerId, ct));
        var phone = await PhoneOfAsync(http, session.PlayerId, ct);
        return new SessionReply(Ok, OkCode, "", [new SessionData(
            session.SessionToken, session.Signature, session.WsToken, session.Username, session.DisplayName, AvatarOf(session.PlayerId, session.AvatarId),
            phone, otps, switches?.AllowLogin, switches?.AllowLoginOtherDevice, switches?.AllowWithdraw, switches?.AllowWithdrawSafe)]);
    }

    /// <summary>[H] T589/MiniGameNode.onWSCardLogOut: POST, empty body, the session in <c>X-TOKEN</c>; the reply is not read.</summary>
    private static async Task<object> LogoutAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        await identity.SignOutAsync(SessionOf(http), null, ct);
        return new StatusReply(Ok, OkCode, "");
    }

    /// <summary>
    /// [H] T592/LoadingScene.loginWithToken right after login, and the safe's popup: POST, empty body, <c>X-TOKEN</c>. The safe's balance in
    /// the ledger, read — nothing is written. The client reads <c>status</c> (always present: it calls <c>status.localeCompare</c>) and
    /// <c>data[0].extra_balance</c>, the coins in the safe, and the profile popup <c>data[0].main_balance</c> beside it
    /// (T627/PopupUserInfo.ts:367-368).
    /// </summary>
    private static async Task<object> SafeLoadAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        // Both in one read, and never a default on the money path (CLAUDE.md rule 20): the reader itself refuses a player holding one
        // account of the two, since sign-up opens the main account and the safe together.
        var balances = await http.RequestServices.GetRequiredService<ILedgerAccounts>().ReadPlayerBalancesAsync([session.PlayerId], ct);
        return balances is [var player]
            ? new SafeReply(Ok, OkCode, "", [new SafeBalances(player.Gold, player.Safe)])
            : throw new LedgerInvariantViolationException($"Player {session.PlayerId} has no ledger accounts: sign-up opens the main account and the safe together.");
    }

    /// <summary>
    /// Null when the captcha in the body was right — it is spent then; otherwise the reply. The answer and the token are never logged.
    /// No flag, fixed answer or test path skips this: a test reads the answer from its own database.
    /// </summary>
    private static Task<object?> CaptchaRefusalAsync(HttpContext http, SimmsJsonForm form, CancellationToken ct) =>
        CaptchaRefusalAsync(http, form.Token, form.Captcha, ct);

    /// <inheritdoc cref="CaptchaRefusalAsync(HttpContext, SimmsJsonForm, CancellationToken)"/>
    private static async Task<object?> CaptchaRefusalAsync(HttpContext http, string? token, string? captcha, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(captcha))
        {
            return new CaptchaRequiredReply(Fail, CaptchaRequiredCode, CaptchaRequired, 1);
        }

        return await http.RequestServices.GetRequiredService<ICaptchaStore>().ConsumeAsync(token, captcha, ct)
            ? null
            : Error(CaptchaWrongCode, CaptchaWrong);
    }

    /// <param name="otp">The player's authenticator, or null when it has none — a sign-up never has one.</param>
    /// <param name="phone">The number it activated, in its local form, or null for none — a sign-up never has one either.</param>
    private static SessionReply SignedInReply(SignedIn signedIn, OtpState? otp = null, string? phone = null)
    {
        var tokens = signedIn.Tokens;
        var (otps, switches) = OtpOf(otp);
        return new SessionReply(Ok, OkCode, "", [new SessionData(
            tokens.RefreshToken, tokens.Signature, tokens.WsToken, signedIn.Username, signedIn.DisplayName, AvatarOf(signedIn.PlayerId, signedIn.AvatarId),
            phone, otps, switches?.AllowLogin, switches?.AllowLoginOtherDevice, switches?.AllowWithdraw, switches?.AllowWithdrawSafe)]);
    }

    /// <summary>
    /// The <c>avatar</c> of a login or session-check reply: the frame the player picked, else the one its id gives — the face every table
    /// draws it with. Never left out: the page puts "Avatar0" on whoever comes to the lobby (LoadingScene.ts:1034) and keeps it unless a
    /// reply names another (:460, PopupDangNhap.ts:662-664); cmd 100's <c>a</c> counts only while it has none (T070/BaseScene.ts:319-328).
    /// </summary>
    private static string AvatarOf(long playerId, short? avatarId) => AvatarNames.Of(AvatarNames.IdFor(playerId, avatarId));

    private static StatusReply Error(int code, string message) => new(Fail, code, message);

    private static StatusReply ForeignOrigin => Error(ForeignOriginCode, IdentityMessages.Unsupported);

    private static string? SessionOf(HttpContext http) => http.Request.Headers[SessionHeader].ToString() is { Length: > 0 } session ? session : null;

    /// <summary>The device is not kept: <c>fg</c> is a fingerprint, and the server needs none.</summary>
    private static ClientInfo ClientOf(HttpContext http) =>
        new(null, null, http.Connection.RemoteIpAddress, http.Request.Headers.UserAgent.ToString());

    /// <param name="pending">The command, already running: an async method reports even its first exception through it.</param>
    /// <param name="unknownStatus">The HTTP status of a failure the server cannot answer: 200 (a "busy" toast), or the session check's 503.</param>
    /// <param name="busyReply">
    /// What to answer when the call itself failed, for a command whose reply is not this dialect's <c>{status, code, message}</c>
    /// (the phone popup's <c>{success, msg}</c>): null means the usual one.
    /// </param>
    private static async Task ReplyAsync(
        HttpContext http, ILogger logger, Task<object> pending, int unknownStatus = StatusCodes.Status200OK, object? busyReply = null)
    {
        object reply;
        var status = StatusCodes.Status200OK;
        try
        {
            reply = await pending;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            SimmsJsonRestLog.CommandFailed(logger, ex);
            reply = busyReply ?? Error(FailedCode, IdentityMessages.Busy);
            status = unknownStatus;
        }

        await WriteAsync(http, reply, http.RequestAborted, status);
    }

    /// <summary>The login or sign-up body, at most <see cref="MaxBodyBytes"/>; null when it is not a JSON object of the expected types.</summary>
    private static Task<SimmsJsonForm?> ReadFormAsync(HttpContext http, CancellationToken ct) => ReadJsonAsync<SimmsJsonForm>(http, ct);

    /// <summary>A JSON body, at most <see cref="MaxBodyBytes"/>; null when it is not a JSON object of the expected types.</summary>
    private static async Task<T?> ReadJsonAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        if (http.Request.ContentLength is > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            using var body = new MemoryStream();
            var buffer = new byte[4096];
            int read;
            while ((read = await http.Request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (body.Length + read > MaxBodyBytes)
                {
                    return null;
                }

                body.Write(buffer, 0, read);
            }

            return JsonSerializer.Deserialize<T>(body.GetBuffer().AsSpan(0, (int)body.Length), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task WriteProfileAsync(HttpContext http, SimmsJsonProfiles profiles, string path)
    {
        var profile = await profiles.ReadAsync(path, http.RequestAborted);
        var response = http.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await response.Body.WriteAsync(profile, http.RequestAborted);
    }

    private static Task WriteAsync(HttpContext http, object reply, CancellationToken ct, int status = StatusCodes.Status200OK)
    {
        var response = http.Response;
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        return JsonSerializer.SerializeAsync(response.Body, reply, reply.GetType(), Json, ct);
    }

    private static partial class SimmsJsonRestLog
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A generation-B REST call failed; the player was told the system is busy")]
        public static partial void CommandFailed(ILogger logger, Exception exception);
    }
}

/// <summary>The portal's origin, for the CSRF check; its profiles: <see cref="SimmsJsonProfiles"/>.</summary>
internal sealed record SimmsJsonSite(PublicOrigin Origin)
{
    /// <summary>A request whose <c>Origin</c> is present and not the portal's: a browser always sends it on a cross-site POST.</summary>
    public bool IsForeign(HttpContext http) =>
        http.Request.Headers.Origin is { Count: > 0 } sent && !string.Equals(sent.ToString(), Origin.Value, StringComparison.Ordinal);
}

using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;

namespace Platform.Api.Identity;

/// <summary>
/// services.id: <c>GET /id?command=…</c> and <c>POST /id</c> with a JSON body carrying <c>command</c>. Every reply is
/// HTTP 200 with <see cref="IdReply{T}"/>, errors included: the client reads the body's status, and its generic
/// handling of an HTTP error would hide the message. Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
public static partial class IdentityEndpoints
{
    public const string Path = "/id";

    private const string AddressPolicy = "identity-address";
    private const int MaxBodyBytes = 16 * 1024;

    // No naming policy: wire names come from the [JsonPropertyName] attributes alone.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    public static WebApplicationBuilder AddIdentityEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddPlatformIdentity(builder.Configuration);
        builder.Services.AddSingleton<SignupLimiter>();
        builder.Services.AddRateLimiter(options =>
        {
            // Per client address. Generous on purpose: Vietnamese mobile carriers put many players behind one address
            // (carrier-grade NAT). Password guessing per account is SignInThrottle's job.
            options.AddPolicy(AddressPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                AddressOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            // Still HTTP 200 with a message: the client shows data.message, but only a generic error for an HTTP 429.
            options.OnRejected = (context, cancellationToken) =>
                new ValueTask(WriteAsync(context.HttpContext, Error(IdentityMessages.TooManyRequests), cancellationToken));
        });
        return builder;
    }

    public static WebApplication MapIdentityEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseRateLimiter();
        var identity = app.Services.GetRequiredService<IIdentityService>();
        var time = app.Services.GetRequiredService<TimeProvider>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(IdentityEndpoints).FullName!);

        app.MapGet(Path, (HttpContext http) => ReplyAsync(http, logger, GetAsync(http, identity, time, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        app.MapPost(Path, (HttpContext http) => ReplyAsync(http, logger, PostAsync(http, identity, http.RequestAborted)))
            .RequireRateLimiting(AddressPolicy);
        return app;
    }

    private static async Task<object> GetAsync(HttpContext http, IIdentityService identity, TimeProvider time, CancellationToken ct)
    {
        switch (http.Request.Query["command"].ToString())
        {
            case "getTime":
                // LP:262 and LVC:937: data.message is the server time in milliseconds, as a string.
                var now = time.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
                return new IdReply<MessageData>(0, new MessageData(now));

            case "refreshToken":
                // GHN:353-361: GET ?command=refreshToken&refreshToken=<token>; only data.accessToken is read. Never 500.
                var refreshed = await identity.RefreshAccessTokenAsync(http.Request.Query["refreshToken"].ToString(), ct);
                return refreshed.Succeeded ? new IdReply<AccessTokenData>(0, new AccessTokenData(refreshed.Value!)) : Error(refreshed.Error!);

            case "getAvatars":
                // ChangeAvatarPopup.ts:66-99: the catalog of 20 avatars, status and items at the top level. The same for everyone — the
                // popup highlights the player's own choice from its local state — so it needs no token.
                return new AvatarsReply(0, [.. Platform.Core.Identity.AvatarUrls.All.Select(a => new AvatarItem(a.Id, a.Url))]);

            case "updateAvatar":
                // ChangeAvatarPopup.ts:80-85: GET ?command=updateAvatar&id=N, the access token in Authorization (GameHTTPNetwork.sendGET).
                // The client reads only status == 0.
                if (!short.TryParse(http.Request.Query["id"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var avatarId)
                    || avatarId is < 1 or > Platform.Core.Identity.AvatarUrls.Count)
                {
                    return new StatusReply(1);
                }

                var chooser = await identity.AuthenticateAccessTokenAsync(http.Request.Headers.Authorization.ToString(), ct);
                return chooser is not null && await identity.SetAvatarAsync(chooser.PlayerId, avatarId, ct)
                    ? new StatusReply(0)
                    : new StatusReply(1);

            default:
                return Error(IdentityMessages.Unsupported);
        }
    }

    private static async Task<object> PostAsync(HttpContext http, IIdentityService identity, CancellationToken ct)
    {
        // A JSON body only. A page of another site can POST text/plain or a form without asking first (a "simple" request,
        // no CORS preflight): every command ran from its visitors' browsers and addresses — sign-ups farmed past the
        // per-address limit, under the page's referral code (review P4.6 round 4). application/json needs a preflight, which
        // this server never grants; every POST of the client to /id sends it (AuthenHandler.postToId, GameHTTPNetwork).
        if (!http.Request.HasJsonContentType() || await ReadRequestAsync(http, ct) is not { } request)
        {
            return Error(IdentityMessages.Unsupported);
        }

        switch (request.Command)
        {
            case "login":
                // Client patch #1 (AH.doLogin): what LP:281-295 collects.
                return Login(await identity.SignInAsync(request.Username ?? "", request.Password ?? "", ClientOf(http, request), ct));

            case "register":
                // Client patch #1 (AH.doRegister): what RP:498-546 collects. alsoLogin is always true there (RP:515).
                // Closed on the private sandbox: no new account from outside; the owner's accounts are provisioned by the
                // worker's create-account command, which does not pass here (IdentityOptions.RegistrationOpen).
                if (!http.RequestServices.GetRequiredService<IdentityOptions>().RegistrationOpen)
                {
                    return Error(IdentityMessages.RegistrationClosed);
                }

                if (!await AcquireSignupPermitAsync(http, ct))
                {
                    return Error(IdentityMessages.TooManyRequests);
                }

                return Login(await identity.SignUpAsync(
                    new SignupRequest(request.Username ?? "", request.Password ?? "", request.DisplayName ?? "", request.AffId, ClientOf(http, request)),
                    ct));

            case "loginToken":
                // LVC:851-862 (tab back) and LVC:956-968 (page load): only the refresh token matters.
                return Login(await identity.ResumeAsync(request.RefreshToken ?? "", ct));

            case "checkUserByUsernameOnWeb":
                // RP:206-245: status 0 = free; anything else = toast of data.message. Never 500 (RP:232: no icon at all).
                var check = await identity.CheckUsernameAsync(request.Username ?? "", ct);
                return check.Succeeded ? new IdReply<EmptyData>(0, new EmptyData()) : Error(check.Error!);

            case "logout":
                // Client patch #1 (ProfilesPopup logout): the refresh token in the body, the access token in the header.
                await identity.SignOutAsync(request.RefreshToken, http.Request.Headers.Authorization.ToString(), ct);
                return new IdReply<EmptyData>(0, new EmptyData());

            case "registerEmail":
                // ActiveEmailPopup.ts:44-57: {command, email}, the access token in Authorization (GameHTTPNetwork.sendPOST); status 0 toasts
                // data.message. Kept as typed, no code (the owner, 2026-11-25): client patch #64 skips the email OTP popup on status 0
                // and shows StringUtils.maskEmail of it. verifyEmail / sendEmailOTP stay unsupported. The address is never logged.
                if (EmailAddresses.Normalize(request.Email) is not { } email)
                {
                    return Error(IdentityMessages.InvalidEmail);
                }

                var owner = await identity.AuthenticateAccessTokenAsync(http.Request.Headers.Authorization.ToString(), ct);
                if (owner is null)
                {
                    return Error(IdentityMessages.EmailNeedsLogin);
                }

                return await identity.SetEmailAsync(owner.PlayerId, email, ct)
                    ? new IdReply<MessageData>(0, new MessageData(IdentityMessages.EmailSaved))
                    : Error(IdentityMessages.Unsupported);

            default:
                return Error(IdentityMessages.Unsupported);
        }
    }

    private static object Login(IdentityResult<SignedIn> result)
    {
        if (!result.Succeeded)
        {
            return Error(result.Error!);
        }

        var signedIn = result.Value!;
        var tokens = signedIn.Tokens;
        return new IdReply<LoginData>(0, new LoginData(
            tokens.Signature,
            tokens.AccessToken,
            tokens.RefreshToken,
            tokens.WsToken,
            new LoginInfo(signedIn.Username, signedIn.DisplayName)));
    }

    private static IdReply<MessageData> Error(IdentityError error) => new(StatusOf(error.Failure), new MessageData(error.Message));

    /// <summary>
    /// 404 shows a modal (LP:490-503; LVC:1428-1441): a locked account, which a toast would understate, and a site in maintenance
    /// (V561), with the hour it ends. Never an HTTP 503 for it: the web sign-in (getTime through GameHTTPNetwork.sendSimpleGET, then
    /// AuthenHandler) turns any HTTP error into its generic "an error occurred" modal (GameHTTPNetwork.ts:44-58, AuthenHandler.ts:41-43,
    /// LoginPopup.ts:302-312, 334-350), and the client's own maintenance words come only on GameHTTPNetwork's other calls, which then call
    /// no callback at all (GameHTTPNetwork.ts:130-411). 401: the login has ended — client patch #1 forgets its tokens on it, and only on it
    /// (a "busy" answer must not sign anyone out). Everything else is 1: a toast of the message.
    /// </summary>
    private static int StatusOf(IdentityFailure failure) => failure switch
    {
        IdentityFailure.Locked or IdentityFailure.Maintenance => 404,
        IdentityFailure.SessionEnded => 401,
        _ => 1,
    };

    private static IdReply<MessageData> Error(string message) => new(1, new MessageData(message));

    /// <param name="pending">The command, already running: an async method reports even its first exception through it.</param>
    private static async Task ReplyAsync(HttpContext http, ILogger logger, Task<object> pending)
    {
        object reply;
        try
        {
            reply = await pending;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            // Never a 500 from /id (see IdReply): logged loudly, shown to the player as "busy, try again".
            Log.CommandFailed(logger, ex);
            reply = Error(IdentityMessages.Busy);
        }

        await WriteAsync(http, reply, http.RequestAborted);
    }

    private static async Task<IdRequest?> ReadRequestAsync(HttpContext http, CancellationToken ct)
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

            return JsonSerializer.Deserialize<IdRequest>(body.GetBuffer().AsSpan(0, (int)body.Length), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<bool> AcquireSignupPermitAsync(HttpContext http, CancellationToken ct)
    {
        var limiter = http.RequestServices.GetRequiredService<SignupLimiter>();
        using var lease = await limiter.AcquireAsync(AddressOf(http), ct);
        return lease.IsAcquired;
    }

    /// <summary>Sign-ups per client address — farming accounts — on top of the per-address request limit.</summary>
    private sealed class SignupLimiter : IDisposable
    {
        private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
            RateLimitPartition.GetFixedWindowLimiter(
                address,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

        public ValueTask<RateLimitLease> AcquireAsync(string address, CancellationToken ct) => _limiter.AcquireAsync(address, 1, ct);

        public void Dispose() => _limiter.Dispose();
    }

    private static ClientInfo ClientOf(HttpContext http, IdRequest request) =>
        new(request.DeviceId, request.PlatformId, http.Connection.RemoteIpAddress, http.Request.Headers.UserAgent.ToString());

    private static string AddressOf(HttpContext http) => ClientAddress.PartitionOf(http);

    private static Task WriteAsync(HttpContext http, object reply, CancellationToken ct)
    {
        var response = http.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        return JsonSerializer.SerializeAsync(response.Body, reply, reply.GetType(), Json, ct);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "An /id command failed; the player was told the system is busy")]
        public static partial void CommandFailed(ILogger logger, Exception exception);
    }
}

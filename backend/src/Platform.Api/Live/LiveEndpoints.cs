using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Primitives;
using Platform.Api.ClientConfig;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Api.Live;

/// <summary>
/// The REST of the C5 live pages (docs/THIET-KE-LIVE.md §6.2, C3b step 2) — what a page asks around its two sockets, every name as
/// the three families read it (Bầu Cua and Xóc Đĩa <c>C5BCL*</c>/<c>C5XDL*</c>, Sicbo and Baccarat <c>C5SBL*</c>, Rồng Hổ and Tài
/// Xỉu JP <c>C5_RHL*</c>/<c>C5TXJP*</c>):
/// <list type="bullet">
/// <item>its CONFIG, anonymous: a page asks for it before it has any token, and sends none (<c>C5SBL_BaseHttpNetwork.ts:32-49</c>);</item>
/// <item>its agent ticket (<c>get-token</c>) and the balance it shows, with the lobby's access token raw in <c>Authorization</c>
/// (<c>C5BCLHttpNetworkHandler.ts:75</c>, <c>C5SBL_BaseHttpNetwork.ts:77</c>, <c>C5_RHLBaseHttpNetwork.ts:75</c>; the bundles are
/// patched to take the lobby's tokens, Q10 = B) — status 500 for an ended session, on which every family refreshes its access token
/// and asks again (<c>C5BCLHttpNetworkHandler.ts:58-61</c>, <c>C5SBL_BaseHttpNetwork.ts:60-63</c>);</item>
/// <item>the ranking, anonymous and empty: status 0 AND code 0 (the Rồng Hổ family reads code, <c>C5_RHLViewController.ts:281-292</c>),
/// data a list (<c>C5_RHLRankViewController.ts:153-178</c>, <c>C5SBL_RankView.ts:53-58</c>, <c>C5BCLRankPopup.ts:141-154</c>).</item>
/// </list>
/// </summary>
public static partial class LiveEndpoints
{
    /// <summary>SPORT_DOMAIN_URL: the page adds <c>?command=get-token</c> after it, its slash or not (<c>C5BCLConfig.ts:57-59</c>).</summary>
    public const string SportPath = "/gw/live/sport";

    /// <summary>A bundle's CONFIG_URL: this, a slash, the bundle's name; the page adds <c>?t=</c> (<c>C5SBL_Initor.ts:36-38</c>).</summary>
    public const string ConfigPath = "/gw/live/c5/config";

    public const string RefreshMoneyPath = "/api100/gameapi/public/user/refresh-money";

    public const string RankingPath = "/api100/gameapi/public/ranking";

    /// <summary>The game socket of the game host (C3b step 3), reached through Caddy's <c>/ws/*</c>.</summary>
    public const string GameSocketPath = C5Paths.GameSocket;

    /// <summary>The chat socket of the game host (C3b step 4).</summary>
    public const string ChatSocketPath = C5Paths.ChatSocket;

    /// <summary>A C5 table's video ticket (C3a.2, LiveEndpoints.Video.cs).</summary>
    public const string StreamTokenPath = "/gw/live/c5/stream-token";

    private const string GetToken = "get-token";

    private static readonly byte[] EmptyRanking = JsonSerializer.SerializeToUtf8Bytes(new RankingReply(0, 0, []));

    public static WebApplicationBuilder AddLiveEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<LiveAgentTickets>();
        builder.Services.AddSingleton<IC5BundleCatalog, C5BundleCatalog>();
        builder.Services.AddLiveTokenVault();
        return builder;
    }

    public static WebApplication MapLiveEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var identity = app.Services.GetRequiredService<IIdentityService>();
        var tickets = app.Services.GetRequiredService<LiveAgentTickets>();
        var accounts = app.Services.GetRequiredService<ILedgerAccounts>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LiveEndpoints));
        // Every bundle's CONFIG made once, here: the origin is the host's, the keys are code. Two bundles of one name, or a CONFIG that
        // cannot come through atob, stop the host at startup.
        var configs = ConfigsOf(
            app.Services.GetRequiredService<IC5BundleCatalog>(), UrlsOn(PublicOrigin.Parse(app.Configuration[PublicOrigin.ConfigurationKey])));

        // The answers are built outside the route handlers, as in LobbyEndpoints (ASP0016).
        app.MapGet(SportPath, (HttpContext http) => LobbyEndpoints.AuthenticatedAsync(http, identity, logger, SportAnswer(http, tickets)));
        app.MapGet(RefreshMoneyPath, (HttpContext http) => LobbyEndpoints.AuthenticatedAsync(http, identity, logger, BalanceAnswer(http, accounts)));
        app.MapGet(ConfigPath + "/{bundle}", (HttpContext http, string bundle) => ConfigAsync(http, configs, bundle));
        app.MapGet(RankingPath, (HttpContext http) => RankingAsync(http));
        MapLiveVideo(app, identity, logger);
        return app;
    }

    /// <summary>The URLs the core serves the C5 pages on, on <paramref name="origin"/>.</summary>
    public static C5Urls UrlsOn(PublicOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);

        return new C5Urls(
            ApiDomain: origin.Https("/"),
            SportDomain: origin.Https(SportPath + "/"),
            RefreshMoney: origin.Https(RefreshMoneyPath),
            Ranking: origin.Https(RankingPath + "?gameId="),
            GameSocket: origin.Wss(GameSocketPath),
            ChatSocket: origin.Wss(ChatSocketPath),
            StreamToken: origin.Https(StreamTokenPath));
    }

    /// <summary>
    /// Each bundle's CONFIG as it is answered: the base64 of its JSON, every character past ASCII written <c>\uXXXX</c> (the default
    /// encoder). A page decodes it with <c>atob</c>, which gives every byte as one character (<c>C5SBL_BaseHttpNetwork.ts:36</c>):
    /// the UTF-8 bytes of a Vietnamese letter would come out garbled, its <c>\uXXXX</c> comes through JSON.parse whole.
    /// </summary>
    /// <exception cref="InvalidOperationException">A CONFIG that is not ASCII once written.</exception>
    /// <exception cref="ArgumentException">Two bundles of one name.</exception>
    public static FrozenDictionary<string, string> ConfigsOf(IC5BundleCatalog catalog, C5Urls urls) =>
        catalog.All.ToFrozenDictionary(
            bundle => bundle.Bundle,
            bundle =>
            {
                var json = bundle.Keys(urls).ToJsonString();
                return Ascii.IsValid(json)
                    ? Convert.ToBase64String(Encoding.ASCII.GetBytes(json))
                    : throw new InvalidOperationException($"The CONFIG of the C5 bundle '{bundle.Bundle}' is not ASCII once written: atob would garble it.");
            },
            StringComparer.Ordinal);

    private static Func<Session, Task<object>> SportAnswer(HttpContext http, LiveAgentTickets tickets) => async session =>
    {
        if (!StringValues.Equals(http.Request.Query["command"], GetToken))
        {
            return new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(1, new LobbyEndpoints.MessageData(IdentityMessages.Unsupported));
        }

        // Null: the login ended between the check of its access token and its ticket — answered as an ended session is.
        return await tickets.IssueAsync(session.LoginId, http.RequestAborted).ConfigureAwait(false) is { } ticket
            ? new LobbyEndpoints.Reply<TokenData>(0, new TokenData(ticket))
            : new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(500, new LobbyEndpoints.MessageData(IdentityMessages.SessionEnded));
    };

    private static Func<Session, Task<object>> BalanceAnswer(HttpContext http, ILedgerAccounts accounts) => async session =>
    {
        // For display only (ILedgerAccounts.FindBalanceAsync): the page shows it, nothing is decided on it. A player signed in with no
        // main account is a broken invariant — sign-up opens it with the player: never a balance of 0 for it (CLAUDE.md §3.2 rule 20),
        // an answer that could not be made (HTTP 503).
        var balance = await accounts.FindBalanceAsync(AccountKind.PlayerMain, session.PlayerId, http.RequestAborted).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Player {session.PlayerId} is signed in with no main account.");
        return new LobbyEndpoints.Reply<BalanceData>(0, new BalanceData(balance));
    };

    private static async Task ConfigAsync(HttpContext http, FrozenDictionary<string, string> configs, string bundle)
    {
        var response = http.Response;
        response.Headers.CacheControl = "no-store";
        if (!configs.TryGetValue(bundle, out var config))
        {
            // Nothing in the body: a page decodes what it gets before it reads the status (C5SBL_BaseHttpNetwork.ts:35-38), and an
            // empty body is the one it leaves alone.
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        response.ContentType = "text/plain; charset=utf-8";
        await response.WriteAsync(config, http.RequestAborted).ConfigureAwait(false);
    }

    private static Task RankingAsync(HttpContext http)
    {
        var response = http.Response;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        return response.Body.WriteAsync(EmptyRanking, http.RequestAborted).AsTask();
    }

    private sealed record TokenData([property: JsonPropertyName("token")] string Token);

    private sealed record BalanceData([property: JsonPropertyName("balance")] long Balance);

    private sealed record RankingReply(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("data")] IReadOnlyList<object> Data);
}

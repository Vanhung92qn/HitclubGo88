using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313 on a generation-B host (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W1–W2, step V1): the page's only token is the lobby's socket signature
/// — its <c>token</c> header, its <c>token</c> query, its socket's <c>?token=</c> — read as the card socket reads it; one that stands for no live
/// login (unknown, ended, or Sunwin's agent ticket) is a 401, on the socket before the upgrade; one that could not be read is a 500, never the 503
/// the page reads as maintenance. On either wire the provider's player page is sent the page's query without its token. And a host whose portal
/// layer registered no Volta wire does not start.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>A signature the identity below cannot read: the database did not answer.</summary>
    private const string UnreadableSignature = "sg_unreadable";

    [Fact]
    public async Task A_generation_b_volta_page_is_its_lobby_signature_s_player_nobody_s_is_a_401_and_an_unread_one_a_500()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<PostgresIdentityService>();
                services.AddSingleton<IIdentityService>(provider => new UnreadableOnce(provider.GetRequiredService<PostgresIdentityService>()));
            });
        var player = await host.SignUpAsync("voltagenb1", "voltagenbshow1");
        var signature = player.Tokens.Signature;
        using var http = host.Server.CreateClient();

        // The signature in the header, in the query, on the socket: the player.
        Assert.Equal("voltagenbshow1", JsonNode.Parse(await GetWithTokenAsync(http, "/volta/user/getUserByToken", signature))!["cust_login"]!.GetValue<string>());
        Assert.Equal("voltagenbshow1", JsonNode.Parse(await http.GetStringAsync($"/volta/user/getBalanceUser?token={signature}", Ct))!["cust_login"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/volta/statistics/player?eventId=1", signature)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/volta/bet/groupReporting?check-total=true&index=0&size=5", signature)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/bet/getStatusByTicketId?ticketId=x", signature)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendWithTokenAsync(http, HttpMethod.Post, "/volta/volta/place-bet", signature, new { selectionId = "1a", stake = 1000 })).StatusCode);
        using (var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={signature}"), Ct))
        {
            Assert.Contains("\"current\"", await ReceiveVoltaRawAsync(page, text => text.Contains("\"current\"", StringComparison.Ordinal)), StringComparison.Ordinal);
        }

        // Nobody's: a signature unknown, Sunwin's agent ticket of the same login, none — 401 on every route, and on the socket before its upgrade.
        var ticket = await TicketOfAsync(host, player);
        foreach (var nobody in new[] { "sg_junk", ticket, "" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/user/getUserByToken", nobody)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"/volta/user/getBalanceUser?token={nobody}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/volta/statistics/player?eventId=1", nobody)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/volta/bet/groupReporting?index=0&size=5", nobody)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/bet/getStatusByTicketId?ticketId=x", nobody)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Post, "/volta/volta/place-bet", nobody, new { selectionId = "1a", stake = 1000 })).StatusCode);
            var refused = await Assert.ThrowsAnyAsync<Exception>(() =>
                host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={nobody}"), Ct));
            Assert.Contains("401", refused.Message, StringComparison.Ordinal);
        }

        // A signature that could not be read (the database did not answer): 500 — the page says "an error", and stays; a 503 would be the
        // maintenance that sends it to the lobby (T753/VoGameHTTPManager.ts:151-169). A REST call throws it, the server writes the exception's
        // status; the socket is told it before the upgrade.
        Assert.Equal(HttpStatusCode.InternalServerError, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/user/getUserByToken", UnreadableSignature)).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await SendWithTokenAsync(http, HttpMethod.Post, "/volta/volta/place-bet", UnreadableSignature, new { selectionId = "1a", stake = 1000 })).StatusCode);
        var unreadSocket = await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={UnreadableSignature}"), Ct));
        Assert.Contains("500", unreadSocket.Message, StringComparison.Ordinal);

        // A login that ended: nobody's.
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, player.Tokens.AccessToken, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(http, HttpMethod.Get, "/volta/user/getUserByToken", signature)).StatusCode);
        var ended = await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={signature}"), Ct));
        Assert.Contains("401", ended.Message, StringComparison.Ordinal);

        // The provider's player page: the page's query, its token left out.
        await new VoltaMatchStore(host.Db.App).RecordFrameAsync(Volta, "https://player.example", Ct);
        await EventuallyAsync(async () => (await http.GetAsync("/volta/player/?link=x", Ct)).StatusCode == HttpStatusCode.Redirect);
        using var sent = await http.GetAsync($"/volta/player/?link=x&skip=&sound=on&token={signature}", Ct);
        Assert.Equal("https://player.example/?link=x&skip=&sound=on", sent.Headers.Location!.ToString());
    }

    /// <summary>
    /// The provider's player page is sent the page's query as the page wrote it — its order, its escapes — but its token, however it is
    /// written: who the player is on this host is nothing the provider is told (Sunwin's host, which sent it on before step V1).
    /// </summary>
    [Fact]
    public async Task A_volta_player_page_is_sent_the_page_s_query_without_its_token()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        await new VoltaMatchStore(host.Db.App).RecordFrameAsync(Volta, "https://player.example/", Ct);
        using var http = host.Server.CreateClient();
        await EventuallyAsync(async () => (await http.GetAsync("/volta/player/?link=x", Ct)).StatusCode == HttpStatusCode.Redirect);

        var sent = new Dictionary<string, string>
        {
            ["/volta/player/?link=https%3A%2F%2Fclip.example%2F1.m3u8&token=abc&sound=on&skip=3"] = "https://player.example/?link=https%3A%2F%2Fclip.example%2F1.m3u8&sound=on&skip=3",
            ["/volta/player/?TOKEN=abc&link=x&t%6Fken=d&token&tokens=e"] = "https://player.example/?link=x&tokens=e",
            ["/volta/player/?token=abc"] = "https://player.example/",
            ["/volta/player/?link=x&sound=on&skip=3"] = "https://player.example/?link=x&sound=on&skip=3",
            ["/volta/player/"] = "https://player.example/",
        };
        foreach (var (asked, location) in sent)
        {
            using var response = await http.GetAsync(asked, Ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(location, response.Headers.Location!.ToString());
        }
    }

    /// <summary>A host whose portal layer registered no Volta wire does not start: no 313 page is ever answered on a wire it does not speak.</summary>
    [Fact]
    public async Task A_host_without_a_volta_wire_does_not_start()
    {
        var host = await HostAsync(services: services => services.RemoveAll<IVoltaClassicWire>());
        try
        {
            var refused = Assert.ThrowsAny<Exception>(() => host.Services);
            Assert.Contains(nameof(IVoltaClassicWire), refused.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    private static async Task<string> GetWithTokenAsync(HttpClient http, string path, string token)
    {
        using var response = await SendWithTokenAsync(http, HttpMethod.Get, path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A call as the page makes it: its token in the <c>token</c> header (T753/VoGameHTTPManager.ts:195-198, 283-289); none when empty.</summary>
    private static Task<HttpResponseMessage> SendWithTokenAsync(HttpClient http, HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (token.Length > 0)
        {
            request.Headers.Add("token", token);
        }

        return http.SendAsync(request, Ct);
    }

    /// <summary>The host's identity, but <see cref="UnreadableSignature"/> is a signature the database did not answer for.</summary>
    private sealed class UnreadableOnce(PostgresIdentityService identity) : IIdentityService
    {
        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) =>
            signature == UnreadableSignature
                ? throw new TimeoutException("The database did not answer (the test's).")
                : identity.AuthenticateSocketAsync(signature, cancellationToken);

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => identity.SignUpAsync(request, cancellationToken);

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) =>
            identity.ProvisionBotAsync(username, displayName, cancellationToken);

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            identity.SignInAsync(username, password, client, cancellationToken);

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => identity.ResumeAsync(refreshToken, cancellationToken);

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) =>
            identity.RefreshAccessTokenAsync(refreshToken, cancellationToken);

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) =>
            identity.SignOutAsync(refreshToken, accessToken, cancellationToken);

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => identity.CheckUsernameAsync(username, cancellationToken);

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) =>
            identity.AuthenticateAccessTokenAsync(accessToken, cancellationToken);

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => identity.IsKnownHandleAsync(handle, cancellationToken);

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => identity.WhyLoginEndedAsync(signature, cancellationToken);

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            identity.CheckLoginsAsync(loginIds, cancellationToken);

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => identity.IssueAccessTokenAsync(loginId, cancellationToken);

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => identity.TouchLoginsAsync(loginIds, cancellationToken);
    }
}

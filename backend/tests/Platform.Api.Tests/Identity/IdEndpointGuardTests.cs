using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;

namespace Platform.Api.Tests.Identity;

/// <summary>
/// What stands in front of the identity service on services.id (docs/HOP-DONG-DANG-NHAP.md): a JSON body only, 120
/// requests a minute and 30 sign-ups an hour per client address, every refusal an HTTP 200 whose body the client shows
/// (review P4.6 round 4: none of it was pinned).
/// </summary>
public sealed class IdEndpointGuardTests
{
    private const string Register = """{"command":"register","username":"farmed001","password":"secret123","displayName":"farmedshow1","affId":"attackr2"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/plain;charset=UTF-8")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    [InlineData("")]
    public async Task A_post_another_site_could_send_without_asking_first_runs_no_command(string contentType)
    {
        // Review P4.6 round 4 (B4-2): any body was read as JSON. A page of another site POSTed text/plain — a "simple"
        // request, no CORS preflight — and each visitor's browser registered an account of the page's choosing, from the
        // visitor's address, past the per-address sign-up limit.
        var identity = new CountingIdentity();
        await using var api = Api(identity);
        using var client = api.CreateClient();
        using var content = new StringContent(Register);
        content.Headers.ContentType = contentType.Length == 0 ? null : MediaTypeHeaderValue.Parse(contentType);

        var reply = await PostAsync(client, content, "203.0.113.30");

        Assert.Equal((1, IdentityMessages.Unsupported), reply);
        Assert.Equal(0, identity.SignUps);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    public async Task A_json_post_runs_its_command(string contentType)
    {
        var identity = new CountingIdentity();
        await using var api = Api(identity);
        using var client = api.CreateClient();
        using var content = new StringContent(Register);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);

        var reply = await PostAsync(client, content, "203.0.113.31");

        Assert.Equal((1, IdentityMessages.UsernameTaken), reply);
        Assert.Equal(1, identity.SignUps);
    }

    [Fact]
    public async Task An_address_past_120_requests_a_minute_is_told_so_in_an_http_200_and_another_address_is_not()
    {
        await using var api = Api(new CountingIdentity());
        using var client = api.CreateClient();
        for (var i = 0; i < 120; i++)
        {
            Assert.Equal(0, (await GetTimeAsync(client, "203.0.113.10")).Status);
        }

        Assert.Equal((1, IdentityMessages.TooManyRequests), await GetTimeAsync(client, "203.0.113.10"));
        Assert.Equal(0, (await GetTimeAsync(client, "203.0.113.11")).Status);
    }

    [Fact]
    public async Task An_address_past_30_sign_ups_an_hour_is_told_so_and_another_address_is_not()
    {
        var identity = new CountingIdentity();
        await using var api = Api(identity);
        using var client = api.CreateClient();
        for (var i = 0; i < 30; i++)
        {
            Assert.Equal((1, IdentityMessages.UsernameTaken), await RegisterAsync(client, "203.0.113.20"));
        }

        Assert.Equal((1, IdentityMessages.TooManyRequests), await RegisterAsync(client, "203.0.113.20"));
        Assert.Equal(30, identity.SignUps);
        Assert.Equal((1, IdentityMessages.UsernameTaken), await RegisterAsync(client, "203.0.113.21"));
        Assert.Equal(31, identity.SignUps);
    }

    /// <summary>The real API with the identity service replaced: the guards in front of it are under test.</summary>
    private static WebApplicationFactory<Program> Api(IIdentityService identity) =>
        ApiHost.Create().WithWebHostBuilder(web => web.ConfigureTestServices(services => services.AddSingleton(identity)));

    private static async Task<(int Status, string? Message)> GetTimeAsync(HttpClient client, string address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/id?command=getTime");
        request.Headers.Add("X-Forwarded-For", address);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static async Task<(int Status, string? Message)> RegisterAsync(HttpClient client, string address)
    {
        using var content = new StringContent(Register);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-8");
        return await PostAsync(client, content, address);
    }

    private static async Task<(int Status, string? Message)> PostAsync(HttpClient client, HttpContent content, string address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/id") { Content = content };
        request.Headers.Add("X-Forwarded-For", address);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>The body's status, and its message when it is an error: always in an HTTP 200, which the client reads.</summary>
    private static async Task<(int Status, string? Message)> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            var status = body.RootElement.GetProperty("status").GetInt32();
            return status == 0 ? (0, null) : (status, body.RootElement.GetProperty("data").GetProperty("message").GetString());
        }
    }

    /// <summary>Sign-ups and sign-ins counted and answered "taken" / "wrong": no database behind it.</summary>
    private sealed class CountingIdentity : IIdentityService
    {
        private int _signUps;

        public int SignUps => Volatile.Read(ref _signUps);

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _signUps);
            return Task.FromResult(IdentityResult.Fail<SignedIn>(IdentityFailure.UsernameTaken, IdentityMessages.UsernameTaken));
        }

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Fail<SignedIn>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCredentials));

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

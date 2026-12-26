using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B VIP profile (docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.3) through the real API of a hitclub portal. The player's popup asks it
/// at every opening and toasts an error for anything but <c>code 200</c> with <c>data</c> (T627/LayerLoyalty.ts:100-106): a player's
/// session gets that, without a level or a reward; a session the server does not know, a 401 without <c>data</c>.
/// </summary>
public sealed class GenBLoyaltyTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_gets_a_profile_without_a_level_and_an_unknown_session_a_401_without_data()
    {
        await using var api = new ApiOverDatabase(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));
        var client = api.CreateClient();
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest("loyalty01", "secret123", "loyaltyshow1", null, new ClientInfo(null, null, null, null)), Ct);
        var session = (signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message)).Tokens.RefreshToken;

        Assert.Equal(
            """{"status":"OK","code":200,"message":"","data":{"current_level":"","next_level":"","reward":{"total_reward_level_up":0,"total_reward_turn":0}}}""",
            await GetAsync(client, session));

        foreach (var unknown in new[] { null, "not-a-session" })
        {
            using var refused = JsonDocument.Parse(await GetAsync(client, unknown));
            Assert.Equal(401, refused.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(IdentityMessages.SessionEnded, refused.RootElement.GetProperty("message").GetString());
            Assert.False(refused.RootElement.TryGetProperty("data", out _));
        }
    }

    /// <summary>As GameHTTPManager.sendGetHttpRequest sends it: a GET with the session in X-TOKEN. HTTP 200 whatever the reply says.</summary>
    private static async Task<string> GetAsync(HttpClient client, string? session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/loyalty/ext/v1/profile", UriKind.Relative));
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}

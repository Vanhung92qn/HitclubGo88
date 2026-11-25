using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// registerEmail over the real API and real PostgreSQL (docs/THIET-KE-XAC-MINH-SDT.md §2.9; the owner, 2026-11-25: kept as typed, no code):
/// the answer byte for byte as ActiveEmailPopup.ts reads it, the address in its stored form, the next socket LogIn carrying it (cmd 100
/// <c>em</c>, masked), a bad address or a dead login refused with nothing kept, the database's own CHECK, and no log line with the address.
/// </summary>
public sealed class EmailEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_email_is_kept_as_typed_and_the_next_socket_login_carries_it()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, signature) = await RegisterAsync(client, "email0001");

        // ActiveEmailPopup.ts:52-54: status 0 toasts data.message (client patch #64 then shows the masked address, no OTP popup).
        Assert.Equal(Answer(0, IdentityMessages.EmailSaved), await RegisterEmailAsync(client, "  NguyenVanA@Gmail.COM ", access));
        Assert.Equal("NguyenVanA@gmail.com", await api.Db.ScalarAsync<string>("SELECT email FROM identity.player_email"));

        var identity = api.Services.GetRequiredService<IIdentityService>();
        var session = await identity.AuthenticateSocketAsync(signature, Ct);
        Assert.Equal("NguyenVanA@gmail.com", session!.Email);
        Assert.Equal("N***A@gmail.com", EmailAddresses.Wire(session.Email));

        // Typed again: it replaces the first.
        Assert.Equal(Answer(0, IdentityMessages.EmailSaved), await RegisterEmailAsync(client, "ab@mail.vn", access));
        Assert.Equal(1L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_email"));
        Assert.Equal("a***@mail.vn", EmailAddresses.Wire((await identity.AuthenticateSocketAsync(signature, Ct))!.Email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("a@b")]
    [InlineData("a@b..com")]
    [InlineData("a b@mail.com")]
    [InlineData("<b>@mail.com")]
    [InlineData("a@mail.c")]
    [InlineData(null)]
    public async Task What_is_not_an_address_is_refused_and_nothing_is_kept(string? typed)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, _) = await RegisterAsync(client, "email0002");

        Assert.Equal(Answer(1, IdentityMessages.InvalidEmail), await RegisterEmailAsync(client, typed, access));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_email"));
    }

    [Fact]
    public async Task An_address_longer_than_254_characters_is_refused()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, _) = await RegisterAsync(client, "email0003");
        var longest = new string('a', 64) + "@" + string.Join('.', Enumerable.Repeat(new string('b', 60), 3)) + ".commmm"; // 254
        Assert.Equal(254, longest.Length);

        Assert.Equal(Answer(0, IdentityMessages.EmailSaved), await RegisterEmailAsync(client, longest, access));
        Assert.Equal(Answer(1, IdentityMessages.InvalidEmail), await RegisterEmailAsync(client, "a" + longest, access));
        Assert.Equal(longest, await api.Db.ScalarAsync<string>("SELECT email FROM identity.player_email"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("at_not-a-real-token")]
    public async Task Without_a_live_login_nothing_is_kept(string? access)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await RegisterAsync(client, "email0004");

        Assert.Equal(Answer(1, IdentityMessages.EmailNeedsLogin), await RegisterEmailAsync(client, "someone@mail.com", access));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_email"));
    }

    [Theory]
    [InlineData("NguyenVanA@Gmail.COM")] // the domain not in lower case
    [InlineData(" a@mail.com")] // not trimmed
    [InlineData("a@b")] // no dot in the domain
    [InlineData("a b@mail.com")]
    public async Task The_database_takes_only_the_stored_form(string email)
    {
        // V492 ck_player_email_form says what EmailAddresses.Normalize writes: a path past the API (or a bug in it) cannot store another form.
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await RegisterAsync(api.CreateClient(), "email0005");
        var player = await api.Db.ScalarAsync<long>("SELECT id FROM identity.player WHERE username = 'email0005'");

        await using var insert = api.Db.App.CreateCommand("INSERT INTO identity.player_email (player_id, email, set_at) VALUES ($1, $2, now())");
        insert.Parameters.Add(new NpgsqlParameter { Value = player });
        insert.Parameters.Add(new NpgsqlParameter { Value = email });
        var ex = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_player_email_form"), (ex.SqlState, ex.ConstraintName));
    }

    [Fact]
    public async Task A_bot_account_keeps_no_email()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await RegisterAsync(api.CreateClient(), "email0006");
        var bot = await api.Db.ScalarAsync<long>("UPDATE identity.player SET kind = 2 WHERE username = 'email0006' RETURNING id");

        Assert.False(await api.Services.GetRequiredService<IIdentityService>().SetEmailAsync(bot, "bot@mail.com", Ct));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_email"));
    }

    [Fact]
    public async Task No_line_the_api_logs_holds_the_address()
    {
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        var client = api.CreateClient();
        var (access, _) = await RegisterAsync(client, "email0007");

        await RegisterEmailAsync(client, "secretbox77@mail.com", access);
        await RegisterEmailAsync(client, "secretbox77@", access);

        Assert.NotEmpty(logs.Messages); // the logs were seen
        Assert.DoesNotContain(logs.Messages, m => m.Contains("secretbox77", StringComparison.Ordinal));
    }

    private static string Answer(int status, string message) =>
        "{\"status\":" + status + ",\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task<(string Access, string Signature)> RegisterAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var data = reply.RootElement.GetProperty("data");
        return (data.GetProperty("accessToken").GetString()!, data.GetProperty("signature").GetString()!);
    }

    /// <summary>ActiveEmailPopup.ts:44-57 through GameHTTPNetwork.sendPOST: JSON, the raw access token in Authorization.</summary>
    private static async Task<string> RegisterEmailAsync(HttpClient client, string? email, string? access)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/id", UriKind.Relative))
        {
            Content = JsonContent.Create(new { command = "registerEmail", email }),
        };
        if (access is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", access);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// How the lobby is dressed and where its support menu leads (V830) as a page of a generation-B portal loads them, from its profile: the season in
/// <c>themeConfig.themeType</c> (T607/RMCThemeConfig.ts:16) and the links under the keys T606/GameConfigManager.ts reads.
/// </summary>
public sealed class GenBLobbyLookTests(PostgresFixture fixture)
{
    private static readonly string[] LinkKeys = ["live_chat_url", "hotlines", "support_telegram_url", "facebook_url"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_loads_what_the_admin_set_and_the_last_look_read_while_the_database_cannot_tell()
    {
        var clock = new AheadClock();
        await using var api = new ApiOverDatabase(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            services => services.AddSingleton<IPortalStampReader>(new HitclubStamp()).AddSingleton<TimeProvider>(clock));
        var client = api.CreateClient();

        // As the migration leaves it: Noel, and no link sent (the client keeps its own empty ones).
        Assert.Equal(("3", "-", "-", "-", "-"), await LookAsync(client, "/ahit"));

        await api.Db.ScalarAsync<short>("SELECT game.admin_set_lobby_season(6::smallint, 'admin:owner')");
        await api.Db.ScalarAsync<string>(
            "SELECT game.admin_set_lobby_links('https://chat.example.com/live', '0901234567,0907654321', 'https://t.me/example', NULL, 'admin:owner')::text");
        clock.Ahead += SimmsJsonProfiles.Fresh;
        var set = ("6", "https://chat.example.com/live", "0901234567,0907654321", "https://t.me/example", "-");
        Assert.Equal(set, await LookAsync(client, "/ahit"));
        Assert.Equal(set, await LookAsync(client, "/8go88"));

        // The database refuses the read: the page still loads, dressed as last read.
        await using (var revoke = api.Db.Admin.CreateCommand("REVOKE SELECT ON game.lobby_look FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        clock.Ahead += SimmsJsonProfiles.Fresh;
        Assert.Equal(set, await LookAsync(client, "/ahit"));
    }

    private static async Task<(string Season, string Chat, string Hotlines, string Telegram, string Facebook)> LookAsync(HttpClient client, string path)
    {
        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri(path + "?key=1", UriKind.Relative), Ct));
        var links = LinkKeys.Select(key => profile.RootElement.TryGetProperty(key, out var link) ? link.GetString()! : "-").ToList();
        return (profile.RootElement.GetProperty("themeConfig").GetProperty("themeType").GetRawText(), links[0], links[1], links[2], links[3]);
    }

    private sealed class AheadClock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}

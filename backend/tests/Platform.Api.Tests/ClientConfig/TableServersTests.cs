using System.Net;
using System.Text.Json;
using Platform.Api.ClientConfig;

namespace Platform.Api.Tests.ClientConfig;

/// <summary>
/// <c>servers[]</c> of get-bid (docs/HOP-DONG-TIEN-LEN.md §1; docs/THIET-KE-P6.md §4.4): the table servers a page may
/// open a socket to. The client loads the list once, at boot (BEConfigLoaderView.ts:336-339), and a room it is sent to —
/// <c>ri.sid</c> of cmd 313, <c>lr.sid</c> of cmd 100 — is joined only when an element has that <c>id</c>
/// (GamePlayManager.ts:106-134: no such element, and nothing happens at all). Behind ONE switch, the one the game host
/// holds its tables by: <c>Tables:Slot</c>. Without it the list is empty, as before the tables came.
/// </summary>
public sealed class TableServersTests
{
    private const string OneServerOfSlotOne =
        """[{"id":1,"websocketEndpoint":"wss://lab.example/ws/cardgame-s1-json","binaryWebsocketEndpoint":"wss://lab.example/ws/cardgame-s1"}]""";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Without_the_switch_the_list_is_empty_and_get_bid_is_what_it_was_byte_for_byte(string? slot)
    {
        var plain = await GetBidAsync(ApiHost.Create());

        var body = await GetBidAsync(ApiHost.Create(tableSlot: slot));

        Assert.Equal(plain, body);
        Assert.Contains("\"servers\":[],", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_switch_the_list_holds_the_one_table_server_of_that_slot_and_nothing_else_of_get_bid_moves()
    {
        var plain = await GetBidAsync(ApiHost.Create());

        var body = await GetBidAsync(ApiHost.Create(tableSlot: "1"));

        Assert.Equal(plain.Replace("\"servers\":[],", $"\"servers\":{OneServerOfSlotOne},", StringComparison.Ordinal), body);
        Assert.NotEqual(plain, body);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("9")]
    public async Task The_element_is_what_the_client_reads_a_numeric_id_and_two_absolute_wss_urls_without_a_query_on_the_path_of_that_slot(string slot)
    {
        using var reply = JsonDocument.Parse(await GetBidAsync(ApiHost.Create(tableSlot: slot)));
        var server = Assert.Single(reply.RootElement.GetProperty("data").GetProperty("config").GetProperty("servers").EnumerateArray());

        // GamePlayManager.ts:106-108: servers.find(s => s.id == sid) — and sid is the number cmd 313 and cmd 100 carry.
        Assert.Equal(JsonValueKind.Number, server.GetProperty("id").ValueKind);
        Assert.Equal(int.Parse(slot, System.Globalization.CultureInfo.InvariantCulture), server.GetProperty("id").GetInt32());
        Assert.Equal(["id", "websocketEndpoint", "binaryWebsocketEndpoint"], server.EnumerateObject().Select(property => property.Name));

        // GamePlayManager.ts:114-121: the JSON codec's page opens websocketEndpoint, every other binaryWebsocketEndpoint —
        // with "?token=" pasted behind it, so neither carries a query.
        foreach (var (key, path) in new[] { ("websocketEndpoint", $"/ws/cardgame-s{slot}-json"), ("binaryWebsocketEndpoint", $"/ws/cardgame-s{slot}") })
        {
            var value = server.GetProperty(key).GetString();
            Assert.True(Uri.TryCreate(value, UriKind.Absolute, out var uri), $"{key} = '{value}' is not absolute");
            Assert.Equal(("wss", "lab.example", path), (uri.Scheme, uri.Authority, uri.AbsolutePath));
            Assert.True(uri.Query.Length == 0 && uri.Fragment.Length == 0, $"{key} = '{value}' carries a query or fragment");
        }
    }

    [Theory]
    [InlineData("1,2")]
    [InlineData("2,1")]
    [InlineData(" 1 , 2 ")]
    public async Task With_the_list_of_table_servers_get_bid_names_both_colours_slots_in_order_of_their_id(string servers)
    {
        // Two colours, a slot each (docs/THIET-KE-P6.md §4.4): the page loads the list once, at boot, and a deploy that
        // switches colours must not leave it without the slot it is sent to — so both, always.
        using var reply = JsonDocument.Parse(await GetBidAsync(ApiHost.Create(tableServers: servers)));
        var listed = reply.RootElement.GetProperty("data").GetProperty("config").GetProperty("servers").EnumerateArray().ToList();

        Assert.Equal([1, 2], listed.Select(server => server.GetProperty("id").GetInt32()));
        Assert.Equal(
            ["wss://lab.example/ws/cardgame-s1-json", "wss://lab.example/ws/cardgame-s2-json"],
            listed.Select(server => server.GetProperty("websocketEndpoint").GetString()));
        Assert.Equal(
            ["wss://lab.example/ws/cardgame-s1", "wss://lab.example/ws/cardgame-s2"],
            listed.Select(server => server.GetProperty("binaryWebsocketEndpoint").GetString()));
    }

    [Fact]
    public async Task The_list_of_table_servers_wins_over_the_one_slot_and_one_slot_alone_still_names_its_one_server()
    {
        var both = await GetBidAsync(ApiHost.Create(tableSlot: "1", tableServers: "1,2"));
        var one = await GetBidAsync(ApiHost.Create(tableSlot: "1"));

        Assert.Equal(await GetBidAsync(ApiHost.Create(tableServers: "1,2")), both);
        Assert.Contains($"\"servers\":{OneServerOfSlotOne},", one, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1,1")]
    [InlineData("1,10")]
    [InlineData("1,,2")]
    [InlineData("1;2")]
    [InlineData("0,2")]
    public async Task The_api_host_refuses_to_start_with_a_list_that_is_not_slots_each_once(string servers)
    {
        await using var factory = ApiHost.Create(tableServers: servers);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(TableServers.ServersKey, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Fail fast, as the game host does for the same key: a value that is no slot is a deployment gone wrong.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("10")]
    [InlineData("-1")]
    [InlineData("1.0")]
    [InlineData("one")]
    public async Task The_api_host_refuses_to_start_with_a_value_that_is_no_slot(string slot)
    {
        await using var factory = ApiHost.Create(tableSlot: slot);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(TableServers.SlotKey, error.ToString(), StringComparison.Ordinal);
        Assert.Equal("Tables:Slot", TableServers.SlotKey);
    }

    private static async Task<string> GetBidAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
    {
        await using (factory)
        {
            using var client = factory.CreateClient();
            using var response = await client.GetAsync(new Uri(BootRouteGoldenTests.GetBidUrl, UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        }
    }
}

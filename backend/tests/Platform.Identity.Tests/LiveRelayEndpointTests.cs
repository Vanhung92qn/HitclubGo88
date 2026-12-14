using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Api.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The relay's source endpoint through the real API on a fresh database (docs/THIET-KE-NGUON-LIVE-CHUNG.md §10, step 3):
/// <c>GET /gw/live-relay/v1/changes</c> answers a live key alone, hands the changes in order from a cursor, waits for one (a long poll), lets a
/// key make one call at a time, and says exactly the v1 contract.
/// </summary>
public sealed class LiveRelayEndpointTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_call_without_a_live_key_is_answered_401_and_nothing_else()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var consumers = new LiveRelayConsumers(api.Db.App);
        var key = (await consumers.AddAsync("vps-2", Ct))!;
        var revoked = (await consumers.AddAsync("vps-3", Ct))!;
        Assert.True(await consumers.RevokeAsync("vps-3", Ct));
        var client = api.CreateClient();

        foreach (var header in new[] { null, "Bearer ", "Bearer wrong", $"Bearer {revoked}", $"Basic {key}", key })
        {
            var (status, body) = await GetAsync(client, header, null);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("", body);
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"Bearer {key}", null)).Status);
    }

    [Fact]
    public async Task A_key_reads_every_change_in_order_from_its_cursor_and_a_cursor_that_is_none_is_refused()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var rounds = new LiveRoundStore(api.Db.App);
        await rounds.OpenAsync(305, 1, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        await rounds.OpenAsync(306, 7, At, At.AddSeconds(30), 30, false, "Lan", Ct);
        var client = api.CreateClient();

        var first = await ChangesAsync(client, key, null);
        Assert.True(first.Full);
        Assert.Equal("305:1 306:7", Rounds(first));

        await rounds.SettleAsync(305, 1, "345", null, null, null, false, At.AddSeconds(40), Ct);
        await rounds.OpenAsync(305, 2, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        var second = await ChangesAsync(client, key, first.Next);
        Assert.False(second.Full);
        Assert.Equal("305:1 305:2", Rounds(second));
        Assert.Equal("345", second.Rounds[0].ResultRaw);
        Assert.True(second.Rounds[0].WrittenXid < second.Rounds[1].WrittenXid);

        foreach (var after in new[] { "x", "1/2", first.Next + "/1" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await GetAsync(client, $"Bearer {key}", after)).Status);
        }
    }

    [Fact]
    public async Task A_long_poll_answers_as_soon_as_a_change_is_written_and_at_its_longest_with_none()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        await using var host = Timed(api, new LiveRelayTimings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(3)));
        var client = host.CreateClient();
        var cursor = (await ChangesAsync(client, key, null)).Next;

        // Nothing written: the answer waits its longest, and says nothing.
        var clock = Stopwatch.StartNew();
        var quiet = await ChangesAsync(client, key, cursor);
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(2.7), TimeSpan.FromSeconds(6));
        Assert.Equal(0, quiet.Count);

        // A row written half a second into the wait: answered with it, long before the longest.
        clock.Restart();
        var waiting = ChangesAsync(client, key, quiet.Next);
        await Task.Delay(500, Ct);
        await new LiveRoundStore(api.Db.App).OpenAsync(305, 3, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        var answered = await waiting;
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2));
        Assert.Equal("305:3", Rounds(answered));
    }

    [Fact]
    public async Task A_key_makes_one_call_at_a_time()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var other = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-3", Ct))!;
        await using var host = Timed(api, new LiveRelayTimings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(3)));
        var client = host.CreateClient();
        var cursor = (await ChangesAsync(client, key, null)).Next;

        var waiting = GetAsync(client, $"Bearer {key}", cursor);
        await Task.Delay(500, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetAsync(client, $"Bearer {key}", cursor)).Status);
        // Another key is not this one's.
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"Bearer {other}", null)).Status);
        Assert.Equal(HttpStatusCode.OK, (await waiting).Status);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"Bearer {key}", null)).Status);
    }

    [Fact]
    public async Task The_endpoint_says_exactly_the_v1_contract()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        await new LiveRoundStore(api.Db.App).OpenAsync(305, 1, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        await new LiveTokenVault(api.Db.App).WriteVideoTokenAsync(
            new LiveVideoToken(305, "Nanocosmos", "stream-305", "jwt", At, At.AddMinutes(20), At.AddMinutes(30), "https://player.example/stream", null), Ct);
        var (status, body) = await GetAsync(api.CreateClient(), $"Bearer {key}", null);

        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("after full live_round live_video_token next source_time system_identifier volta_feed volta_match waited_ms", Names(json.RootElement));
        Assert.Equal(
            "bet_close_at bet_open_at bet_type_result dealer_name first_seen_at game_id is_jackpot jackpot_accumulation jackpot_amount "
            + "jackpot_amount_at_result jackpot_amount_minor jackpot_raw lightning locked_at phase result result_at result_raw "
            + "result_recorded_at round_key session_id time_bet written_xid",
            Names(json.RootElement.GetProperty("live_round")[0]));
        Assert.Equal(
            "expires_at game_id obtained_at player_page player_page_nosound provider renew_at stream_name token written_xid",
            Names(json.RootElement.GetProperty("live_video_token")[0]));
    }

    /// <summary>
    /// The receiver's games (Live đời B, step L2d: docs/cong/THIET-KE-LIVE-DOI-B.md §5.2): a call that names none is handed the thirteen
    /// games every database admits — never a game added after them, which an old receiver's CHECKs refuse —; one that names its games is
    /// handed them; a list that is no list is refused with 400, as a cursor that is none.
    /// </summary>
    [Fact]
    public async Task A_call_naming_no_games_is_handed_the_thirteen_and_one_naming_its_games_is_handed_them()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var rounds = new LiveRoundStore(api.Db.App);
        await rounds.OpenAsync(305, 1, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        await rounds.OpenAsync(2305, 1, At, At.AddSeconds(48), 48, false, "Mai", Ct);
        await rounds.OpenAsync(2306, 1, At, At.AddSeconds(44), 44, false, "Mai", Ct);
        var client = api.CreateClient();

        // It sees what it should: the source holds the three games' rounds.
        Assert.Equal("305:1 2305:1 2306:1", Rounds(await ChangesAsync(client, key, null, $"{LiveRelayGames.QueryName}=305,2305,2306")));

        // A receiver of before this step names nothing: the old game only, in a full read and in a read of changes.
        var undeclared = await ChangesAsync(client, key, null);
        Assert.Equal("305:1", Rounds(undeclared));
        await rounds.OpenAsync(2305, 2, At, At.AddSeconds(48), 48, false, "Mai", Ct);
        await rounds.OpenAsync(305, 2, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        Assert.Equal("305:2", Rounds(await ChangesAsync(client, key, undeclared.Next)));

        // A receiver of this step names its own games (LiveRelayGames.Declared): the new games come too. A gid this source does not
        // know is dropped without an error.
        Assert.Equal(
            "305:1 305:2 2305:1 2305:2 2306:1",
            Rounds(await ChangesAsync(client, key, null, $"{LiveRelayGames.QueryName}={Uri.EscapeDataString(LiveRelayGames.Declared)}")));
        Assert.Equal("2306:1", Rounds(await ChangesAsync(client, key, null, $"{LiveRelayGames.QueryName}=2306,9999")));

        foreach (var query in new[] { "games=", "games=abc", "games=305,", "games=305;306", "games=-305", "games=40000", "games=305&games=306" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await GetAsync(client, $"Bearer {key}", null, query)).Status);
        }
    }

    private static string Names(JsonElement element) =>
        string.Join(" ", element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static WebApplicationFactory<Program> Timed(ApiOverDatabase api, LiveRelayTimings timings) =>
        api.WithWebHostBuilder(web => web.ConfigureServices(services => services.AddSingleton(timings)));

    private static string Rounds(LiveRelayChanges changes) =>
        string.Join(" ", changes.Rounds.Select(r => $"{r.GameId}:{r.SessionId}"));

    private static async Task<LiveRelayChanges> ChangesAsync(HttpClient client, string key, string? after, string? query = null)
    {
        var (status, body) = await GetAsync(client, $"Bearer {key}", after, query);
        Assert.Equal(HttpStatusCode.OK, status);
        return JsonSerializer.Deserialize<LiveRelayChanges>(body) ?? throw new InvalidOperationException("no changes in the answer");
    }

    /// <summary>A call after <paramref name="after"/>, with <paramref name="query"/> (as sent, already escaped) besides.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient client, string? authorization, string? after, string? query = null)
    {
        var parts = new[] { query, after is null ? null : $"after={Uri.EscapeDataString(after)}" }.Where(part => part is not null).ToArray();
        using var request = new HttpRequestMessage(
            HttpMethod.Get, parts.Length == 0 ? LiveRelayEndpoints.ChangesPath : $"{LiveRelayEndpoints.ChangesPath}?{string.Join('&', parts)}");
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }
}

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Bầu Cua's jackpots through the real API (docs/THIET-KE-HU.md model A — LAB ONLY; docs/HOP-DONG-BAU-CUA.md §10): the public
/// list the lobby's icons read once a boot, and the classic game's history (<c>fetchCardGameJackpot</c>) — each game whose
/// jackpot runs (its switch on AND sign-up explicitly closed) with its pool and its pops; otherwise the empty answers.
/// </summary>
public sealed class JackpotEndpointContractTests(PostgresFixture fixture)
{
    private const string JackpotsPath = "/api100/gameapi/public/jackpot/all";

    private const string EmptyList = """{"code":0,"data":{"jackpots":[]}}""";

    private const string EmptyPage = """{"status":0,"data":{"count":0,"items":[]}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_public_list_has_each_running_jackpots_pool_as_it_is_now_and_nothing_while_sign_up_is_not_closed()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var running = Running(api);
        await using var signUpOpen = api.WithWebHostBuilder(web => web.UseSetting("Jackpot:Games:16:Enabled", "true"));
        var client = running.CreateClient();

        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":12,"gameName":"12","betting":0,"balance":5000000},{"gameId":16,"gameName":"16","betting":0,"balance":50000000}]}}""",
            await GetAsync(client, JackpotsPath, null));
        await using (var grown = api.Db.Admin.CreateCommand("UPDATE game.jackpot_pool SET amount = 51234567 WHERE game_id = 16"))
        {
            await grown.ExecuteNonQueryAsync(Ct);
        }

        Assert.Contains("""{"gameId":16,"gameName":"16","betting":0,"balance":51234567}""", await GetAsync(client, JackpotsPath, null), StringComparison.Ordinal);
        Assert.Equal(EmptyList, await GetAsync(signUpOpen.CreateClient(), JackpotsPath, null));
        Assert.Equal(EmptyList, await GetAsync(api.CreateClient(), JackpotsPath, null));
    }

    /// <summary>
    /// A live game with a jackpot (324, 327; live-core-6): one entry, the upstream's jackpot of its newest Dealer round that recorded one
    /// (V388) — none while its switch is closed, nor before the relay brought any; never a 0.
    /// </summary>
    [Fact]
    public async Task The_public_list_gives_a_live_game_the_upstream_jackpot_of_its_newest_dealer_round_while_its_switch_is_open()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await using (var rounds = api.Db.Admin.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, jackpot_amount)
            VALUES (324, 10, 1, now(), now() + interval '1 minute', 60, 500000),
                   (324, 11, 1, now(), now() + interval '1 minute', 60, 700000),
                   (324, 12, 1, now(), now() + interval '1 minute', 60, NULL),
                   (327, 20, 1, now(), now() + interval '1 minute', 60, NULL),
                   (323, 30, 1, now(), now() + interval '1 minute', 60, NULL)
            """))
        {
            await rounds.ExecuteNonQueryAsync(Ct);
        }

        // Every switch closed: nothing.
        Assert.Equal(EmptyList, await GetAsync(client, JackpotsPath, null));

        // 324 open: its newest round with an amount (11; 12 has none yet). 327 closed. 323 open: no jackpot game.
        var switches = new Platform.Infrastructure.Games.GameSwitchStore(api.Db.App);
        Assert.NotNull(await switches.SetAsync(324, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(323, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":324,"gameName":"324","betting":0,"balance":700000}]}}""",
            await GetAsync(client, JackpotsPath, null));

        // 327 opened too, but with no amount recorded yet on any round: still no entry for it, never a 0.
        Assert.NotNull(await switches.SetAsync(327, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":324,"gameName":"324","betting":0,"balance":700000}]}}""",
            await GetAsync(client, JackpotsPath, null));
        await using (var known = api.Db.Admin.CreateCommand("INSERT INTO game.live_round (game_id, session_id, phase, jackpot_amount) VALUES (327, 21, 1, 300500)"))
        {
            await known.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":324,"gameName":"324","betting":0,"balance":700000},{"gameId":327,"gameName":"327","betting":0,"balance":300500}]}}""",
            await GetAsync(client, JackpotsPath, null));
    }

    [Fact]
    public async Task The_classic_history_pages_the_pops_newest_first_with_every_share_so_the_pool_the_client_sums_is_whole()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        // Signed up while sign-up is open; the token stays good on the host that runs the jackpots.
        var access = await SignUpAsync(api.CreateClient(), "jackpot001");
        await using var running = Running(api);
        var client = running.CreateClient();
        Assert.Equal(EmptyPage, await GetAsync(client, HistoryPath(skip: 0), access));

        // The older pop shared to one name; the newer to thirty — more than the detail's 25 rows.
        await PoppedAsync(api.Db, roundId: 101, gate: 1, amount: 5_000_000, results: "{1,1,1}", [(901, "hoa", 1_000, 5_000_000)]);
        await PoppedAsync(api.Db, roundId: 102, gate: 3, amount: 6_000_030, results: "{3,3,3}", [.. Enumerable.Range(1, 30).Select(i => (1_000L + i, $"ten{i:00}", 1_000L, 200_001L))]);
        // Another game's pop, and an ask of game 12 that was cancelled: on no page of game 12.
        await PoppedAsync(api.Db, roundId: 103, gate: 4, amount: 40_000_000, results: "{4,4,4,4,4}", [(902, "lan", 1_000, 40_000_000)], game: 16);
        await using (var cancelled = api.Db.Admin.CreateCommand(
            "INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, reason) VALUES (12, 104, 104, 2, now(), 'owner', 3, now(), 'huỷ')"))
        {
            await cancelled.ExecuteNonQueryAsync(Ct);
        }

        using var page = JsonDocument.Parse(await GetAsync(client, HistoryPath(skip: 0), access));
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(0, page.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(2, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal("[3,3,3]", items[0].GetProperty("results").GetRawText());
        var winners = items[0].GetProperty("winners").EnumerateArray().ToList();
        Assert.Equal(30, winners.Count);
        Assert.Equal(6_000_030, winners.Sum(winner => winner.GetProperty("jackpotWin").GetInt64()));
        Assert.Equal("""{"displayName":"ten01","jackpotWin":200001}""", winners[0].GetRawText());
        Assert.Equal("""[{"displayName":"hoa","jackpotWin":5000000}]""", items[1].GetProperty("winners").GetRawText());
        Assert.Equal("[1,1,1]", items[1].GetProperty("results").GetRawText());
        Assert.InRange(DateTimeOffset.FromUnixTimeMilliseconds(items[1].GetProperty("timestamp").GetInt64()), DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(10));

        // The client's second page (skip 5): no pop, the count still told.
        Assert.Equal("""{"status":0,"data":{"count":2,"items":[]}}""", await GetAsync(client, HistoryPath(skip: 5), access));
        // Sign-up not closed: the jackpot does not run, the history is empty.
        Assert.Equal(EmptyPage, await GetAsync(api.CreateClient(), HistoryPath(skip: 0), access));
    }

    /// <summary>
    /// 🔴 Tài Xỉu decides a pop at its close and puts its pool back at the seed while the client still shakes the dice (docs/THIET-KE-HU.md
    /// §13.8; Pha 3 C4b): the lobby's list shows what the round popped until the round is settled, then the pool; the history route lists
    /// none of its pops (the gen-B socket's 1013 lists those of rounds that ended).
    /// </summary>
    [Fact]
    public async Task Tai_xius_pool_on_the_lobbys_list_is_what_its_round_popped_until_the_round_is_settled()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var access = await SignUpAsync(api.CreateClient(), "jackpot100");
        await using var running = api.WithWebHostBuilder(web =>
        {
            web.UseSetting("Jackpot:Games:100:Enabled", "true");
            web.UseSetting("Identity:RegistrationOpen", "false");
        });
        var client = running.CreateClient();
        const string Pool = """{"code":0,"data":{"jackpots":[{"gameId":100,"gameName":"100","betting":0,"balance":50000000}]}}""";
        Assert.Equal(Pool, await GetAsync(client, JackpotsPath, null));

        // A round closed with a pop, as the host's close leaves it: dice laid, the pool row back at its seed (V577).
        long roundId;
        await using (var insert = api.Db.Admin.CreateCommand(
            """
            INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
            VALUES (100, 7, 22000, 15000, 200, 1000, now() - interval '30 seconds', now() - interval '8 seconds')
            RETURNING id
            """))
        {
            roundId = (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        await ExecuteAsync(api.Db, $"UPDATE game.round SET status = 2, die1 = 6, die2 = 6, die3 = 6, matched = 20000, closed_at = now() WHERE id = {roundId}");
        await PoppedAsync(api.Db, roundId, gate: 1, amount: 50_000_400, results: "{6,6,6}", [(905, "lan", 20_000, 50_000_400)], game: 100);
        Assert.Equal(Pool.Replace("50000000}", "50000400}", StringComparison.Ordinal), await GetAsync(client, JackpotsPath, null));

        await ExecuteAsync(api.Db, $"UPDATE game.round SET status = 3, settled_at = now() WHERE id = {roundId}");
        Assert.Equal(Pool, await GetAsync(client, JackpotsPath, null));
        Assert.Equal(EmptyPage, await GetAsync(client, "/gw/sa/?command=fetchCardGameJackpot&gameId=100&limit=6&skip=0", access));
    }

    /// <summary>
    /// 🔴 Xóc Đĩa 2009's "Hũ Phụng" is told at its own table alone (the lead 2026-12-18, Q4): its pool goes back to the seed at the Phoenix
    /// round's close, half a second before the 907 opens the bowl. Switched on beside Tài Xỉu's, the lobby's list shows Tài Xỉu's pool and
    /// not 2009's, and the history route has no page of 2009's pops, one popped. So is Bát Môn's (601): back at its seed three seconds before
    /// the 6006 tells the pop.
    /// </summary>
    [Theory]
    [InlineData(2009, "rule", 2, "{2,2,2,0}")]
    [InlineData(601, "the tests", 1, "{3,11,19,27}")]
    public async Task A_jackpot_told_at_its_table_alone_is_on_neither_the_lobbys_list_nor_the_history_route(int game, string by, int origin, string results)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var access = await SignUpAsync(api.CreateClient(), $"jackpot{game}");
        await using var running = api.WithWebHostBuilder(web =>
        {
            web.UseSetting("Jackpot:Games:100:Enabled", "true");
            web.UseSetting($"Jackpot:Games:{game}:Enabled", "true");
            web.UseSetting("Identity:RegistrationOpen", "false");
        });
        var client = running.CreateClient();
        // A pop of the game, written by its owner with the triggers off (no round of it here): its pool, its migration's, is there.
        await using (var connection = await api.Db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var pop = new Npgsql.NpgsqlCommand(
                $"""
                SET LOCAL session_replication_role = replica;
                INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results, origin)
                VALUES ({game}, 1, 1, 6, now(), '{by}', 2, now(), 50005325, '{results}', {origin})
                """,
                connection,
                transaction))
            {
                await pop.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {game}"));
        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":100,"gameName":"100","betting":0,"balance":50000000}]}}""",
            await GetAsync(client, JackpotsPath, null));
        Assert.Equal(EmptyPage, await GetAsync(client, $"/gw/sa/?command=fetchCardGameJackpot&gameId={game}&limit=6&skip=0", access));
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    // The jackpots of 16 and 12 running: their switches on, sign-up closed.
    private static WebApplicationFactory<Program> Running(ApiOverDatabase api) => api.WithWebHostBuilder(web =>
    {
        web.UseSetting("Jackpot:Games:16:Enabled", "true");
        web.UseSetting("Jackpot:Games:12:Enabled", "true");
        web.UseSetting("Identity:RegistrationOpen", "false");
    });

    // What the classic client asks (BauCuaJackpotHistoryView.ts:105-113).
    private static string HistoryPath(int skip) => $"/gw/sa/?command=fetchCardGameJackpot&gameId=12&limit=6&skip={skip}";

    // A popped ask and its shares, as the game host's close writes them.
    private static async Task PoppedAsync(
        TestDatabase db, long roundId, int gate, long amount, string results, IReadOnlyList<(long Id, string Name, long Stake, long Won)> shares, short game = 12)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            WITH pop AS (
                INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
                VALUES ({game}, {roundId}, {roundId}, {gate}, now(), 'owner', 2, now(), {amount}, '{results}')
                RETURNING id)
            INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won)
            SELECT pop.id, s.player_id, s.display_name, s.stake, s.won
              FROM pop, unnest(ARRAY[{string.Join(',', shares.Select(share => share.Id))}]::bigint[],
                               ARRAY[{string.Join(',', shares.Select(share => $"'{share.Name}'"))}]::text[],
                               ARRAY[{string.Join(',', shares.Select(share => share.Stake))}]::bigint[],
                               ARRAY[{string.Join(',', shares.Select(share => share.Won))}]::bigint[]) AS s (player_id, display_name, stake, won)
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            // Raw, no "Bearer": GameHTTPNetwork.ts:145.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}

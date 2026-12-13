using System.Net.Http.Json;
using System.Text.Json;
using Games.Slots;
using Games.Slots.DragonBall;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The mini slots' popups through the real API (docs/HOP-DONG-MINI-SLOT.md §3): every name as the client reads it, a player's own
/// spins alone, a ranking whose "Loại" is always text, the public jackpot list, and the line in the profile's game history.
/// The spins are played through the real store on the API's database.
/// </summary>
public sealed class SlotEndpointContractTests(PostgresFixture fixture)
{
    private static readonly short[] Queens = [44, 45, 28, 22, 9];
    private static readonly short[] Pop = [34, 38, 42, 46, 50];
    private static readonly short[] Nothing = [4, 13, 22, 31, 36];

    private static readonly short[] TwoPurple =
    [
        KimCuongClassicMachine.Purple, KimCuongClassicMachine.Purple, KimCuongClassicMachine.Red,
        KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
        KimCuongClassicMachine.Red, KimCuongClassicMachine.Red, KimCuongClassicMachine.Red,
    ];

    /// <summary>A Dragon Ball grid of distinct columns, row by row as a spin's <c>sbs</c>: bottom row, middle row, top row.</summary>
    private static readonly short[] DragonGrid =
    [
        DragonBallMachine.Goku, DragonBallMachine.Vegeta, DragonBallMachine.Piccolo, DragonBallMachine.Times3, DragonBallMachine.Frieza,
        DragonBallMachine.Gohan, DragonBallMachine.Wild, DragonBallMachine.Frieza, DragonBallMachine.Times5, DragonBallMachine.Times10,
        DragonBallMachine.Piccolo, DragonBallMachine.Gohan, DragonBallMachine.Goku, DragonBallMachine.Frieza, DragonBallMachine.Times3,
    ];

    /// <summary>The same grid as Dragon Ball's history detail lays it: reel by reel, bottom row first.</summary>
    private static readonly short[] DragonGridByReel =
    [
        DragonBallMachine.Goku, DragonBallMachine.Gohan, DragonBallMachine.Piccolo,
        DragonBallMachine.Vegeta, DragonBallMachine.Wild, DragonBallMachine.Gohan,
        DragonBallMachine.Piccolo, DragonBallMachine.Frieza, DragonBallMachine.Goku,
        DragonBallMachine.Times3, DragonBallMachine.Times5, DragonBallMachine.Frieza,
        DragonBallMachine.Frieza, DragonBallMachine.Times10, DragonBallMachine.Times3,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_history_answers_what_each_popup_reads_newest_first_and_a_player_sees_its_own()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "slothist1");
        var other = await SignUpAsync(client, "slothist2");
        var world = await WorldAsync(api, "slothist1");
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await world.SpinAsync(KimCuongClassicMachine.Gid, 100, [.. Enumerable.Range(0, 20)], TwoPurple);
        await world.SpinAsync(MiniPokerMachine.Gid, 100, [0], Nothing);
        var queens = await world.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens);
        await world.SpinAsync(DragonBallMachine.Gid, 100, [.. Enumerable.Range(0, 27)], DragonGrid);
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var kim = JsonDocument.Parse(await GetAsync(client, History(KimCuongClassicMachine.Gid, 0), access));
        var data = kim.RootElement.GetProperty("data");
        Assert.Equal(1, data.GetProperty("count").GetInt64());
        var item = data.GetProperty("items")[0];
        Assert.Equal(100, item.GetProperty("betting").GetInt64());
        Assert.Equal(80, item.GetProperty("money").GetInt64());
        Assert.Equal(2_000, item.GetProperty("totalBet").GetInt64());
        Assert.Equal(20, item.GetProperty("numLines").GetInt32());
        // Kim Cương's detail lays the grid as the machine did: the symbols as in sbs.
        Assert.Equal(TwoPurple, SymbolsOf(item));
        Assert.Equal("""[{"id":2},{"id":14}]""", item.GetProperty("payoutLines").GetRawText());
        Assert.InRange(item.GetProperty("createdTime").GetInt64(), before - 2_000, after + 2_000);

        using var poker = JsonDocument.Parse(await GetAsync(client, History(MiniPokerMachine.Gid, 0), access));
        Assert.Equal(2, poker.RootElement.GetProperty("data").GetProperty("count").GetInt64());
        Assert.Equal(queens, poker.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("sessionId").GetInt64());
        Assert.Equal(2_500, poker.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("money").GetInt64());
        Assert.Equal(Queens, SymbolsOf(poker.RootElement.GetProperty("data").GetProperty("items")[0]));

        // Dragon Ball's detail fills its cells reel by reel (DragonBallBetHistoryDetail.ts:51-60), not row by row as sbs: sent as
        // sbs, the detail showed another grid than the one the player saw (the real client, 2026-11-05).
        using var dragon = JsonDocument.Parse(await GetAsync(client, History(DragonBallMachine.Gid, 0), access));
        var dragonItem = dragon.RootElement.GetProperty("data").GetProperty("items")[0];
        Assert.Equal(DragonGridByReel, SymbolsOf(dragonItem));
        Assert.Equal(27, dragonItem.GetProperty("numLines").GetInt32());
        Assert.Equal(100, dragonItem.GetProperty("totalBet").GetInt64());

        // The client's skip is 6 × (page − 1): a page past the last is empty, and an array (Dragon Ball reads its length unchecked).
        using var past = JsonDocument.Parse(await GetAsync(client, History(MiniPokerMachine.Gid, 6), access));
        Assert.Equal(0, past.RootElement.GetProperty("data").GetProperty("items").GetArrayLength());
        using var none = JsonDocument.Parse(await GetAsync(client, History(DragonBallMachine.Gid, 0), other));
        Assert.Equal(JsonValueKind.Array, none.RootElement.GetProperty("data").GetProperty("items").ValueKind);
        Assert.Equal(0, none.RootElement.GetProperty("data").GetProperty("items").GetArrayLength());

        // Another player's popup is its own.
        using var others = JsonDocument.Parse(await GetAsync(client, History(MiniPokerMachine.Gid, 0), other));
        Assert.Equal(0, others.RootElement.GetProperty("data").GetProperty("count").GetInt64());
    }

    [Fact]
    public async Task The_ranking_lists_wins_biggest_first_with_the_kind_in_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "slottop01");
        var world = await WorldAsync(api, "slottop01");
        await world.SpinAsync(MiniPokerMachine.Gid, 100, [0], Nothing);
        await world.SpinAsync(MiniPokerMachine.Gid, 100, [0], Queens);
        await world.SpinAsync(MiniPokerMachine.Gid, 100, [0], Pop);
        await world.SpinAsync(KimCuongClassicMachine.Gid, 100, [.. Enumerable.Range(0, 20)], TwoPurple);

        using var top = JsonDocument.Parse(await GetAsync(client, $"/gw/sa/?command=fetchTopSlotMachine&gameId={MiniPokerMachine.Gid}&limit=6&skip=0", access));

        var data = top.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("count").GetInt64());
        var first = data.GetProperty("items")[0];
        Assert.Equal("Nổ Hũ", first.GetProperty("description").GetString());
        Assert.Equal("slottop01x", first.GetProperty("displayName").GetString());
        Assert.Equal(100, first.GetProperty("betting").GetInt64());
        // The seed, and 1% of each of the three spins of this pool.
        Assert.Equal(500_003, first.GetProperty("money").GetInt64());
        Assert.True(first.GetProperty("createdTime").GetInt64() > 0);
        var second = data.GetProperty("items")[1];
        Assert.Equal("Đôi J+", second.GetProperty("description").GetString());
        Assert.Equal(250, second.GetProperty("money").GetInt64());

        using var kim = JsonDocument.Parse(await GetAsync(client, $"/gw/sa/?command=fetchTopSlotMachine&gameId={KimCuongClassicMachine.Gid}&limit=6&skip=0", access));
        Assert.Equal("Thắng", kim.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("description").GetString());

        using var unknown = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchTopSlotMachine&gameId=999&limit=6&skip=0", access));
        Assert.Equal(0, unknown.RootElement.GetProperty("data").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task The_public_list_shows_the_open_games_jackpots_by_stake_and_closed_ones_not_at_all()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await new GameSwitchStore(api.Db.App).SetAsync(DragonBallMachine.Gid, open: true, "the tests", null, Ct);

        using var list = JsonDocument.Parse(await GetAsync(client, "/api100/gameapi/public/jackpot/all", null));

        Assert.Equal(0, list.RootElement.GetProperty("code").GetInt32());
        var rows = list.RootElement.GetProperty("data").GetProperty("jackpots").EnumerateArray()
            .Select(row => (row.GetProperty("gameId").GetInt32(), row.GetProperty("betting").GetInt64(), row.GetProperty("balance").GetInt64()))
            .ToArray();
        Assert.Equal([(219, 100L, 500_000L), (219, 1_000L, 5_000_000L), (219, 10_000L, 50_000_000L)], rows);
    }

    [Fact]
    public async Task The_profiles_history_tells_a_spin_in_the_games_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "slotprof1");
        var world = await WorldAsync(api, "slotprof1");
        var queens = await world.SpinAsync(MiniPokerMachine.Gid, 100, [0], Queens);
        var lines = await world.SpinAsync(KimCuongClassicMachine.Gid, 100, [.. Enumerable.Range(0, 20)], TwoPurple);

        using var page = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3&limit=5&skip=0&assetName=gold", access));

        var items = page.RootElement.GetProperty("data").GetProperty("items");
        Assert.Equal("Kim Cương", items[0].GetProperty("serviceName").GetString());
        Assert.Equal($"#KC{lines} - Cược 2,000, Kết quả : 2 dòng, Thua 1,920", items[0].GetProperty("description").GetString());
        Assert.Equal(-1_920, items[0].GetProperty("exchangeValue").GetInt64());
        Assert.Equal("Mini Poker", items[1].GetProperty("serviceName").GetString());
        Assert.Equal($"#MP{queens} - Cược 100, Kết quả : Đôi J+, Thắng 150", items[1].GetProperty("description").GetString());
    }

    private static string History(short game, int skip) => $"/gw/sa/?command=fetchSlotMachineHistory&assetId=1&limit=6&skip={skip}&gameId={game}";

    private static short[] SymbolsOf(JsonElement item) => [.. item.GetProperty("symbols").EnumerateArray().Select(symbol => (short)symbol.GetInt32())];

    private static async Task<SpinWorld> WorldAsync(ApiOverDatabase api, string username)
    {
        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, KimCuongClassicMachine.Gid, DragonBallMachine.Gid })
        {
            await switches.SetAsync(game, open: true, "the tests", null, Ct);
        }

        var player = await api.Db.ScalarAsync<long>($"SELECT id FROM identity.player WHERE username = '{username}'");
        var login = await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player}");
        return new SpinWorld(api.Db, player, login);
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
            // Raw, no "Bearer": GameHTTPNetwork.ts:154.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A player's spins, each laid as an operator would order it.</summary>
    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private readonly SlotSpinStore _store = new(
            db.App,
            db.Ledger,
            TimeProvider.System,
            new CryptoRandomSource(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build());

        public async Task<long> SpinAsync(short game, long stake, int[] lines, short[] symbols)
        {
            await using (var order = db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')"))
            {
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = symbols });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await _store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player, login, stake, lines);
            return (await _store.SpinAsync(spin, Ct)).Taken!.SpinId;
        }
    }
}

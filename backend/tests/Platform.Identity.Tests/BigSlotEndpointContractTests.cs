using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Games.Slots;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Thần Tài's popups through the real API (docs/HOP-DONG-SLOT-LON.md §9, docs/THIET-KE-SLOT-LON.md §8.3, §10): its bet history,
/// where a free spin left nothing of the wallet; its pops, newest first, the pool each took and the kind in words; its jackpots
/// in the public list once it opens; its lines in the profile's game history, an X2 gamble's among them. The spins and gambles
/// are played through the real stores on the API's database.
/// </summary>
public sealed class BigSlotEndpointContractTests(PostgresFixture fixture)
{
    private static readonly int[] AllLines = [.. Enumerable.Range(0, 25)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    /// <summary>Grids as a spin's <c>sbs</c>: bottom row, middle row, top row. Five aces on line 0, the middle row.</summary>
    private static readonly short[] Aces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];

    /// <summary>Three scatters: three free spins.</summary>
    private static readonly short[] Scatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];

    /// <summary>Three lucky cats: the bonus round.</summary>
    private static readonly short[] Cats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    /// <summary>Five jackpots on line 0: a pop - and two of them on a few other lines, which pay as lines do.</summary>
    private static readonly short[] Pop = [7, 6, 8, 8, 8, 1, 1, 1, 1, 1, 7, 6, 8, 8, 8];

    private static readonly short[] PokerPop = [34, 38, 42, 46, 50];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Than_tais_history_tells_each_spin_newest_first_with_what_left_the_wallet()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "tthist01");
        var world = await WorldAsync(api, "tthist01");

        var aces = await world.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Aces);
        var scatters = await world.SpinAsync(ThanTaiMachine.Gid, 100, TenLines, Scatters);
        // A free spin: it plays the ten lines that won it, whatever is ordered, and its bonus round pays.
        var free = await world.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Cats);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {free} AND free_spin");
        Assert.True(bonus > 0);

        using var page = JsonDocument.Parse(await GetAsync(client, History(ThanTaiMachine.Gid, 0), access));

        var data = page.RootElement.GetProperty("data");
        Assert.Equal(3, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items");
        Assert.Equal(free, items[0].GetProperty("sessionId").GetInt64());
        Assert.Equal(0, items[0].GetProperty("totalBet").GetInt64());
        Assert.Equal(10, items[0].GetProperty("numLines").GetInt32());
        Assert.Equal(bonus, items[0].GetProperty("money").GetInt64());
        Assert.Equal(Cats, SymbolsOf(items[0]));
        Assert.Equal("[]", items[0].GetProperty("payoutLines").GetRawText());

        Assert.Equal(scatters, items[1].GetProperty("sessionId").GetInt64());
        Assert.Equal(1_000, items[1].GetProperty("totalBet").GetInt64());
        Assert.Equal(10, items[1].GetProperty("numLines").GetInt32());
        Assert.Equal(0, items[1].GetProperty("money").GetInt64());

        // Thần Tài's detail puts symbol n in cell n (TT/ASBetHistoryDetail.ts:45-58): the symbols as in sbs.
        Assert.Equal(aces, items[2].GetProperty("sessionId").GetInt64());
        Assert.Equal(100, items[2].GetProperty("betting").GetInt64());
        Assert.Equal(2_500, items[2].GetProperty("totalBet").GetInt64());
        Assert.Equal(25, items[2].GetProperty("numLines").GetInt32());
        Assert.Equal(15_000, items[2].GetProperty("money").GetInt64());
        Assert.Equal(Aces, SymbolsOf(items[2]));
        Assert.Equal("""[{"id":0}]""", items[2].GetProperty("payoutLines").GetRawText());
    }

    [Fact]
    public async Task Than_tais_pops_are_listed_newest_first_with_the_pool_each_took_and_the_kind_in_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "ttpops01");
        await SignUpAsync(client, "ttpops02");
        var first = await WorldAsync(api, "ttpops01");
        var second = await WorldAsync(api, "ttpops02");

        await first.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Aces);
        var small = await first.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Pop);
        var big = await second.SpinAsync(ThanTaiMachine.Gid, 1_000, AllLines, Pop);
        await first.SpinAsync(MiniPokerMachine.Gid, 100, [0], PokerPop);
        // The pop's spin also paid lines of two jackpots: the popup tells the pool alone.
        Assert.True(await api.Db.ScalarAsync<long>($"SELECT won FROM game.slot_spin WHERE id = {small}") > 0);

        using var pops = JsonDocument.Parse(await GetAsync(client, Pops(ThanTaiMachine.Gid, 0), access));

        var data = pops.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("count").GetInt64());
        var newest = data.GetProperty("items")[0];
        Assert.Equal("ttpops02x", newest.GetProperty("displayName").GetString());
        Assert.Equal(1_000, newest.GetProperty("betting").GetInt64());
        // The seed, and 1% of the pop's own bet: 25 lines of 1,000.
        Assert.Equal(5_000_250, newest.GetProperty("money").GetInt64());
        Assert.Equal(JsonValueKind.String, newest.GetProperty("description").ValueKind);
        Assert.Equal("Nổ Hũ", newest.GetProperty("description").GetString());
        Assert.True(newest.GetProperty("createdTime").GetInt64() > 0);
        var older = data.GetProperty("items")[1];
        Assert.Equal("ttpops01x", older.GetProperty("displayName").GetString());
        Assert.Equal(100, older.GetProperty("betting").GetInt64());
        // The seed, and 1% of the two spins of this pool.
        Assert.Equal(500_050, older.GetProperty("money").GetInt64());
        Assert.Equal(await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {small}"), older.GetProperty("money").GetInt64());
        Assert.Equal(5_000_250, await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {big}"));

        // The client's skip is 6 × (page − 1): past the last page, an empty array and the count still.
        using var past = JsonDocument.Parse(await GetAsync(client, Pops(ThanTaiMachine.Gid, 6), access));
        Assert.Equal(2, past.RootElement.GetProperty("data").GetProperty("count").GetInt64());
        Assert.Equal(JsonValueKind.Array, past.RootElement.GetProperty("data").GetProperty("items").ValueKind);
        Assert.Equal(0, past.RootElement.GetProperty("data").GetProperty("items").GetArrayLength());

        // Each game's own pops.
        using var poker = JsonDocument.Parse(await GetAsync(client, Pops(MiniPokerMachine.Gid, 0), access));
        Assert.Equal(1, poker.RootElement.GetProperty("data").GetProperty("count").GetInt64());
        using var unknown = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchSlotJackpotHistory&gameId=999&limit=6&skip=0", access));
        Assert.Equal(0, unknown.RootElement.GetProperty("data").GetProperty("count").GetInt64());
        Assert.Equal(0, unknown.RootElement.GetProperty("data").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task The_public_list_shows_than_tais_jackpots_by_stake_once_it_opens()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();

        Assert.Empty(await PublicRowsAsync(client));

        await new GameSwitchStore(api.Db.App).SetAsync(ThanTaiMachine.Gid, open: true, "the tests", null, Ct);

        Assert.Equal([(204, 100L, 500_000L), (204, 1_000L, 5_000_000L), (204, 10_000L, 50_000_000L)], await PublicRowsAsync(client));
    }

    [Fact]
    public async Task The_profiles_history_tells_than_tais_spins_free_spins_bonus_rounds_and_gambles_in_its_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "ttprof01");
        var world = await WorldAsync(api, "ttprof01");

        var aces = await world.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Aces);
        Assert.Equal(29_700L, await world.GambleOnceAndStopAsync());
        var scatters = await world.SpinAsync(ThanTaiMachine.Gid, 100, TenLines, Scatters);
        var free = await world.SpinAsync(ThanTaiMachine.Gid, 100, AllLines, Cats);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {free}");

        using var page = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3&limit=10&skip=0&assetName=gold", access));

        // Newest first, each by its last movement of the wallet: the gamble's is its stop, before the scatters.
        var items = page.RootElement.GetProperty("data").GetProperty("items");
        Assert.True(items.GetArrayLength() >= 4);
        Assert.All(items.EnumerateArray().Take(4), item => Assert.Equal("Thần Tài", item.GetProperty("serviceName").GetString()));
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"#TT{free} - Quay miễn phí, Kết quả : 0 dòng, vòng thưởng, Thắng {bonus:#,0}"),
            items[0].GetProperty("description").GetString());
        Assert.Equal(bonus, items[0].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#TT{scatters} - Cược 1,000, Kết quả : 0 dòng, +3 lượt miễn phí, Thua 1,000", items[1].GetProperty("description").GetString());
        Assert.Equal(-1_000, items[1].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#TT{aces} X2 - Gấp đôi 15,000, Kết quả : 1 lần lật, Thắng 14,700", items[2].GetProperty("description").GetString());
        Assert.Equal(14_700, items[2].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#TT{aces} - Cược 2,500, Kết quả : 1 dòng, Thắng 12,500", items[3].GetProperty("description").GetString());
        Assert.Equal(12_500, items[3].GetProperty("exchangeValue").GetInt64());
    }

    private static async Task<(int Game, long Stake, long Balance)[]> PublicRowsAsync(HttpClient client)
    {
        using var list = JsonDocument.Parse(await GetAsync(client, "/api100/gameapi/public/jackpot/all", null));
        Assert.Equal(0, list.RootElement.GetProperty("code").GetInt32());
        return [.. list.RootElement.GetProperty("data").GetProperty("jackpots").EnumerateArray()
            .Select(row => (row.GetProperty("gameId").GetInt32(), row.GetProperty("betting").GetInt64(), row.GetProperty("balance").GetInt64()))];
    }

    private static string History(short game, int skip) => $"/gw/sa/?command=fetchSlotMachineHistory&assetId=1&limit=6&skip={skip}&gameId={game}";

    private static string Pops(short game, int skip) => $"/gw/sa/?command=fetchSlotJackpotHistory&gameId={game}&limit=6&skip={skip}";

    private static short[] SymbolsOf(JsonElement item) => [.. item.GetProperty("symbols").EnumerateArray().Select(symbol => (short)symbol.GetInt32())];

    private static async Task<SpinWorld> WorldAsync(ApiOverDatabase api, string username)
    {
        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new[] { ThanTaiMachine.Gid, MiniPokerMachine.Gid })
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

    /// <summary>A player's spins, each laid as an operator would order it; X2's picks, each a win.</summary>
    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private static readonly IConfiguration SignUpClosed =
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build();

        private readonly SlotSpinStore _store = new(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), SignUpClosed);

        private readonly SlotGambleStore _gambles = new(db.App, db.Ledger, TimeProvider.System, new Wins(), SignUpClosed, TimeSpan.Zero);

        /// <summary>One pick of the latest spin's win, won, then a stop: what the stop paid.</summary>
        public async Task<long?> GambleOnceAndStopAsync()
        {
            var picked = (await _gambles.PickAsync(new SlotGambleOrder(await _gambles.NextGambleIdAsync(Ct), player, login, ThanTaiMachine.Gid), Ct)).Picked!;
            Assert.True(picked.Won);
            return await _gambles.CollectAsync(player, ThanTaiMachine.Gid, SlotGambleCollector.Player, Ct);
        }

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

        /// <summary>Every pick a win.</summary>
        private sealed class Wins : IRandomSource
        {
            public int NextBelow(int exclusiveMax) => 0;
        }
    }
}

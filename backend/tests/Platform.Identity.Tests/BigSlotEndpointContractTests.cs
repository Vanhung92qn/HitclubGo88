using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Games.Slots;
using Games.Slots.Avenger;
using Games.Slots.HaiTac;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;
using Games.Slots.ThuyCung;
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

    private static readonly int[] TwentyLines = [.. Enumerable.Range(0, 20)];

    // Thủy Cung's grids. The bottom and top rows hold symbols no line runs on past its second reel.

    /// <summary>Four mascots on Thủy Cung's line 0: ×20 the line's stake, nothing else.</summary>
    private static readonly short[] TcMascots = [3, 4, 5, 3, 4, 2, 2, 2, 2, 3, 3, 4, 5, 3, 4];

    /// <summary>Three bottles on line 0: ×1 and a treasure round of three.</summary>
    private static readonly short[] TcBottles = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];

    /// <summary>Four clams on line 0: five free spins.</summary>
    private static readonly short[] TcFourClams = [2, 3, 4, 2, 3, 6, 6, 6, 6, 2, 2, 3, 4, 2, 3];

    /// <summary>Five tridents on line 0: the pop.</summary>
    private static readonly short[] TcTridents = [2, 3, 4, 2, 3, 1, 1, 1, 1, 1, 2, 3, 4, 2, 3];

    /// <summary>Nothing on any line.</summary>
    private static readonly short[] TcBlank = [2, 3, 4, 2, 3, 4, 2, 3, 4, 2, 2, 3, 4, 2, 3];

    // Avenger's grids. The rows hold Groot, Ant-Man, Hammer, Groot, Ant-Man: no line through them runs past its first reel.

    /// <summary>Four gauntlets: the six stones at rate ×1, nothing on a line.</summary>
    private static readonly short[] AvGauntlets = [13, 7, 8, 6, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13];

    /// <summary>Three free spin symbols: five free spins.</summary>
    private static readonly short[] AvThreeFree = [14, 7, 8, 6, 7, 6, 7, 14, 6, 7, 6, 7, 8, 6, 14];

    /// <summary>Captain Marvel covering reel 2: Shield five on line 1, the top row (×150), and three on lid 7 and 15 (×5).</summary>
    private static readonly short[] AvShields = [6, 0, 8, 6, 7, 6, 0, 8, 6, 7, 9, 0, 9, 9, 9];

    /// <summary>Jackpot · Wild · Jackpot · Wild · Jackpot on the top row: the pop, on lid 0.</summary>
    private static readonly short[] AvPop = [6, 0, 8, 1, 7, 6, 0, 8, 1, 7, 2, 0, 2, 1, 2];

    // Hải Tặc's grids (codes 0 Wild · 1 Jackpot · 6 10 · 7 9 · 8 8 · 9 Free · 10 Bonus; free set 4 book · 6 coin · 7 pouch), sbs, bottom row
    // first; Nines and Tens run on no line.
    private static readonly int[] HtLines = [.. Enumerable.Range(0, HaiTacMachine.LineCount)];

    /// <summary>Three Bonus symbols on the bottom row: the treasure hunt; nothing on a line.</summary>
    private static readonly short[] HtFlasks = [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 7, 6, 7, 6, 7];

    /// <summary>Five Free symbols: a chain of 8 at ×2; nothing on a line.</summary>
    private static readonly short[] HtFiveFree = [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 9];

    /// <summary>A free spin as laid: coin · pouch · book · coin · pouch, Wilds on reels 2 and 3 of the middle row.</summary>
    private static readonly short[] HtFreeTwoWilds = [6, 7, 4, 6, 7, 6, 0, 0, 6, 7, 6, 7, 4, 6, 7];

    /// <summary>The same free spin as shown and paid: reels 2 and 3 Wild whole, four coins on every line.</summary>
    private static readonly short[] HtFreeStuck = [6, 0, 0, 6, 7, 6, 0, 0, 6, 7, 6, 0, 0, 6, 7];

    /// <summary>Five Jackpots on the middle row: line 1 pops; lines 16 and 17 (lid 15, 16) run Jackpot · Jackpot, 5 line stakes each.</summary>
    private static readonly short[] HtPop = [7, 6, 7, 6, 7, 1, 1, 1, 1, 1, 7, 6, 7, 6, 7];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Than_tais_history_tells_each_spin_newest_first_with_what_left_the_wallet()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "tthist01");
        var world = await WorldAsync(api, "tthist01");

        var aces = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Aces);
        var scatters = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, TenLines, Scatters);
        // A free spin: it plays the ten lines that won it, whatever is ordered, and its bonus round pays.
        var free = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Cats);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {free} AND free_spin");
        Assert.True(bonus > 0);

        using var page = JsonDocument.Parse(await GetAsync(client, History(ThanTaiClassicMachine.Gid, 0), access));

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

        await first.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Aces);
        var small = await first.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Pop);
        var big = await second.SpinAsync(ThanTaiClassicMachine.Gid, 1_000, AllLines, Pop);
        await first.SpinAsync(MiniPokerMachine.Gid, 100, [0], PokerPop);
        // The pop's spin also paid lines of two jackpots: the popup tells the pool alone.
        Assert.True(await api.Db.ScalarAsync<long>($"SELECT won FROM game.slot_spin WHERE id = {small}") > 0);

        using var pops = JsonDocument.Parse(await GetAsync(client, Pops(ThanTaiClassicMachine.Gid, 0), access));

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
        using var past = JsonDocument.Parse(await GetAsync(client, Pops(ThanTaiClassicMachine.Gid, 6), access));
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

        await new GameSwitchStore(api.Db.App).SetAsync(ThanTaiClassicMachine.Gid, open: true, "the tests", null, Ct);

        Assert.Equal([(204, 100L, 500_000L), (204, 1_000L, 5_000_000L), (204, 10_000L, 50_000_000L)], await PublicRowsAsync(client));
    }

    [Fact]
    public async Task The_profiles_history_tells_than_tais_spins_free_spins_bonus_rounds_and_gambles_in_its_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "ttprof01");
        var world = await WorldAsync(api, "ttprof01");

        var aces = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Aces);
        Assert.Equal(29_700L, await world.GambleOnceAndStopAsync());
        var scatters = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, TenLines, Scatters);
        var free = await world.SpinAsync(ThanTaiClassicMachine.Gid, 100, AllLines, Cats);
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

    [Fact]
    public async Task Thuy_cungs_ranking_ranks_whole_spins_their_treasure_rounds_with_them_in_its_words()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "tctop001");
        await SignUpAsync(client, "tctop002");
        var first = await WorldAsync(api, "tctop001");
        var second = await WorldAsync(api, "tctop002");

        var mascots = await first.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcMascots);
        var treasure = await first.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcBottles);
        await first.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcBlank);
        var big = await second.SpinAsync(ThuyCungMachine.Gid, 1_000, TwentyLines, TcBottles);
        var pop = await second.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcTridents);

        // What each spin paid in all - its lines, its treasure round, its pop -, biggest first, the newer first on a tie. The
        // nothing spin is not ranked.
        var ranked = new List<(long Id, string Name, long Stake, long Whole, string Kind)>();
        foreach (var (id, name, stake, kind) in new[] { (mascots, "tctop001x", 100L, "Thắng"), (treasure, "tctop001x", 100L, "Kho Báu"), (big, "tctop002x", 1_000L, "Kho Báu"), (pop, "tctop002x", 100L, "Nổ Hũ") })
        {
            ranked.Add((id, name, stake, await api.Db.ScalarAsync<long>($"SELECT won + bonus_won + jackpot_won FROM game.slot_spin WHERE id = {id}"), kind));
        }

        Assert.Equal(2_000L, ranked[0].Whole);
        Assert.True(await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {big}") >= 15_000);
        using var top = JsonDocument.Parse(await GetAsync(client, Top(ThuyCungMachine.Gid, 0), access));

        var data = top.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("count").GetInt64());
        Assert.Equal(
            ranked.OrderByDescending(spin => spin.Whole).ThenByDescending(spin => spin.Id).Select(spin => (spin.Name, spin.Stake, spin.Whole, spin.Kind)),
            data.GetProperty("items").EnumerateArray().Select(item => (
                item.GetProperty("displayName").GetString()!,
                item.GetProperty("betting").GetInt64(),
                item.GetProperty("money").GetInt64(),
                item.GetProperty("description").GetString()!)));
    }

    [Fact]
    public async Task Thuy_cungs_history_and_the_profiles_tell_its_spins_free_spins_and_treasure_rounds()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "tchist01");
        var world = await WorldAsync(api, "tchist01");

        var treasure = await world.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcBottles);
        var clams = await world.SpinAsync(ThuyCungMachine.Gid, 100, TenLines, TcFourClams);
        // A free spin: it plays the ten lines that won it, whatever is ordered; four mascots on line 0 pay ×20.
        var free = await world.SpinAsync(ThuyCungMachine.Gid, 100, TwentyLines, TcMascots);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {treasure}");
        Assert.True(bonus >= 1_500);

        // The bet history (MIBBetHistoryView.ts:91-118): betting the stake of a line, the symbols as in sbs.
        using var page = JsonDocument.Parse(await GetAsync(client, History(ThuyCungMachine.Gid, 0), access));
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(3, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items");
        Assert.Equal((free, 100L, 0L, 10, 2_000L), Row(items[0]));
        Assert.Equal(TcMascots, SymbolsOf(items[0]));
        Assert.Equal("""[{"id":0}]""", items[0].GetProperty("payoutLines").GetRawText());
        Assert.Equal((clams, 100L, 1_000L, 10, 0L), Row(items[1]));
        Assert.Equal("[]", items[1].GetProperty("payoutLines").GetRawText());
        Assert.Equal((treasure, 100L, 2_000L, 20, 100 + bonus), Row(items[2]));
        Assert.Equal(TcBottles, SymbolsOf(items[2]));
        Assert.Equal("""[{"id":0}]""", items[2].GetProperty("payoutLines").GetRawText());

        // The profile's game history, in the history's own words, "Thủy Cung" and its code TC.
        using var profile = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3&limit=10&skip=0&assetName=gold", access));
        var rows = profile.RootElement.GetProperty("data").GetProperty("items");
        Assert.True(rows.GetArrayLength() >= 3);
        Assert.All(rows.EnumerateArray().Take(3), row => Assert.Equal("Thủy Cung", row.GetProperty("serviceName").GetString()));
        Assert.Equal($"#TC{free} - Quay miễn phí, Kết quả : 1 dòng, Thắng 2,000", rows[0].GetProperty("description").GetString());
        Assert.Equal(2_000, rows[0].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#TC{clams} - Cược 1,000, Kết quả : 0 dòng, +5 lượt miễn phí, Thua 1,000", rows[1].GetProperty("description").GetString());
        Assert.Equal(-1_000, rows[1].GetProperty("exchangeValue").GetInt64());
        var net = 100 + bonus - 2_000;
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"#TC{treasure} - Cược 2,000, Kết quả : 1 dòng, vòng thưởng, {(net > 0 ? "Thắng" : "Thua")} {Math.Abs(net):#,0}"),
            rows[2].GetProperty("description").GetString());
        Assert.Equal(net, rows[2].GetProperty("exchangeValue").GetInt64());
    }

    [Fact]
    public async Task Avengers_history_its_pops_and_the_profiles_tell_its_spins_free_spins_and_stone_rounds()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "avhist01");
        var world = await WorldAsync(api, "avhist01");

        var stones = await world.SpinAsync(AvengerMachine.Gid, 100, TwentyLines, AvGauntlets);
        var frees = await world.SpinAsync(AvengerMachine.Gid, 100, TwentyLines, AvThreeFree);
        // A free spin, on the 20 lines that won it: three lines of Shield across Captain Marvel's covered reel.
        var free = await world.SpinAsync(AvengerMachine.Gid, 100, TwentyLines, AvShields);
        // The pop at another stake, paid: the pool's seed and 1% of the spin's 20,000.
        var pop = await world.SpinAsync(AvengerMachine.Gid, 1_000, TwentyLines, AvPop);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {stones}");
        Assert.InRange(bonus, 300, 4_800);

        // The bet history (DiabloBetHistoryView.ts:84-120): betting the line's stake, totalBet what left the wallet, 20 lines, money
        // the whole spin, the symbols as in sbs - the covered reel with them - and the lines it paid, the pop's among them.
        using var page = JsonDocument.Parse(await GetAsync(client, History(AvengerMachine.Gid, 0), access));
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items");
        Assert.Equal((pop, 1_000L, 20_000L, 20, 5_000_200L), Row(items[0]));
        Assert.Equal(AvPop, SymbolsOf(items[0]));
        Assert.Equal("""[{"id":0}]""", items[0].GetProperty("payoutLines").GetRawText());
        Assert.Equal((free, 100L, 0L, 20, 16_000L), Row(items[1]));
        Assert.Equal(AvShields, SymbolsOf(items[1]));
        Assert.Equal("""[{"id":0},{"id":7},{"id":15}]""", items[1].GetProperty("payoutLines").GetRawText());
        Assert.Equal((frees, 100L, 2_000L, 20, 0L), Row(items[2]));
        Assert.Equal("[]", items[2].GetProperty("payoutLines").GetRawText());
        Assert.Equal((stones, 100L, 2_000L, 20, bonus), Row(items[3]));
        Assert.Equal(AvGauntlets, SymbolsOf(items[3]));

        // "Lịch Sử Hũ" (DiabloJackpotHistoryView.ts:70-98): the pop, the pool it took, "Nổ Hũ".
        using var pops = JsonDocument.Parse(await GetAsync(client, Pops(AvengerMachine.Gid, 0), access));
        var popped = pops.RootElement.GetProperty("data");
        Assert.Equal(1, popped.GetProperty("count").GetInt64());
        var row = popped.GetProperty("items")[0];
        Assert.Equal(("avhist01x", 1_000L, 5_000_200L, "Nổ Hũ"), (row.GetProperty("displayName").GetString(), row.GetProperty("betting").GetInt64(), row.GetProperty("money").GetInt64(), row.GetProperty("description").GetString()));

        // The profile's game history, in the history's own words, "Avenger" and its code AV (AV13).
        using var profile = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3&limit=10&skip=0&assetName=gold", access));
        var rows = profile.RootElement.GetProperty("data").GetProperty("items");
        Assert.True(rows.GetArrayLength() >= 4);
        Assert.All(rows.EnumerateArray().Take(4), item => Assert.Equal("Avenger", item.GetProperty("serviceName").GetString()));
        Assert.Equal($"#AG{pop} - Cược 20,000, Kết quả : Nổ Hũ, Thắng 4,980,200", rows[0].GetProperty("description").GetString());
        Assert.Equal(4_980_200, rows[0].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#AG{free} - Quay miễn phí, Kết quả : 3 dòng, Thắng 16,000", rows[1].GetProperty("description").GetString());
        Assert.Equal($"#AG{frees} - Cược 2,000, Kết quả : 0 dòng, +5 lượt miễn phí, Thua 2,000", rows[2].GetProperty("description").GetString());
        var net = bonus - 2_000;
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"#AG{stones} - Cược 2,000, Kết quả : 0 dòng, vòng thưởng, {(net > 0 ? "Thắng" : "Thua")} {Math.Abs(net):#,0}"),
            rows[3].GetProperty("description").GetString());
        Assert.Equal(net, rows[3].GetProperty("exchangeValue").GetInt64());
    }

    [Fact]
    public async Task Hai_tacs_history_its_pops_and_the_profiles_tell_its_spins_its_chain_at_x2_and_its_treasure_hunt()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hthist01");
        var world = await WorldAsync(api, "hthist01");

        var hunt = await world.SpinAsync(HaiTacMachine.Gid, 1_000, HtLines, HtFlasks);
        var frees = await world.SpinAsync(HaiTacMachine.Gid, 1_000, HtLines, HtFiveFree);
        // A free spin of the chain takes no order (HT15): its grid is drawn as laid - four coins on every line, 80 line stakes, twice.
        var free = await world.FreeSpinAsync(HaiTacMachine.Gid, 1_000, HtLines, HtFreeTwoWilds);
        // The pop at another stake, paid: the pool's seed and 1% of the spin's 250,000, and Jackpot · Jackpot on two lines.
        var pop = await world.SpinAsync(HaiTacMachine.Gid, 10_000, HtLines, HtPop);
        var bonus = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {hunt}");
        Assert.InRange(bonus, 50_000, 10_000_000);

        // The bet history (BigCityBetHistoryView.ts:84-117): money the whole spin, totalBet what left the wallet - nothing for the free
        // spin - and the symbols as sbs, the stuck reels with them.
        using var page = JsonDocument.Parse(await GetAsync(client, History(HaiTacMachine.Gid, 0), access));
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items");
        Assert.Equal((pop, 10_000L, 250_000L, 25, 50_102_500L), Row(items[0]));
        Assert.Equal(HtPop, SymbolsOf(items[0]));
        Assert.Equal("""[{"id":0},{"id":15},{"id":16}]""", items[0].GetProperty("payoutLines").GetRawText());
        Assert.Equal((free, 1_000L, 0L, 25, 4_000_000L), Row(items[1]));
        Assert.Equal(HtFreeStuck, SymbolsOf(items[1]));
        Assert.Equal(25, items[1].GetProperty("payoutLines").GetArrayLength());
        Assert.Equal((frees, 1_000L, 25_000L, 25, 0L), Row(items[2]));
        Assert.Equal("[]", items[2].GetProperty("payoutLines").GetRawText());
        Assert.Equal((hunt, 1_000L, 25_000L, 25, bonus), Row(items[3]));
        Assert.Equal(HtFlasks, SymbolsOf(items[3]));

        // "Lịch Sử Hũ" (BigCityJackpotHistoryView.ts:70-98): the pop, the pool it took, "Nổ Hũ".
        using var pops = JsonDocument.Parse(await GetAsync(client, Pops(HaiTacMachine.Gid, 0), access));
        var popped = pops.RootElement.GetProperty("data");
        Assert.Equal(1, popped.GetProperty("count").GetInt64());
        var row = popped.GetProperty("items")[0];
        Assert.Equal(("hthist01x", 10_000L, 50_002_500L, "Nổ Hũ"), (row.GetProperty("displayName").GetString(), row.GetProperty("betting").GetInt64(), row.GetProperty("money").GetInt64(), row.GetProperty("description").GetString()));

        // The profile's game history, in the history's own words: "Hải Tặc", its code HT, ×2 on the chain's spin and on the one that won it (HT16).
        using var profile = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3&limit=10&skip=0&assetName=gold", access));
        var rows = profile.RootElement.GetProperty("data").GetProperty("items");
        Assert.True(rows.GetArrayLength() >= 4);
        Assert.All(rows.EnumerateArray().Take(4), item => Assert.Equal("Hải Tặc", item.GetProperty("serviceName").GetString()));
        Assert.Equal($"#HT{pop} - Cược 250,000, Kết quả : Nổ Hũ, Thắng 49,852,500", rows[0].GetProperty("description").GetString());
        Assert.Equal($"#HT{free} - Quay miễn phí ×2, Kết quả : 25 dòng, Thắng 4,000,000", rows[1].GetProperty("description").GetString());
        Assert.Equal(4_000_000, rows[1].GetProperty("exchangeValue").GetInt64());
        Assert.Equal($"#HT{frees} - Cược 25,000, Kết quả : 0 dòng, +8 lượt miễn phí ×2, Thua 25,000", rows[2].GetProperty("description").GetString());
        var net = bonus - 25_000;
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"#HT{hunt} - Cược 25,000, Kết quả : 0 dòng, vòng thưởng, {(net > 0 ? "Thắng" : "Thua")} {Math.Abs(net):#,0}"),
            rows[3].GetProperty("description").GetString());
    }

    /// <summary>A bet history row: sessionId, betting, totalBet, numLines, money.</summary>
    private static (long, long, long, int, long) Row(JsonElement item) => (
        item.GetProperty("sessionId").GetInt64(),
        item.GetProperty("betting").GetInt64(),
        item.GetProperty("totalBet").GetInt64(),
        item.GetProperty("numLines").GetInt32(),
        item.GetProperty("money").GetInt64());

    private static string Top(short game, int skip) => $"/gw/sa/?command=fetchTopSlotMachine&gameId={game}&limit=6&skip={skip}";

    private static short[] SymbolsOf(JsonElement item) => [.. item.GetProperty("symbols").EnumerateArray().Select(symbol => (short)symbol.GetInt32())];

    private static async Task<SpinWorld> WorldAsync(ApiOverDatabase api, string username)
    {
        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new[] { ThanTaiClassicMachine.Gid, ThuyCungMachine.Gid, AvengerMachine.Gid, HaiTacMachine.Gid, MiniPokerMachine.Gid })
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

    /// <summary>
    /// A player's spins, each laid as an operator would order it, or for a free spin of a chain - which takes no order - drawn as laid;
    /// X2's picks, each a win.
    /// </summary>
    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private static readonly IConfiguration SignUpClosed =
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build();

        private readonly Draws _draws = new();

        private SlotSpinStore? _store;

        private SlotSpinStore Store => _store ??= new(db.App, db.Ledger, TimeProvider.System, _draws, SignUpClosed);

        private readonly SlotGambleStore _gambles = new(db.App, db.Ledger, TimeProvider.System, new Wins(), SignUpClosed, TimeSpan.Zero);

        /// <summary>One pick of the latest spin's win, won, then a stop: what the stop paid.</summary>
        public async Task<long?> GambleOnceAndStopAsync()
        {
            var picked = (await _gambles.PickAsync(new SlotGambleOrder(await _gambles.NextGambleIdAsync(Ct), player, login, ThanTaiClassicMachine.Gid), Ct)).Picked!;
            Assert.True(picked.Won);
            return await _gambles.CollectAsync(player, ThanTaiClassicMachine.Gid, SlotGambleCollector.Player, Ct);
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

            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player, login, stake, lines);
            return (await Store.SpinAsync(spin, Ct)).Taken!.SpinId;
        }

        /// <summary>A free spin of a chain, its grid drawn as laid cell by cell, as LineGrid.Draw takes it from the chain's own reels.</summary>
        public async Task<long> FreeSpinAsync(short game, long stake, int[] lines, short[] laid)
        {
            _draws.Lay(HaiTacMachine.FreeReels, laid);
            var spin = new SlotSpinOrder(await Store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player, login, stake, lines);
            var taken = (await Store.SpinAsync(spin, Ct)).Taken!;
            Assert.True(taken.Free);
            return taken.SpinId;
        }

        /// <summary>The draws laid, then the operating system's generator for every other draw (a bonus round's).</summary>
        private sealed class Draws : IRandomSource
        {
            private readonly Queue<int> _laid = new();
            private readonly CryptoRandomSource _rest = new();

            public void Lay(IReadOnlyList<WeightedSymbols> reels, short[] grid)
            {
                for (var at = 0; at < grid.Length; at++)
                {
                    var index = 0;
                    foreach (var (symbol, weight) in reels[at % 5].Weights)
                    {
                        if (symbol == grid[at])
                        {
                            break;
                        }

                        index += weight;
                    }

                    _laid.Enqueue(index);
                }
            }

            public int NextBelow(int exclusiveMax) => _laid.TryDequeue(out var draw) ? draw : _rest.NextBelow(exclusiveMax);
        }

        /// <summary>Every pick a win.</summary>
        private sealed class Wins : IRandomSource
        {
            public int NextBelow(int exclusiveMax) => 0;
        }
    }
}

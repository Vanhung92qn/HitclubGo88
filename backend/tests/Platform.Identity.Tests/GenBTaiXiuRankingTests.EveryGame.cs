using System.Globalization;
using System.Text;
using System.Text.Json;
using Games.Slots;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Every game's ranking with its virtual people (chat 13; the owner, 2026-12-26) through the real API on a real database: the "Tổng thắng" tab's
/// games by day and week (<c>GET top/{gid}/…/win</c>), the day tops' (<c>POST dua_top_tx?gid=</c>), Aviator's by the day it asks. Each board is
/// twenty rows of its own racers; a real player stands at its real net among them; a game without racers shows its real players alone.
/// </summary>
public sealed partial class GenBTaiXiuRankingTests
{
    // What each popup asks with, and the game behind it.
    private static readonly (string Gid, short GameId)[] WinsTabs =
        [("vgmn_100", 100), ("vgmn_101", 2100), ("vgcg_9", 2009), ("vgcg_14", 2012), ("vgmn_97", 3012), ("vgmn_99", 601), ("vgmn_89", 602),
         ("vgmn_110", 2305)];

    private static readonly (string Gid, short GameId)[] DayTops =
        [("vgmn_199", 199), ("vgmn_202", 2202), ("vgmn_206", 206), ("vgcg_1", 2001), ("vgcg_2", 2002), ("vgcg_4", 2004), ("vgcg_5", 2005),
         ("vgcg_6", 6), ("vgcg_7", 2007), ("vgcg_8", 2008), ("vgcg_11", 3001), ("vgcg_15", 604), ("vgcg_18", 603)];

    /// <summary>The popups with the date picker: Aviator's, Đào Vàng's and Plinko's.</summary>
    private static readonly (string Gid, short GameId)[] DatedTops = [("vgmn_221", 2506), ("vgmn_230", 607), ("vgs_270", 608)];

    [Fact]
    public async Task Every_games_board_is_twenty_rows_of_its_own_racers_with_the_real_players_at_their_real_nets()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var today = Calendar.BusinessDayOf(now);
        var monday = BusinessCalendar.WeekStartOf(today);
        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        short[] ranked = [.. WinsTabs.Select(tab => tab.GameId), .. DayTops.Select(top => top.GameId), .. DatedTops.Select(top => top.GameId)];
        await LayRowsForAsync(api.Db, ranked);
        await LayVersionAsync(api.Db, topOn: true, guests: 100, string.Join(", ", ranked));

        // A wins at Xóc Đĩa, at Mậu Binh and at Live Tài Xỉu, just under the second racer of each; B loses at all three; a bot wins more than A
        // at Mậu Binh and is in nobody's ranking.
        var a = await SignUpAsync(api, "rankev01", "rankshowe1");
        var b = await SignUpAsync(api, "rankev02", "rankshowe2");
        var xocDiaNet = (await RacersAsync(api.Db, now, today, 2009))[1].Won - 1_000;
        var cardNet = (await RacersAsync(api.Db, now, today, 2004))[1].Won - 1_000;
        var liveNet = (await RacersAsync(api.Db, now, today, 2305))[1].Won - 1_000;
        await LayXocDiaAndCardsAsync(api.Db, bounds.Midday, a.PlayerId, b.PlayerId, xocDiaNet, cardNet);
        await LayLiveAsync(api.Db, bounds.Midday, a.PlayerId, b.PlayerId, liveNet);

        var seen = new Dictionary<string, HashSet<long>>();
        foreach (var (gid, gameId) in WinsTabs)
        {
            (long, string, long)[] real = gameId switch
            {
                2009 => [(a.PlayerId, "rankshowe1", xocDiaNet)],
                2305 => [(a.PlayerId, "rankshowe1", liveNet)],
                _ => [],
            };
            var (day, _) = await RankingAsync(client, a.Session, $"top/{gid}/daily/win");
            var (week, _) = await RankingAsync(client, a.Session, $"top/{gid}/weekly/win");
            var (expectedDay, expectedWeek) = (Mixed(real, await RacersAsync(api.Db, now, today, gameId)), Mixed(real, await RacersAsync(api.Db, now, monday, gameId)));
            seen[gid] = [.. expectedDay.Select(row => row.PlayerId)];
            if (gameId is 601 or 602)
            {
                // Popups of their own, whose rows are {fullname, total} (HOP-DONG-BAT-MON.md §10, HOP-DONG-TAM-HOA.md §10).
                Assert.Equal(expectedDay.Select(row => (row.DisplayName, row.Net)), TotalsOf(day));
                Assert.Equal(expectedWeek.Select(row => (row.DisplayName, row.Net)), TotalsOf(week));
                continue;
            }

            AssertRanking(day, expectedDay);
            AssertRanking(week, expectedWeek);
        }

        foreach (var (gid, gameId) in DayTops)
        {
            (long, string, long)[] real = gameId == 2004 ? [(a.PlayerId, "rankshowe1", cardNet)] : [];
            using var day = await DayTopAsync(client, a.Session, gid);
            seen[gid] = Ids(day);
            if (gameId is 199 or 2202 or 206)
            {
                // A virtual jackpot of today, if this day has one, puts its winner among the racers (the test below).
                var nets = NetsOf(day).Select(row => row.Net).ToList();
                Assert.Equal(nets.OrderDescending(), nets);
                continue;
            }

            AssertRanking(day, Mixed(real, await RacersAsync(api.Db, now, today, gameId)));
        }

        // Twenty rows each; A third of the three it won at; no board a copy of another.
        Assert.Equal(WinsTabs.Length + DayTops.Length, seen.Count);
        Assert.All(seen, board => Assert.Equal(20, board.Value.Count));
        Assert.All(seen, board => Assert.Equal(board.Key is "vgcg_9" or "vgcg_4" or "vgmn_110", board.Value.Contains(a.PlayerId)));
        Assert.All(seen, board => Assert.DoesNotContain(b.PlayerId, board.Value));
        Assert.Equal(seen.Count, seen.Values.Select(ids => string.Join(',', ids.Order())).Distinct().Count());

        // Aviator, Đào Vàng and Plinko: the day their picker names — yesterday's board stands as it ended.
        var yesterday = today.AddDays(-1);
        foreach (var (gid, gameId) in DatedTops)
        {
            using var dated = await DayTopAsync(client, a.Session, gid, $"&date={yesterday.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)}");
            if (gameId == 608)
            {
                // Plinko's virtual jackpot of that day, if it had one, put its winner among the racers (the test below).
                var nets = NetsOf(dated).Select(row => row.Net).ToList();
                Assert.Equal(20, nets.Count);
                Assert.Equal(nets.OrderDescending(), nets);
                continue;
            }

            var racers = await RacersAsync(api.Db, now, yesterday, gameId, yesterday);
            Assert.Equal(20, racers.Count);
            Assert.Equal(racers.Select(racer => (racer.PlayerId, racer.Won)), NetsOf(dated));
        }

        // Later in the day every row stands where it stood or higher.
        var before = NetsOf(await DayTopAsync(client, a.Session, "vgmn_199")).ToDictionary(row => row.PlayerId, row => row.Net);
        clock.Advance(TimeSpan.FromMinutes(45));
        var after = NetsOf(await DayTopAsync(client, a.Session, "vgmn_199")).ToDictionary(row => row.PlayerId, row => row.Net);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(after, row => Assert.True(row.Value >= before[row.Key]));
        Assert.True(after.Values.Sum() > before.Values.Sum());
    }

    [Fact]
    public async Task The_jackpot_tab_of_the_six_games_that_have_it_is_their_real_shares_among_their_racers()
    {
        var now = EveningOfToday();
        var bounds = Bounds.Of(now);
        var today = Calendar.BusinessDayOf(now);
        var monday = BusinessCalendar.WeekStartOf(today);
        await using var api = await ApiAsync(new MovableClock(now));
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayRowsForAsync(api.Db, [Classic, 2009, 2012, 2305, 324, 327]);
        await LayVersionAsync(api.Db, topOn: true, guests: 100, "100, 2009, 2012, 2305, 324, 327");
        var a = await SignUpAsync(api, "rankev31", "rankshowh1");

        // A's share of a pop of Xóc Đĩa, of Live Tài Xỉu and of Baccarat Live today, just under the second racer; one of Bầu Cua's below every
        // racer; none at Tài Xỉu. At Tài Xỉu Jackpot it is a name of the virtual table, one that races nowhere on the board.
        var thirds = new Dictionary<short, long>();
        foreach (var gameId in new short[] { 2009, 2305, 324, 327 })
        {
            thirds[gameId] = (await RacersAsync(api.Db, now, today, gameId, board: CrowdTopBoard.Jackpots))[1].Won - 1;
        }

        var racing = (await RacersAsync(api.Db, now, monday, 327, board: CrowdTopBoard.Jackpots)).Select(racer => racer.PlayerId).ToHashSet();
        var guest = Enumerable.Range(0, 100).Select(place => FirstCrowdId + place).First(id => !racing.Contains(id));
        await LayLivePopAsync(api.Db, 324, bounds.Midday, a.PlayerId, "rankshowh1", thirds[324], wallet: true);
        await LayLivePopAsync(api.Db, 327, bounds.Midday, guest, "khachc5", thirds[327], wallet: false);

        await LayPopsAsync(api.Db, [
            new(2009, bounds.Midday, 2, [(a.PlayerId, "rankshowh1", thirds[2009])]),
            new(2012, bounds.Midday, 2, [(a.PlayerId, "rankshowh1", 1)]),
            new(2305, bounds.Midday, 2, [(a.PlayerId, "rankshowh1", thirds[2305])])]);

        foreach (var (gid, gameId) in new[]
                 {
                     ("vgmn_100", Classic), ("vgcg_9", (short)2009), ("vgcg_14", (short)2012), ("vgmn_110", (short)2305),
                     ("lctp_baccarat_77778", (short)324), ("lctp_sicbo_77782", (short)327),
                 })
        {
            var (taker, name) = gameId == 327 ? (guest, "khachc5") : (a.PlayerId, "rankshowh1");
            (long, string, long)[] real = thirds.TryGetValue(gameId, out var third) ? [(taker, name, third)] : [];
            var (day, _) = await RankingAsync(client, a.Session, $"top-jp/{gid}/daily");
            var (week, _) = await RankingAsync(client, a.Session, $"top-jp/{gid}/weekly");
            var expectedDay = Mixed(real, await RacersAsync(api.Db, now, today, gameId, board: CrowdTopBoard.Jackpots));
            Assert.Equal(20, expectedDay.Length);
            Assert.Equal(thirds.ContainsKey(gameId) ? 2 : -1, Array.FindIndex(expectedDay, row => row.PlayerId == taker));
            AssertRanking(day, expectedDay);
            AssertRanking(week, Mixed(real, await RacersAsync(api.Db, now, monday, gameId, board: CrowdTopBoard.Jackpots)));
        }

        // The C5 tables whose popup hides the tab: a game not served.
        AssertRanking((await RankingAsync(client, a.Session, "top-jp/lctp_sicbo_77783/daily")).Reply);
    }

    [Fact]
    public async Task The_jackpot_histories_have_virtual_pops_and_each_days_winners_stand_on_that_days_board()
    {
        // The evening of the first day from today on which Mini Poker, Kim Cương, Trên Dưới and Plinko all pop: when they do is no name's matter.
        var today = Calendar.BusinessDayOf(TimeProvider.System.GetUtcNow());
        VirtualName[] anyone = [new(1, "x", DateTimeOffset.MinValue)];
        var pools = new[] { 100L, 1_000, 10_000 }.Select((stake, place) => new VirtualPool(stake, 5_000 * stake, place)).ToList();
        var updown = new[] { 1_000L, 10_000, 50_000, 100_000, 500_000 }.Select((stake, place) => new VirtualPool(stake, 20 * stake, place)).ToList();
        var plinko = new[] { 100L, 500, 1_000, 5_000, 10_000 }.Select((stake, place) => new VirtualPool(stake, 5_000 * stake, place)).ToList();
        IEnumerable<VirtualWin>[] histories =
        [
            pools.SelectMany(pool => SlotVirtualBoard.Pops(SlotMachines.Of(199)!, pool, anyone, today.AddDays(200), Calendar.StartOf)),
            pools.SelectMany(pool => SlotVirtualBoard.Pops(SlotMachines.Of(2202)!, pool, anyone, today.AddDays(200), Calendar.StartOf)),
            updown.SelectMany(pool => SlotVirtualBoard.Pops(206, TrenDuoiVirtualPops.PopsPerDay, pool, anyone, today.AddDays(200), Calendar.StartOf)),
            plinko.SelectMany(pool => SlotVirtualBoard.Pops(608, PlinkoVirtualPops.PopsPerDay, pool, anyone, today.AddDays(200), Calendar.StartOf)),
        ];
        var popDays = histories.Select(pops => pops.Where(pop => pop.At < Calendar.StartOf(Calendar.BusinessDayOf(pop.At)).AddHours(20))
            .Select(pop => Calendar.BusinessDayOf(pop.At)).ToHashSet()).ToList();
        var day = Enumerable.Range(0, 200).Select(today.AddDays).First(each => popDays.All(days => days.Contains(each)));
        var now = Calendar.StartOf(day).AddHours(20);

        var clock = new MovableClock(now);
        await using var api = await ApiAsync(clock);
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayVersionAsync(api.Db, topOn: true, guests: 100, "199, 2202, 206, 608");
        var a = await SignUpAsync(api, "rankev21", "rankshowg1");

        foreach (var (asked, gid) in new[] { ("199", "vgmn_199"), ("202", "vgmn_202"), ("206", "vgmn_206"), ("270", "vgs_270"), ("204", null) })
        {
            var (rows, total) = await JackpotsAsync(client, asked, 0);
            Assert.True(total > 20, $"{asked}: {total} pops");
            Assert.Equal(13, rows.Count);
            Assert.Equal(rows.OrderByDescending(row => row.At), rows);
            Assert.All(rows, row => Assert.True(row.At <= now && row.Jackpot > 0 && row.SessionId > 0 && row.Name.StartsWith("duatop", StringComparison.Ordinal)));
            Assert.All(rows, row => Assert.Equal(asked is not ("206" or "270"), row.HasSymbols));
            Assert.All(rows, row => Assert.Equal(asked == "204", row.PaidLines > 0));
            // Plinko's cell reads what the spin staked: its level on 10, 30 or 60 balls, or 0, which it words "Thử vận may".
            Assert.All(rows, row => Assert.True(asked == "270" ? row.TotalBet is 0 || row.TotalBet / row.Stake is 10 or 30 or 60 : row.TotalBet is null));
            var (next, _) = await JackpotsAsync(client, asked, 13);
            Assert.True(next.Count > 0 && next[0].At <= rows[^1].At);

            if (gid is not null)
            {
                using var board = await DayTopAsync(client, a.Session, gid);
                var nets = board.RootElement.GetProperty("data").EnumerateArray()
                    .ToDictionary(row => row.GetProperty("fullname").GetString()!, row => row.GetProperty("game_winlost").GetInt64());
                Assert.Equal(20, nets.Count);
                var won = rows.Where(row => row.At >= Calendar.StartOf(day)).ToList();
                Assert.NotEmpty(won);
                Assert.All(won, row => Assert.True(nets[row.Name] >= row.Jackpot, $"{asked}: {row.Name} took {row.Jackpot}"));
            }
        }

        // The top switched off: Trên Dưới's and Plinko's virtual pops go with it.
        await LayVersionAsync(api.Db, topOn: false, guests: 100, "199, 2202, 206, 608");
        clock.Advance(RacersReadEvery + TimeSpan.FromSeconds(1));
        Assert.Equal(0, (await JackpotsAsync(client, "206", 0)).Total);
        Assert.Equal(0, (await JackpotsAsync(client, "270", 0)).Total);
        Assert.True((await JackpotsAsync(client, "199", 0)).Total > 20);
    }

    private sealed record PopRow(DateTimeOffset At, string Name, long Stake, long Jackpot, long SessionId, bool HasSymbols, int PaidLines, long? TotalBet);

    /// <summary>A page of 13 of the jackpot history, as T074/SlotLSHView asks for it: no session.</summary>
    private static async Task<(List<PopRow> Rows, long Total)> JackpotsAsync(HttpClient client, string game, int offset)
    {
        using var reply = JsonDocument.Parse(await client.GetStringAsync(new Uri($"/api/history/jackpots?game_id={game}&offset={offset}&limit=13", UriKind.Relative), Ct));
        var data = reply.RootElement;
        return ([.. data.GetProperty("data").EnumerateArray().Select(row => (At: row.GetProperty("timestamp").GetInt64(), Content: row.GetProperty("content")))
            .Select(row => new PopRow(
                DateTimeOffset.FromUnixTimeMilliseconds(row.At),
                row.Content.GetProperty("displayName").GetString()!,
                row.Content.GetProperty("betting").GetInt64(),
                row.Content.GetProperty("jackpot").GetInt64(),
                row.Content.GetProperty("sessionId").GetInt64(),
                row.Content.TryGetProperty("symbols", out var symbols) && symbols.ValueKind == JsonValueKind.Array && symbols.GetArrayLength() > 0,
                row.Content.TryGetProperty("jpWL", out var lines) && lines.ValueKind == JsonValueKind.Array ? lines.GetArrayLength() : 0,
                row.Content.TryGetProperty("totalBet", out var staked) ? staked.GetInt64() : null))], data.GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task A_game_without_racers_shows_its_real_players_alone()
    {
        var now = EveningOfToday();
        await using var api = await ApiAsync(new MovableClock(now));
        var client = api.CreateClient();
        await LayCrowdAsync(api.Db);
        await LayTopVersionAsync(api.Db, topOn: true);
        var a = await SignUpAsync(api, "rankev11", "rankshowf1");
        var b = await SignUpAsync(api, "rankev12", "rankshowf2");
        await LayXocDiaAndCardsAsync(api.Db, Bounds.Of(now).Midday, a.PlayerId, b.PlayerId, 7_000, 9_000);

        var (day, _) = await RankingAsync(client, a.Session, "top/vgcg_9/daily/win");
        AssertRanking(day, (a.PlayerId, "rankshowf1", 7_000));
        using var cards = await DayTopAsync(client, a.Session, "vgcg_4");
        AssertRanking(cards, (a.PlayerId, "rankshowf1", 9_000));
        using var poker = await DayTopAsync(client, a.Session, "vgcg_6");
        AssertRanking(poker);
    }

    private static HashSet<long> Ids(JsonDocument reply) => [.. NetsOf(reply).Select(row => row.PlayerId)];

    private static List<(long PlayerId, long Net)> NetsOf(JsonDocument reply) =>
        [.. reply.RootElement.GetProperty("data").EnumerateArray().Select(row => (
            long.Parse(row.GetProperty("uid").GetString()!, CultureInfo.InvariantCulture), row.GetProperty("game_winlost").GetInt64()))];

    private static List<(string DisplayName, long Net)> TotalsOf(JsonDocument reply) =>
        [.. reply.RootElement.GetProperty("data").EnumerateArray().Select(row => (row.GetProperty("fullname").GetString()!, row.GetProperty("total").GetInt64()))];

    /// <summary>As PopupXepHangGame sends it (GenBBoardsTests).</summary>
    private static async Task<JsonDocument> DayTopAsync(HttpClient client, string session, string gid, string more = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/history/top?type=turnover&from=0&size=20&gid={gid}{more}", UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        using var response = await client.SendAsync(request, Ct);
        return await ReadAsync(response);
    }

    /// <summary>A row of the newest bot settings for each game that has none yet, taking no name: what <see cref="LayVersionAsync"/> copies.</summary>
    private static Task LayRowsForAsync(TestDatabase db, IReadOnlyList<short> games) =>
        ReplicaAsync(db, $"""
            INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers)
            SELECT v.version, g.id, true, 0, 20, 0, 20, (SELECT s.day_permille FROM game.bot_game_settings AS s WHERE s.version = v.version LIMIT 1), 0
              FROM (SELECT max(version) AS version FROM game.bot_settings_version) AS v, unnest(ARRAY[{string.Join(", ", games)}]::smallint[]) AS g (id)
                ON CONFLICT DO NOTHING;
            """);

    /// <summary>
    /// A settled round of Xóc Đĩa 2009 and one of Mậu Binh 2004 at <paramref name="at"/>, their triggers off: <paramref name="winner"/> above by
    /// the nets given, <paramref name="loser"/> below; at the card table a bot (an actor of kind 2) above both.
    /// </summary>
    private static async Task LayXocDiaAndCardsAsync(TestDatabase db, DateTimeOffset at, long winner, long loser, long xocDiaNet, long cardNet)
    {
        var settled = Text(at);
        await ReplicaAsync(db, $"""
            INSERT INTO game.xocdia_round (id, game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           closed_at, settled_at, coin1, coin2, coin3, coin4, result_key, md5) OVERRIDING SYSTEM VALUE
            SELECT 900001, 2009, 1, 1, 3, 100, t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds',
                   t + interval '31 seconds', t + interval '23 seconds', t + interval '23.5 seconds', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
              FROM (SELECT '{settled}'::timestamptz AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed;
            INSERT INTO game.xocdia_round_player (round_id, player_id, stake, returned, first_bet_at)
            VALUES (900001, {winner}, 1000, {1_000 + xocDiaNet}, '{settled}'), (900001, {loser}, 1000, 0, '{settled}');

            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, status, stake, hold, dealt, rake_bp, rules_version,
                                         parameters, held_at, ended_at, collected, rake, record_format, record) OVERRIDING SYSTEM VALUE
            VALUES (900001, 1, 2004, 1, 1, 2, 100, 1000, 3, 0, 1, jsonb_build_object(), '{settled}', '{settled}', 0, 0, 1, '\x00'::bytea);
            INSERT INTO game.card_round_seat (round_id, seat, player_id, actor_kind, login_id, hold, net, rake, balance_after, turns, machine_turns)
            VALUES (900001, 0, {winner}, 1, 1, 1000, {cardNet}, 0, 1000, 1, 0),
                   (900001, 1, {loser}, 1, 1, 1000, -500, 0, 1000, 1, 0),
                   (900001, 2, {FirstCrowdId}, 2, NULL, 1000, {cardNet * 2}, 0, 1000, 1, 0);
            """);
    }

    /// <summary>
    /// Live Tài Xỉu 2305's rounds as they ended at <paramref name="at"/>, their triggers off: one settled, <paramref name="winner"/> above by the
    /// net given and <paramref name="loser"/> below; one refunded, which moves nothing.
    /// </summary>
    private static async Task LayLiveAsync(TestDatabase db, DateTimeOffset at, long winner, long loser, long net)
    {
        var settled = Text(at);
        await ReplicaAsync(db, $"""
            INSERT INTO game.live_bet_round (id, game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, voided_at,
                                             void_reason, result_raw, rake_bp) OVERRIDING SYSTEM VALUE
            SELECT r.id, 2305, r.id, r.status, t - interval '40 seconds', t - interval '10 seconds', t - interval '9 seconds', t - interval '10 seconds',
                   CASE WHEN r.status = 3 THEN t END, CASE WHEN r.status = 4 THEN t END, CASE WHEN r.status = 4 THEN 1 END,
                   CASE WHEN r.status = 3 THEN '456' END, CASE WHEN r.status = 3 THEN 0 END
              FROM (SELECT '{settled}'::timestamptz AS t) AS fixed, (VALUES (900001::bigint, 3::smallint), (900002, 4)) AS r (id, status);
            INSERT INTO game.live_bet_player (round_id, player_id, stake, returned, rake, first_bet_at)
            VALUES (900001, {winner}, 1000, {1_000 + net}, 0, '{settled}'), (900001, {loser}, 1000, 0, 0, '{settled}'),
                   (900002, {loser}, 5000, {net * 3}, 0, '{settled}');
            """);
    }

    /// <summary>
    /// Two pops of a C5 table's jackpot decided at <paramref name="at"/>, their triggers off: one shared, the name given its part of it; one that
    /// was not shared (nobody on its gates), whose rows count for nobody.
    /// </summary>
    private static Task LayLivePopAsync(TestDatabase db, short gameId, DateTimeOffset at, long person, string name, long won, bool wallet) =>
        ReplicaAsync(db, $"""
            INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason, decided_at)
            VALUES ({gameId}, 1, {gameId}001, ARRAY[1]::smallint[], 'A', '3,3', {won}, 1000, {(wallet ? won : 0)}, 0, '{Text(at)}'),
                   ({gameId}, 2, {gameId}002, ARRAY[1]::smallint[], 'A', '3,3', {won}, 0, 0, 5, '{Text(at)}');
            INSERT INTO game.live_jackpot_share (game_id, session_id, wallet, person_id, name, stake, won)
            VALUES ({gameId}, 1, {wallet}, {person}, '{name}', 1000, {won}), ({gameId}, 2, {wallet}, {person}, '{name}', 1000, {won});
            """);
}

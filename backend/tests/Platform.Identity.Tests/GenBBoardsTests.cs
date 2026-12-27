using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Games.Slots;
using Games.Slots.KimCuong.AnyTwo;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B mini games' boards (Pha 3, C7b; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.5) through the real API of a hitclub portal, on
/// a real database: the jackpot history (<c>GET {jackpot_history_url}?game_id=N&amp;offset=&amp;limit=</c>, no session, as T074/SlotLSHView
/// sends it) and the ranking (<c>POST {dua_top_tx}?type=turnover&amp;from=0&amp;size=20&amp;gid=vgmn_N</c>, the session in X-TOKEN, as
/// T611/PopupXepHangGame sends it), for Mini Poker, Kim Cương and Trên Dưới. Every key as the cells read it, every number against the rows
/// written, and a player named by its display name alone: no reply holds a login name at any byte.
/// </summary>
public sealed class GenBBoardsTests(PostgresFixture fixture)
{
    private const string Password = "secret123";

    /// <summary>A pair of queens (2.5 times the stake back) and a hand that pays nothing: Mini Poker's card codes (SlotEndpointContractTests).</summary>
    private static readonly short[] Queens = [44, 45, 28, 22, 9];
    private static readonly short[] Nothing = [4, 13, 22, 31, 36];

    /// <summary>Nine Reds: every line of Kim Cương AnyTwo pays three of a kind.</summary>
    private static readonly short[] NineReds = [.. Enumerable.Repeat(KimCuongAnyTwoMachine.Red, 9)];

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>A reply written again with nothing escaped that need not be: what a login name would read as.</summary>
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_jackpot_history_lists_each_games_pops_newest_first_by_display_name_with_no_session()
    {
        await using var api = await ApiAsync(null);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "boardpop01", "boardshowp1");
        var other = await SignUpAsync(api, "boardpop02", "boardshowp2");
        var mine = await SpinWorldAsync(api, me.PlayerId);
        var theirs = await SpinWorldAsync(api, other.PlayerId);

        // Mini Poker: a spin that does not pop, my pop, then theirs. Kim Cương (202 to its client, 2202 here): my pop.
        await mine.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens);
        var myPoker = await mine.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], null);
        var theirPoker = await theirs.SpinAsync(MiniPokerMachine.Gid, 100, [0], null);
        var myDiamonds = await mine.SpinAsync(SlotMachines.KimCuongAnyTwoGid, 100, [0, 1, 2], null);
        Assert.Equal(3L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE jackpot_won > 0"));

        // Trên Dưới: two sessions that won the jackpot, one that did not.
        await TrenDuoiSessionAsync(api.Db, 21, me.PlayerId, stake: 10_000, status: 3, credit: 0, jackpot: 500_000, "2026-12-14T02:00:00Z", "2026-12-14T02:01:00Z");
        await JackpotStepAsync(api.Db, 21, 500_000, "2026-12-14T02:00:40Z");
        await TrenDuoiSessionAsync(api.Db, 22, other.PlayerId, stake: 1_000, status: 2, credit: 9_000, jackpot: null, "2026-12-14T02:02:00Z", "2026-12-14T02:03:00Z");
        await TrenDuoiSessionAsync(api.Db, 23, other.PlayerId, stake: 1_000, status: 2, credit: 4_000, jackpot: 1_234_567, "2026-12-14T02:04:00Z", "2026-12-14T02:06:00Z");
        await JackpotStepAsync(api.Db, 23, 1_234_567, "2026-12-14T02:05:10Z");

        var raws = new List<string>();

        var (poker, pokerRaw) = await JackpotsAsync(client, "199", offset: 0, limit: 6);
        raws.Add(pokerRaw);
        var (pokerRows, pokerTotal) = AssertJackpotPage(poker);
        Assert.Equal(2, pokerTotal);
        Assert.Equal(2, pokerRows.Count);
        await AssertSlotPopAsync(api, pokerRows[0], theirPoker, "boardshowp2", 100, 199);
        await AssertSlotPopAsync(api, pokerRows[1], myPoker, "boardshowp1", 1_000, 199);

        // A page of one, skipping one: the older pop, the same total.
        var (second, secondRaw) = await JackpotsAsync(client, "199", offset: 1, limit: 1);
        raws.Add(secondRaw);
        var (secondRows, secondTotal) = AssertJackpotPage(second);
        Assert.Equal(2, secondTotal);
        Assert.Equal(myPoker, Assert.Single(secondRows).GetProperty("content").GetProperty("sessionId").GetInt64());

        var (diamonds, diamondsRaw) = await JackpotsAsync(client, "202", offset: 0, limit: 5);
        raws.Add(diamondsRaw);
        var (diamondRows, diamondTotal) = AssertJackpotPage(diamonds);
        Assert.Equal(1, diamondTotal);
        await AssertSlotPopAsync(api, Assert.Single(diamondRows), myDiamonds, "boardshowp1", 100, 202);

        var (updown, updownRaw) = await JackpotsAsync(client, "206", offset: 0, limit: 6);
        raws.Add(updownRaw);
        var (updownRows, updownTotal) = AssertJackpotPage(updown);
        Assert.Equal(2, updownTotal);
        AssertTrenDuoiPop(updownRows[0], 23, "boardshowp2", 1_000, 1_234_567, "2026-12-14T02:05:10Z");
        AssertTrenDuoiPop(updownRows[1], 21, "boardshowp1", 10_000, 500_000, "2026-12-14T02:00:40Z");

        // A game the history does not serve is an empty page: the slot's own number, a name, nothing.
        foreach (var game in new[] { "100", "2202", "vgmn_199", "", "abc" })
        {
            var (empty, emptyRaw) = await JackpotsAsync(client, game, offset: 0, limit: 6);
            raws.Add(emptyRaw);
            var (rows, total) = AssertJackpotPage(empty);
            Assert.Empty(rows);
            Assert.Equal(0, total);
        }

        AssertNoLoginName(raws, "boardpop01", "boardpop02");
    }

    /// <summary>
    /// Plinko's own board (docs/cong/go88/HOP-DONG-PLINKO.md §12): the spins of 608 whose jackpot paid, newest first, asked with
    /// the client's 270. A spin that did not pop is not here; the mini game a won "Thử Vận May" opened is, and its row says
    /// <c>totalBet</c> 0 — the one thing the cell words instead of printing (go88 T648/LSHPlinkoItem.ts:29-33). Every key as that
    /// cell reads it, and no login name at any byte.
    /// </summary>
    [Fact]
    public async Task The_jackpot_history_of_plinko_is_its_popped_spins_newest_first_and_words_a_try_by_its_total_bet()
    {
        await using var api = await ApiAsync(null);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "boardpk01", "boardshowpk1");
        var other = await SignUpAsync(api, "boardpk02", "boardshowpk2");
        await OpenPlinkoAsync(api.Db);

        // A paid spin that did not pop, my paid spin that did, and their won "Thử Vận May", which stakes nothing and pops.
        await PlinkoSpinAsync(api.Db, 9001, me.PlayerId, kind: 1, stake: 1_000, balls: 10, jackpot: 0, at: "2026-12-20T01:00:00Z");
        await PlinkoSpinAsync(api.Db, 9002, me.PlayerId, kind: 1, stake: 1_000, balls: 10, jackpot: 5_000_000, at: "2026-12-20T01:01:00Z");
        await PlinkoSpinAsync(api.Db, 9003, other.PlayerId, kind: 2, stake: 500, balls: 0, jackpot: 2_500_000, at: "2026-12-20T01:02:00Z");

        var raws = new List<string>();
        var (board, boardRaw) = await JackpotsAsync(client, "270", offset: 0, limit: 6);
        raws.Add(boardRaw);
        var (rows, total) = AssertJackpotPage(board);
        Assert.Equal(2, total);
        Assert.Equal(2, rows.Count);
        await AssertPlinkoPopAsync(api, rows[0], 9003, "boardshowpk2", stake: 500, totalBet: 0);
        await AssertPlinkoPopAsync(api, rows[1], 9002, "boardshowpk1", stake: 1_000, totalBet: 10_000);

        // A page of one, skipping one: the older pop, the same total.
        var (second, secondRaw) = await JackpotsAsync(client, "270", offset: 1, limit: 1);
        raws.Add(secondRaw);
        var (secondRows, secondTotal) = AssertJackpotPage(second);
        Assert.Equal(2, secondTotal);
        Assert.Equal(9002L, Assert.Single(secondRows).GetProperty("content").GetProperty("sessionId").GetInt64());

        // 608 is what it runs as, not what its client asks with: the board answers 270 alone.
        var (wrong, wrongRaw) = await JackpotsAsync(client, "608", offset: 0, limit: 6);
        raws.Add(wrongRaw);
        var (wrongRows, wrongTotal) = AssertJackpotPage(wrong);
        Assert.Empty(wrongRows);
        Assert.Equal(0, wrongTotal);

        AssertNoLoginName(raws, "boardpk01", "boardpk02");
    }

    /// <summary>
    /// Plinko's ranking (docs/cong/go88/HOP-DONG-PLINKO.md §13.1): each player's net of 608's spins of the business day its popup's picker
    /// names, today without one — the jackpot and the mini game a won "Thử Vận May" opened with it, a spin a second out of the day not —,
    /// with the day ranked and the days on either side, all three keys always written.
    /// </summary>
    [Fact]
    public async Task The_ranking_of_plinko_is_each_players_net_of_the_day_its_picker_names()
    {
        var now = TimeProvider.System.GetUtcNow();
        var day = Calendar.BusinessDayOf(now);
        var (start, eve) = (Calendar.StartOf(day), Calendar.StartOf(day.AddDays(-1)));
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var a = await SignUpAsync(api, "boardpk11", "boardshowpk11");
        var b = await SignUpAsync(api, "boardpk12", "boardshowpk12");
        var c = await SignUpAsync(api, "boardpk13", "boardshowpk13");
        await OpenPlinkoAsync(api.Db);

        // Today. A: a jackpot of 5,000,000 on ten balls of 1,000, and ten that pay nothing: +4,980,000. B: ten balls of 100 that pay nothing.
        // C: a try's mini game, which stakes nothing, pops 2,500,000. Yesterday: B pops 400,000 on ten balls of 100, a second before today.
        await PlinkoSpinAsync(api.Db, 9101, a.PlayerId, kind: 1, stake: 1_000, balls: 10, jackpot: 5_000_000, at: Text(start));
        await PlinkoSpinAsync(api.Db, 9102, a.PlayerId, kind: 1, stake: 1_000, balls: 10, jackpot: 0, at: Text(now));
        await PlinkoSpinAsync(api.Db, 9103, b.PlayerId, kind: 1, stake: 100, balls: 10, jackpot: 0, at: Text(now));
        await PlinkoSpinAsync(api.Db, 9104, c.PlayerId, kind: 2, stake: 500, balls: 0, jackpot: 2_500_000, at: Text(now));
        await PlinkoSpinAsync(api.Db, 9105, b.PlayerId, kind: 1, stake: 100, balls: 10, jackpot: 400_000, at: Text(start.AddSeconds(-1)));
        await PlinkoSpinAsync(api.Db, 9106, c.PlayerId, kind: 1, stake: 100, balls: 10, jackpot: 400_000, at: Text(eve.AddSeconds(-1)));

        var raws = new List<string>();
        foreach (var asked in new[] { "", "&date=" + Shown(day), "&date=2026-12-27", "&date=" + Shown(day.AddDays(1)) })
        {
            var (today, todayRaw) = await TopAsync(client, a.Session, "vgs_270" + asked);
            raws.Add(todayRaw);
            AssertDated(today, day, next: null, prev: day.AddDays(-1), (a.PlayerId, "boardshowpk11", 4_980_000), (c.PlayerId, "boardshowpk13", 2_500_000));
        }

        var (before, beforeRaw) = await TopAsync(client, a.Session, "vgs_270&date=" + Shown(day.AddDays(-1)));
        raws.Add(beforeRaw);
        AssertDated(before, day.AddDays(-1), next: day, prev: day.AddDays(-2), (b.PlayerId, "boardshowpk12", 399_000));

        // Six days before today is the picker's last: no day before it.
        var (last, lastRaw) = await TopAsync(client, a.Session, "vgs_270&date=" + Shown(day.AddDays(-6)));
        raws.Add(lastRaw);
        AssertDated(last, day.AddDays(-6), next: day.AddDays(-5), prev: null);

        // No session, no board; 608 is what it runs as, not what its popup asks with.
        var (ended, _) = await TopAsync(client, null, "vgs_270");
        Assert.NotEqual("OK", ended.RootElement.GetProperty("status").GetString());
        var (wrong, wrongRaw) = await TopAsync(client, a.Session, "608");
        raws.Add(wrongRaw);
        AssertRanking(wrong);

        AssertNoLoginName(raws, "boardpk11", "boardpk12", "boardpk13");

        static string Shown(DateOnly day) => day.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

        static void AssertDated(JsonDocument reply, DateOnly date, DateOnly? next, DateOnly? prev, params (long PlayerId, string Name, long Net)[] rows)
        {
            var root = reply.RootElement;
            AssertKeys(root, "status", "code", "message", "data", "date", "next", "prev");
            Assert.Equal(Shown(date), root.GetProperty("date").GetString());
            Assert.Equal(next is { } after ? Shown(after) : null, root.GetProperty("next").GetString());
            Assert.Equal(prev is { } earlier ? Shown(earlier) : null, root.GetProperty("prev").GetString());
            Assert.Equal(
                rows.Select(row => (row.PlayerId.ToString(CultureInfo.InvariantCulture), row.Name, row.Net)),
                root.GetProperty("data").EnumerateArray().Select(row => (
                    row.GetProperty("uid").GetString()!, row.GetProperty("fullname").GetString()!, row.GetProperty("game_winlost").GetInt64())));
        }
    }

    /// <summary>
    /// The ranking is each player's net of the business day (Asia/Ho_Chi_Minh, CLAUDE.md rule 14): the rows of [the day's 00:00, the next
    /// day's 00:00) in that zone, the most first, ties by the lower player id, above 0 only. The API's clock is now, held still; the rows
    /// are laid about the day's bounds, so a day counted in UTC — or bounds off by one — moves a row in or out.
    /// </summary>
    [Fact]
    public async Task The_ranking_is_each_players_net_of_the_business_day_by_display_name_the_most_first_above_zero_only()
    {
        var now = TimeProvider.System.GetUtcNow();
        var day = Calendar.BusinessDayOf(now);
        var (start, next) = (Calendar.StartOf(day), Calendar.StartOf(day.AddDays(1)));
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var a = await SignUpAsync(api, "boardtop01", "boardshowt1");
        var b = await SignUpAsync(api, "boardtop02", "boardshowt2");
        var c = await SignUpAsync(api, "boardtop03", "boardshowt3");
        var d = await SignUpAsync(api, "boardtop04", "boardshowt4");
        var e = await SignUpAsync(api, "boardtop05", "boardshowt5");
        var f = await SignUpAsync(api, "boardtop06", "boardshowt6");
        var g = await SignUpAsync(api, "boardtop07", "boardshowt7");

        // Mini Poker. A: two pairs of queens and a hand that pays nothing at 1,000 today, +2,000; a pair of queens a second before the day,
        // not counted; a Kim Cương spin, another game. B: a pair at 100 the day's first second, +150. F: the same, now, +150 — tied with B,
        // after it. C: −1,000. E: 0, two pairs and three hands that pay nothing at 100. D: a pair at 1,000 the next day's first second.
        var spinsA = await SpinWorldAsync(api, a.PlayerId);
        await RestampAsync(api.Db, await spinsA.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens), now);
        await RestampAsync(api.Db, await spinsA.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens), start.AddMinutes(30));
        await RestampAsync(api.Db, await spinsA.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Nothing), now);
        await RestampAsync(api.Db, await spinsA.SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens), start.AddSeconds(-1));
        var reds = await spinsA.SpinAsync(SlotMachines.KimCuongAnyTwoGid, 100, [0, 1, 2], NineReds);
        await RestampAsync(api.Db, reds, now);
        await RestampAsync(api.Db, await (await SpinWorldAsync(api, b.PlayerId)).SpinAsync(MiniPokerMachine.Gid, 100, [0], Queens), start);
        await RestampAsync(api.Db, await (await SpinWorldAsync(api, f.PlayerId)).SpinAsync(MiniPokerMachine.Gid, 100, [0], Queens), now);
        await RestampAsync(api.Db, await (await SpinWorldAsync(api, c.PlayerId)).SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Nothing), now);
        var spinsE = await SpinWorldAsync(api, e.PlayerId);
        foreach (var hand in new[] { Queens, Queens, Nothing, Nothing, Nothing })
        {
            await RestampAsync(api.Db, await spinsE.SpinAsync(MiniPokerMachine.Gid, 100, [0], hand), now);
        }

        await RestampAsync(api.Db, await (await SpinWorldAsync(api, d.PlayerId)).SpinAsync(MiniPokerMachine.Gid, 1_000, [0], Queens), next);

        // Trên Dưới, by when a session ended. G: lost after its third ace paid 500,000 at stake 10,000, +490,000. A: stopped at 2,350 of
        // 1,000, +1,350; and +8,000 ended a second before the day. C: lost 1,000. B: open, no outcome yet.
        await TrenDuoiSessionAsync(api.Db, 31, g.PlayerId, stake: 10_000, status: 3, credit: 0, jackpot: 500_000, Text(start), Text(start.AddMinutes(1)));
        await TrenDuoiSessionAsync(api.Db, 32, a.PlayerId, stake: 1_000, status: 2, credit: 2_350, jackpot: null, Text(now.AddMinutes(-1)), Text(now));
        await TrenDuoiSessionAsync(api.Db, 33, a.PlayerId, stake: 1_000, status: 2, credit: 9_000, jackpot: null, Text(start.AddMinutes(-5)), Text(start.AddSeconds(-1)));
        await TrenDuoiSessionAsync(api.Db, 34, c.PlayerId, stake: 1_000, status: 3, credit: 0, jackpot: null, Text(now.AddMinutes(-1)), Text(now));
        await TrenDuoiSessionAsync(api.Db, 35, b.PlayerId, stake: 50_000, status: 1, credit: 120_000, jackpot: null, Text(now.AddMinutes(-1)), null);

        var raws = new List<string>();

        var (poker, pokerRaw) = await TopAsync(client, a.Session, "vgmn_199");
        raws.Add(pokerRaw);
        AssertRanking(poker, (a.PlayerId, "boardshowt1", 2_000), (b.PlayerId, "boardshowt2", 150), (f.PlayerId, "boardshowt6", 150));

        // Kim Cương's own: A's spin alone, what it paid less the 300 it staked.
        var (diamonds, diamondsRaw) = await TopAsync(client, b.Session, "vgmn_202");
        raws.Add(diamondsRaw);
        var redsNet = await api.Db.ScalarAsync<long>($"SELECT won + bonus_won + jackpot_won - total_bet FROM game.slot_spin WHERE id = {reds}");
        Assert.True(redsNet > 0);
        AssertRanking(diamonds, (a.PlayerId, "boardshowt1", redsNet));

        var (updown, updownRaw) = await TopAsync(client, c.Session, "vgmn_206");
        raws.Add(updownRaw);
        AssertRanking(updown, (g.PlayerId, "boardshowt7", 490_000), (a.PlayerId, "boardshowt1", 1_350));

        // As many as asked, the most first.
        var (one, oneRaw) = await TopAsync(client, a.Session, "vgmn_199", size: 1);
        raws.Add(oneRaw);
        AssertRanking(one, (a.PlayerId, "boardshowt1", 2_000));

        // A game the ranking does not serve is an empty list; Tài Xỉu's ranking is not this one (rankingConfig, C7c).
        foreach (var game in new[] { "vgmn_100", "vgmn_2202", "199", "" })
        {
            var (empty, emptyRaw) = await TopAsync(client, a.Session, game);
            raws.Add(emptyRaw);
            AssertRanking(empty);
        }

        AssertNoLoginName(raws, "boardtop01", "boardtop02", "boardtop03", "boardtop04", "boardtop05", "boardtop06", "boardtop07");
    }

    /// <summary>The ranking asks a session as every signed-in call does: none, or one the server does not know, is a 401 without <c>data</c>.</summary>
    [Fact]
    public async Task The_ranking_without_a_session_is_a_401_with_no_row()
    {
        var now = TimeProvider.System.GetUtcNow();
        await using var api = await ApiAsync(new HeldClock(now));
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "boardnone01", "boardshown1");
        await TrenDuoiSessionAsync(api.Db, 41, me.PlayerId, stake: 1_000, status: 2, credit: 2_000, jackpot: null, Text(now.AddMinutes(-2)), Text(now));

        foreach (var session in new[] { null, "", "rt_not-a-session" })
        {
            var (refused, raw) = await TopAsync(client, session, "vgmn_206");
            var root = refused.RootElement;
            AssertKeys(root, "status", "code", "message");
            Assert.Equal("FAIL", root.GetProperty("status").GetString());
            Assert.Equal(401, root.GetProperty("code").GetInt32());
            Assert.Equal(IdentityMessages.SessionEnded, root.GetProperty("message").GetString());
            Assert.DoesNotContain("boardshown1", raw, StringComparison.Ordinal);
        }

        var (mine, _) = await TopAsync(client, me.Session, "vgmn_206");
        AssertRanking(mine, (me.PlayerId, "boardshown1", 1_000));
    }

    /// <summary>The profile names both boards on the portal's own origin, and each answers there as its client asks it.</summary>
    [Fact]
    public async Task The_profile_names_the_jackpot_history_and_the_ranking_and_each_answers_at_it()
    {
        await using var api = await ApiAsync(null);
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "boardprof01", "boardshowf1");

        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri("/8go88?key=1", UriKind.Relative), Ct));
        var jackpots = profile.RootElement.GetProperty("jackpot_history_url").GetString()!;
        var top = profile.RootElement.GetProperty("dua_top_tx").GetString()!;
        Assert.Equal("https://lab.example/api/history/jackpots", jackpots);
        Assert.Equal("https://lab.example/api/history/top", top);
        // The remote FAQ's entry is SimmsJsonFaq's (GenerationBFaqTests).
        Assert.Equal(
            SimmsJsonFaq.ProfileEntry(PublicOrigin.Parse("https://lab.example")).ToJsonString(),
            profile.RootElement.GetProperty("popupFAQRemoteConfig").GetRawText());

        using var history = await ReadAsync(await client.GetAsync(new Uri(new Uri(jackpots).AbsolutePath + "?game_id=206&offset=0&limit=6", UriKind.Relative), Ct));
        Assert.Equal(0, AssertJackpotPage(history).Total);

        using var request = TopRequest(new Uri(top).AbsolutePath, me.Session, "vgmn_206", 20);
        using var ranking = await ReadAsync(await client.SendAsync(request, Ct));
        AssertRanking(ranking);
    }

    private static async Task AssertSlotPopAsync(ApiOverDatabase api, JsonElement row, long spin, string displayName, long stake, int asked)
    {
        AssertKeys(row, "timestamp", "content");
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM created_at) * 1000)::bigint FROM game.slot_spin WHERE id = {spin}"),
            row.GetProperty("timestamp").GetInt64());
        var content = row.GetProperty("content");
        AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId", "symbols");
        Assert.Equal(displayName, content.GetProperty("displayName").GetString());
        Assert.Equal(stake, content.GetProperty("betting").GetInt64());
        var won = await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {spin}");
        Assert.True(won > 0);
        Assert.Equal(won, content.GetProperty("jackpot").GetInt64());
        Assert.Equal(asked, content.GetProperty("gameId").GetInt32());
        Assert.Equal(spin, content.GetProperty("sessionId").GetInt64());
        // The symbols as the client draws them: an array of numbers (5 cards, 9 diamonds in the generation-B codes).
        var game = await api.Db.ScalarAsync<short>($"SELECT game_id FROM game.slot_spin WHERE id = {spin}");
        var laid = await api.Db.ScalarAsync<short[]>($"SELECT symbols FROM game.slot_spin WHERE id = {spin}");
        Assert.Equal(SlotMachines.Of(game)!.HistorySymbols(laid), [.. content.GetProperty("symbols").EnumerateArray().Select(symbol => (short)symbol.GetInt32())]);
    }

    private static void AssertTrenDuoiPop(JsonElement row, long session, string displayName, long stake, long jackpot, string at)
    {
        AssertKeys(row, "timestamp", "content");
        Assert.Equal(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), row.GetProperty("timestamp").GetInt64());
        var content = row.GetProperty("content");
        AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId");
        Assert.Equal(displayName, content.GetProperty("displayName").GetString());
        Assert.Equal(stake, content.GetProperty("betting").GetInt64());
        Assert.Equal(jackpot, content.GetProperty("jackpot").GetInt64());
        Assert.Equal(206, content.GetProperty("gameId").GetInt32());
        Assert.Equal(session, content.GetProperty("sessionId").GetInt64());
    }

    /// <summary>A ranking of exactly these rows, in this order: no <c>event</c> (the client would draw its race), every key as the row reads it.</summary>
    private static void AssertRanking(JsonDocument reply, params (long PlayerId, string DisplayName, long Net)[] expected)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var rows = root.GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(expected.Length, rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            AssertKeys(rows[i], "uid", "username", "fullname", "game_winlost");
            Assert.Equal(expected[i].PlayerId.ToString(CultureInfo.InvariantCulture), rows[i].GetProperty("uid").GetString());
            Assert.Equal(expected[i].DisplayName, rows[i].GetProperty("username").GetString());
            Assert.Equal(expected[i].DisplayName, rows[i].GetProperty("fullname").GetString());
            Assert.Equal(expected[i].Net, rows[i].GetProperty("game_winlost").GetInt64());
        }
    }

    /// <summary>A reply with a page of pops: <c>data</c> an array and <c>total</c>, besides the status every reply has.</summary>
    private static (List<JsonElement> Rows, long Total) AssertJackpotPage(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data", "total");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        return ([.. root.GetProperty("data").EnumerateArray()], root.GetProperty("total").GetInt64());
    }

    /// <summary>
    /// 🔴 No login name at any byte of any reply: these boards are every player's, so a player is its display name alone. Each reply is
    /// searched as it came, and JSON-unescaped, so an escaped character cannot hide one; the list is not empty, so the search saw them.
    /// </summary>
    private static void AssertNoLoginName(IReadOnlyList<string> raws, params string[] usernames)
    {
        Assert.NotEmpty(raws);
        foreach (var raw in raws)
        {
            var unescaped = JsonSerializer.Serialize(JsonDocument.Parse(raw).RootElement, Unescaped);
            foreach (var username in usernames)
            {
                Assert.DoesNotContain(username, raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(username, unescaped, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>As SlotLSHView sends it: the URL, then "?game_id=&amp;offset=&amp;limit=", no session.</summary>
    private static async Task<(JsonDocument Reply, string Raw)> JackpotsAsync(HttpClient client, string game, int offset, int limit)
    {
        using var response = await client.GetAsync(new Uri($"/api/history/jackpots?game_id={game}&offset={offset}&limit={limit}", UriKind.Relative), Ct);
        return await ReadRawAsync(response);
    }

    /// <summary>As PopupXepHangGame sends it: POST, "?type=turnover&amp;from=0&amp;size=20&amp;gid=", the body "{}", the session in X-TOKEN.</summary>
    private static async Task<(JsonDocument Reply, string Raw)> TopAsync(HttpClient client, string? session, string gid, int size = 20)
    {
        using var request = TopRequest("/api/history/top", session, gid, size);
        using var response = await client.SendAsync(request, Ct);
        return await ReadRawAsync(response);
    }

    private static HttpRequestMessage TopRequest(string path, string? session, string gid, int size)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{path}?type=turnover&from=0&size={size}&gid={gid}", UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return request;
    }

    /// <summary>A spin's instant moved, its triggers off (as the history tests lay ended rounds): the store stamps a spin with the database's clock.</summary>
    private static async Task RestampAsync(TestDatabase db, long spin, DateTimeOffset at)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand("UPDATE game.slot_spin SET created_at = $1 WHERE id = $2", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = spin });
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task TrenDuoiSessionAsync(
        TestDatabase db, long id, long playerId, long stake, short status, long credit, long? jackpot, string startedAt, string? endedAt)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.trenduoi_session (id, game_id, player_id, login_id, stake, status, step, credit, current_card, next_card, auto_dir, aces,
                                                jackpot_won, watch_token, deadline_at, business_day, started_at, ended_at, last_step_at)
            VALUES ({id}, 206, {playerId}, 1, {stake}, {status}, 3, {credit}, 36, 40, 1, 0, {(jackpot is { } j ? j : "NULL")},
                    gen_random_uuid(), now() + interval '2 minutes', '2026-12-14', '{startedAt}', {(endedAt is null ? "NULL" : $"'{endedAt}'")},
                    '{endedAt ?? startedAt}')
            """);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The step of a session that won the jackpot: its third ace, shown at <paramref name="at"/>.</summary>
    private static async Task JackpotStepAsync(TestDatabase db, long session, long jackpot, string at)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.trenduoi_step (session_id, step, direction, drawn_card, card, jackpot, credit_before, credit_after, at)
            VALUES ({session}, 2, 1, 0, 0, {jackpot}, 1000, 1000, '{at}')
            """);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture);

    private async Task<ApiOverDatabase> ApiAsync(TimeProvider? clock) =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s =>
            {
                s.AddSingleton<IPortalStampReader>(new HitclubStamp());
                if (clock is not null)
                {
                    s.AddSingleton(clock);
                }
            });

    /// <summary>A player and its session: what login hands the client as <c>session_id</c>, the login's refresh token.</summary>
    private static async Task<(long PlayerId, string Session)> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        var signedIn = signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
        return (signedIn.PlayerId, signedIn.Tokens.RefreshToken);
    }

    /// <summary>A player's spins through the real store, each laid as an operator orders it (SlotEndpointContractTests' world).</summary>
    private static async Task<SpinWorld> SpinWorldAsync(ApiOverDatabase api, long playerId)
    {
        var switches = new GameSwitchStore(api.Db.App);
        foreach (var game in new[] { MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid })
        {
            await switches.SetAsync(game, open: true, "the tests", null, Ct);
        }

        var login = await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}");
        return new SpinWorld(api.Db, playerId, login);
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static async Task AssertPlinkoPopAsync(ApiOverDatabase api, JsonElement row, long spin, string displayName, long stake, long totalBet)
    {
        AssertKeys(row, "timestamp", "content");
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM created_at) * 1000)::bigint FROM game.plinko_spin WHERE id = {spin}"),
            row.GetProperty("timestamp").GetInt64());
        var content = row.GetProperty("content");

        // No "symbols": Plinko's cell reads none, and a null one is not written.
        AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId", "totalBet");
        Assert.Equal(displayName, content.GetProperty("displayName").GetString());
        Assert.Equal(stake, content.GetProperty("betting").GetInt64());
        var won = await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.plinko_spin WHERE id = {spin}");
        Assert.True(won > 0);
        Assert.Equal(won, content.GetProperty("jackpot").GetInt64());
        Assert.Equal(270, content.GetProperty("gameId").GetInt32());
        Assert.Equal(spin, content.GetProperty("sessionId").GetInt64());
        Assert.Equal(totalBet, content.GetProperty("totalBet").GetInt64());
        Assert.Equal(totalBet, await api.Db.ScalarAsync<long>($"SELECT total_bet FROM game.plinko_spin WHERE id = {spin}"));
    }

    /// <summary>608's switch open: game.plinko_spin refuses a row of a closed game (trg_plinko_spin_assert_open, V890).</summary>
    private static async Task OpenPlinkoAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("UPDATE game.game_switch SET open = true WHERE game_id = 608");
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>
    /// One row of game.plinko_spin as its store writes it (V890): a paid spin (kind 1) bets its level on every ball, the mini game a
    /// won "Thử Vận May" opened (kind 2) drops none and stakes nothing. The board reads neither the balls nor the mini game, so the
    /// row carries the least its constraints allow.
    /// </summary>
    private static async Task PlinkoSpinAsync(TestDatabase db, long id, long playerId, short kind, long stake, int balls, long jackpot, string at)
    {
        var totalBet = stake * balls;
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.plinko_spin (id, request_id, kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet, steps,
                                          wheel_bp, mini, bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won, meter_points,
                                          outcome_from, created_at)
            SELECT {id}, gen_random_uuid(), {kind}, 608, {playerId}, l.id, p.id, {stake}, {balls}, {totalBet},
                   array_fill(0::smallint, ARRAY[{balls}]), NULL, jsonb_build_object('r', '[]'::jsonb), 0, 0, 0, {(kind == 1 ? 1 : 0)}, 0, {jackpot},
                   array_fill(0::smallint, ARRAY[{balls}]), 1, '{at}'
              FROM game.plinko_pool AS p
             CROSS JOIN LATERAL (SELECT id FROM identity.login WHERE player_id = {playerId} ORDER BY id LIMIT 1) AS l
             WHERE p.game_id = 608 AND p.stake = {stake}
            """);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) => (await ReadRawAsync(response)).Reply;

    private static async Task<(JsonDocument Reply, string Raw)> ReadRawAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            var raw = await response.Content.ReadAsStringAsync(Ct);
            return (JsonDocument.Parse(raw), raw);
        }
    }

    /// <summary>The API's clock, held at one instant: the business day it is in does not move while the test lays its rows.</summary>
    private sealed class HeldClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }

    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private readonly SlotSpinStore _store = new(
            db.App,
            db.Ledger,
            TimeProvider.System,
            new CryptoRandomSource(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build());

        /// <summary>A spin of these symbols, or of a pop when none are given (an operator's order of a pop); its id.</summary>
        public async Task<long> SpinAsync(short game, long stake, int[] lines, short[]? symbols)
        {
            await using (var order = db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')"))
            {
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)symbols ?? DBNull.Value });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await _store.NextSpinIdAsync(Ct), Guid.NewGuid(), game, player, login, stake, lines);
            var taken = (await _store.SpinAsync(spin, Ct)).Taken!;
            Assert.Equal(symbols is null, taken.Jackpot);
            return taken.SpinId;
        }
    }
}

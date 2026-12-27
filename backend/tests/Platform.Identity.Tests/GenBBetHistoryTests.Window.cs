using System.Globalization;
using System.Text;
using System.Text.Json;
using Games.TaiXiu.Classic;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Identity.Tests;

/// <summary>
/// "Tự xoá lịch sử cược" (ticket 06 item 5) through the real API of a hitclub portal, on a real database: the one URL the client asks its
/// own bet history's window at (<c>deleteLSCConfig.url</c>, SimmsJsonRest.HistorySetting.cs) — what it answers a session it knows and one it
/// does not, the windows it takes and the ones it refuses — and the cut itself: the player's older lines left out of every game's history,
/// their pages ended, 🔴 not one row deleted and nobody else's history touched.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    /// <summary>The client's ten windows, in seconds (T607/RMCDeleteLSCConfig.ts:7).</summary>
    private const int OneHour = 3600;
    private const int OneDay = 86400;

    [Fact]
    public async Task A_window_the_player_picked_leaves_their_older_lines_out_and_ends_the_page_there()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histwin01", "histwinshow1");
        var other = await SignUpAsync(api, "histwin02", "histwinshow2");

        // Three settled rounds of Tài Xỉu, the player in each: three days, two hours and five minutes old, their ids in that order as rounds
        // of a game always are (the stores read newest first by round id). The other player bet in the oldest. Times from the clock, never a
        // fixed day (docs/NHAT-KY.md, the DB-clock trap).
        var now = DateTimeOffset.UtcNow;
        await LayEndedRoundsAsync(
            api.Db,
            $"""
            INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                    voided_at, die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
            VALUES (1, 100, 701, 3, 50000, 10000, 100, 1000, {Ago(now, TimeSpan.FromDays(3))}, {Ago(now, TimeSpan.FromDays(3), 50)}, {Ago(now, TimeSpan.FromDays(3), 50)}, {Ago(now, TimeSpan.FromDays(3), 60)}, NULL, 1, 1, 1, 0),
                   (2, 100, 702, 3, 50000, 10000, 100, 1000, {Ago(now, TimeSpan.FromHours(2))}, {Ago(now, TimeSpan.FromHours(2), 50)}, {Ago(now, TimeSpan.FromHours(2), 50)}, {Ago(now, TimeSpan.FromHours(2), 60)}, NULL, 1, 2, 3, 0),
                   (3, 100, 703, 3, 50000, 10000, 100, 1000, {Ago(now, TimeSpan.FromMinutes(5))}, {Ago(now, TimeSpan.FromMinutes(5), 50)}, {Ago(now, TimeSpan.FromMinutes(5), 50)}, {Ago(now, TimeSpan.FromMinutes(5), 60)}, NULL, 6, 5, 4, 0);
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
            VALUES (3, {me.PlayerId}, 1, 10000, 1, 0, 19800, 200, {Ago(now, TimeSpan.FromMinutes(5), 10)}),
                   (2, {me.PlayerId}, 1, 20000, 1, 0, 0, 0, {Ago(now, TimeSpan.FromHours(2), 10)}),
                   (1, {me.PlayerId}, 2, 30000, 1, 0, 59400, 600, {Ago(now, TimeSpan.FromDays(3), 10)}),
                   (1, {other.PlayerId}, 1, 5000, 1, 0, 0, 0, {Ago(now, TimeSpan.FromDays(3), 20)});
            """);

        // Nothing asked for yet: every round is there, and the settings say the longest window the client can show.
        using (var whole = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(whole);
            Assert.Equal([703L, 702L, 701L], rows.Select(row => row.GetProperty("_source").GetProperty("id").GetInt64()));
            Assert.Equal(3, total);
        }

        AssertSettings(await SettingsAsync(client, me.Session), OneDay, OneDay);

        // An hour: the two older lines go, and the page's total becomes what the player can see — which is what turns the "next page" button
        // off (SlotLSCView.ts:101-104).
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"bet_retention_time":3600,"inv_retention_time":1800}"""), OneHour, 1800);
        AssertSettings(await SettingsAsync(client, me.Session), OneHour, 1800);
        using (var hour = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(hour);
            Assert.Equal(703L, Assert.Single(rows).GetProperty("_source").GetProperty("id").GetInt64());
            Assert.Equal(1, total);
        }

        // "Không lưu lịch sử": nothing of the player's own is shown any more.
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"bet_retention_time":0}"""), 0, 1800);
        using (var none = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(none);
            Assert.Empty(rows);
            Assert.Equal(0, total);
        }

        // 🔴 Nothing was deleted, and nobody else's history moved: the other player still sees the round they shared.
        Assert.Equal(4L, await CountAsync(api.Db, "SELECT count(*) FROM game.round_player WHERE round_id IN (1, 2, 3)"));
        using (var theirs = await HistoryAsync(client, other.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(theirs);
            Assert.Equal(701L, Assert.Single(rows).GetProperty("_source").GetProperty("id").GetInt64());
            Assert.Equal(1, total);
        }

        AssertSettings(await SettingsAsync(client, other.Session), OneDay, OneDay);
    }

    [Fact]
    public async Task Clearing_leaves_out_what_came_before_it_keeps_what_comes_after_and_deletes_nothing()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histclr01", "histclrshow1");

        var now = DateTimeOffset.UtcNow;
        await LayEndedRoundsAsync(
            api.Db,
            $"""
            INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                    voided_at, die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
            VALUES (1, 100, 711, 3, 50000, 10000, 100, 1000, {Ago(now, TimeSpan.FromMinutes(5))}, {Ago(now, TimeSpan.FromMinutes(5), 50)}, {Ago(now, TimeSpan.FromMinutes(5), 50)}, {Ago(now, TimeSpan.FromMinutes(5), 60)}, NULL, 6, 5, 4, 0),
                   (2, 100, 712, 3, 50000, 10000, 100, 1000, {Ago(now, TimeSpan.FromMinutes(3))}, {Ago(now, TimeSpan.FromMinutes(3), 50)}, {Ago(now, TimeSpan.FromMinutes(3), 50)}, {Ago(now, TimeSpan.FromMinutes(3), 60)}, NULL, 1, 2, 3, 0);
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
            VALUES (1, {me.PlayerId}, 1, 10000, 1, 0, 19800, 200, {Ago(now, TimeSpan.FromMinutes(5), 10)}),
                   (2, {me.PlayerId}, 1, 20000, 1, 0, 0, 0, {Ago(now, TimeSpan.FromMinutes(3), 10)});
            """);

        using (var whole = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            Assert.Equal(2, AssertPage(whole).Total);
        }

        // "XOÁ": the popup's own call (AutoDeleteHistory.ts:88-90). The client needs code 200 and status "OK" to say it worked.
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"clear_bet_history":true}"""), OneDay, OneDay);
        using (var cleared = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(cleared);
            Assert.Empty(rows);
            Assert.Equal(0, total);
        }

        // 🔴 Both rounds are still there, every column of them — the clear wrote one row of the player's own and nothing else.
        Assert.Equal(2L, await CountAsync(api.Db, $"SELECT count(*) FROM game.round_player WHERE player_id = {me.PlayerId}"));
        Assert.Equal(1L, await CountAsync(api.Db, $"SELECT count(*) FROM lobby.history_setting WHERE player_id = {me.PlayerId}"));

        // A round the player bets in after the clear is in the history again: the mark hides what came before it, not the account. The
        // transaction's own clock (now(), the same for every row of it) is later than the mark the clear just wrote, and earlier than the one
        // the next clear will — ck_round_closes_at wants closes_at exactly 50 s after opens_at, which clock_timestamp() cannot give twice.
        await LayEndedRoundsAsync(
            api.Db,
            $"""
            INSERT INTO game.round (id, game_id, sid, status, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at, closed_at, settled_at,
                                    voided_at, die1, die2, die3, matched) OVERRIDING SYSTEM VALUE
            VALUES (3, 100, 713, 3, 50000, 10000, 100, 1000, now() - interval '50 seconds', now(), now(), now(), NULL, 2, 2, 2, 0);
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets, refund, payout, rake, placed_at)
            VALUES (3, {me.PlayerId}, 1, 15000, 1, 0, 29700, 300, now());
            """);
        using (var after = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            var (rows, total) = AssertPage(after);
            Assert.Equal(713L, Assert.Single(rows).GetProperty("_source").GetProperty("id").GetInt64());
            Assert.Equal(1, total);
        }

        // Clearing again only moves the mark forward: the round just played goes too, and still nothing is deleted.
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"clear_bet_history":true}"""), OneDay, OneDay);
        using (var again = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgmn_100"))
        {
            Assert.Empty(AssertPage(again).Rows);
        }

        Assert.Equal(3L, await CountAsync(api.Db, $"SELECT count(*) FROM game.round_player WHERE player_id = {me.PlayerId}"));
    }

    [Fact]
    public async Task The_window_is_asked_for_with_a_session_the_server_knows_and_never_answered_without_one()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histset01", "histsetshow1");

        // The lobby primes its storage with the same GET and no session at all (LobbyViewController.ts:854): a 401 without data, never
        // somebody's window. Both popups then keep what they had (AutoDeleteHistory.ts:58-60, PopupUserInfoSetting.ts:79-82).
        using (var none = await SettingsAsync(client, null))
        {
            AssertKeys(none.RootElement, "status", "code", "message");
            Assert.Equal("FAIL", none.RootElement.GetProperty("status").GetString());
            Assert.Equal(401, none.RootElement.GetProperty("code").GetInt32());
        }

        using (var none = await SaveSettingsAsync(client, "no-such-session", """{"bet_retention_time":3600}"""))
        {
            Assert.Equal(401, none.RootElement.GetProperty("code").GetInt32());
        }

        Assert.Equal(0L, await CountAsync(api.Db, "SELECT count(*) FROM lobby.history_setting"));

        // The answer carries both windows, always: the client reads data[0].bet_retention_time unguarded at code 200.
        AssertSettings(await SettingsAsync(client, me.Session), OneDay, OneDay);

        // The sportbook's save sends the bet window alone (AutoDeleteHistory.ts:233-239): the other one stays as it was.
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"bet_retention_time":21600,"inv_retention_time":900}"""), 21600, 900);
        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"bet_retention_time":60}"""), 60, 900);
        AssertSettings(await SettingsAsync(client, me.Session), 60, 900);
    }

    [Fact]
    public async Task A_window_the_client_cannot_show_and_a_clear_this_wire_does_not_serve_are_both_refused_and_write_nothing()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histbad01", "histbadshow1");

        // Two hours is not one of the client's ten; neither is a negative one. A body that asks for nothing is refused too.
        foreach (var body in new[] { """{"bet_retention_time":7200}""", """{"bet_retention_time":-60}""", """{"inv_retention_time":3600}""", "{}", "not json" })
        {
            using var refused = await SaveSettingsAsync(client, me.Session, body);
            Assert.Equal("FAIL", refused.RootElement.GetProperty("status").GetString());
            Assert.Equal(400, refused.RootElement.GetProperty("code").GetInt32());
            Assert.Equal("Cài đặt không hợp lệ", refused.RootElement.GetProperty("message").GetString());
        }

        // The transaction history is not on this wire (PopupConfirmDeleteLSGD.ts:20-26): its own word, never an "OK" that cleared nothing.
        using (var refused = await SaveSettingsAsync(client, me.Session, """{"clear_inv_history":true,"clear_inv_uncomplete_history":false}"""))
        {
            Assert.Equal("FAIL", refused.RootElement.GetProperty("status").GetString());
            Assert.Equal(400, refused.RootElement.GetProperty("code").GetInt32());
            Assert.Equal("Lịch sử giao dịch chưa có trên máy chủ này", refused.RootElement.GetProperty("message").GetString());
        }

        // Nothing was written by any of them: the player still has no row, so nothing of theirs is hidden.
        Assert.Equal(0L, await CountAsync(api.Db, "SELECT count(*) FROM lobby.history_setting"));
        AssertSettings(await SettingsAsync(client, me.Session), OneDay, OneDay);
    }

    /// <summary>
    /// The all-games tab of the account popup (<c>game_id</c> and <c>prefix</c> both empty) is cut at the same one place: a round played for
    /// real, through the ledger, is gone from it after the button — and its ledger transactions are all still there.
    /// </summary>
    [Fact]
    public async Task The_account_popups_all_games_page_is_cut_at_the_same_place_and_the_ledger_keeps_every_line()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histallw1", "histallwsh1");
        var other = await SignUpAsync(api, "histallw2", "histallwsh2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);

        // Tài Xỉu 100 played for real: Tài 6,000 against their Xỉu 3,000, Tài wins (2 + 5 + 6 = 13).
        var taiXiu = new TaiXiuWorld(api.Db);
        var lease = await taiXiu.LeaseAsync(cancellationToken: Ct);
        var round = await taiXiu.OpenAsync(lease, Ct);
        await taiXiu.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(mine, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(theirs, TaiXiuSide.Xiu, 3_000)), Ct);
        await taiXiu.MakeDueAsync(round.Id, Ct);
        Assert.True(await taiXiu.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await taiXiu.Store.SettleAsync(lease, round.Id, Ct));

        var ledgerLines = await CountAsync(api.Db, $"SELECT count(*) FROM ledger.entry WHERE account_id = {mine.Main.Value}");
        Assert.True(ledgerLines > 0);

        using (var whole = await HistoryAsync(client, me.Session, from: 0, size: 5, ""))
        {
            Assert.Equal(1, AssertPage(whole).Total);
        }

        AssertSettings(await SaveSettingsAsync(client, me.Session, """{"clear_bet_history":true}"""), OneDay, OneDay);
        using (var cleared = await HistoryAsync(client, me.Session, from: 0, size: 5, ""))
        {
            var (rows, total) = AssertPage(cleared);
            Assert.Empty(rows);
            Assert.Equal(0, total);
        }

        // 🔴 The ledger is untouched, and the other player's page still holds their side of the round.
        Assert.Equal(ledgerLines, await CountAsync(api.Db, $"SELECT count(*) FROM ledger.entry WHERE account_id = {mine.Main.Value}"));
        using (var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 5, ""))
        {
            Assert.Equal(1, AssertPage(theirPage).Total);
        }
    }

    /// <summary>
    /// A timestamp for the seed SQL: so long ago, and <paramref name="seconds"/> after that (a round's bets close 50 s after it opens —
    /// ck_round_closes_at — and its money follows). The clock's, never a day written down (the DB-clock trap, docs/NHAT-KY.md).
    /// </summary>
    private static string Ago(DateTimeOffset now, TimeSpan ago, int seconds = 0) =>
        "'" + now.Subtract(ago).AddSeconds(seconds).ToString("O", CultureInfo.InvariantCulture) + "'::timestamptz";

    /// <summary>As T628/AutoDeleteHistory.ts sends it: the one URL, the session in X-TOKEN.</summary>
    private static async Task<JsonDocument> SettingsAsync(HttpClient client, string? session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/history/settings", UriKind.Relative));
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static async Task<JsonDocument> SaveSettingsAsync(HttpClient client, string? session, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/history/settings", UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>The reply's <c>data[0]</c>, the two windows the client reads unguarded.</summary>
    private static void AssertSettings(JsonDocument reply, int betSeconds, int invSeconds)
    {
        using (reply)
        {
            var root = reply.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal("OK", root.GetProperty("status").GetString());
            Assert.Equal(200, root.GetProperty("code").GetInt32());
            var data = Assert.Single(root.GetProperty("data").EnumerateArray());
            AssertKeys(data, "bet_retention_time", "inv_retention_time");
            Assert.Equal(betSeconds, data.GetProperty("bet_retention_time").GetInt32());
            Assert.Equal(invSeconds, data.GetProperty("inv_retention_time").GetInt32());
        }
    }

    private static async Task<long> CountAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}

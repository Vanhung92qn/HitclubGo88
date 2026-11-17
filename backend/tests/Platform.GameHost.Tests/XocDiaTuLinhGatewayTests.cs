using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Games.XocDia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.XocDia.TuLinh;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Tứ Linh end to end — the real game host pipeline, a real database, the Dual socket spoken as the client speaks it
/// (docs/HOP-DONG-XOC-DIA.md §3–5): the table list, a room joined, a round on a short schedule, bets, the frames the room
/// is told, and the ledger after.
/// </summary>
public sealed partial class XocDiaTuLinhGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;
    private const int Even = 2;
    private const int Odd = 5;
    private const int DoublePair = 6;

    /// <summary>The crowd's names a test of the virtual table makes (kind 3): its guests are drawn from them.</summary>
    private const int NamesMade = 60;

    /// <summary>A round of about 7.5 s: 1 shaking, 4 betting (room for a slow CI host to bet in), 0.5 locked, 1 revealing, 1 finish.</summary>
    private static readonly XocDiaTuLinhOptions Short = new(
        new RoundSchedule(
            shaking: TimeSpan.FromSeconds(1),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            revealing: TimeSpan.FromSeconds(1),
            finish: TimeSpan.FromSeconds(1)),
        XocDiaTuLinhOptions.Production.Rooms);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The player's own transparency check, made here as a player makes it: the MD5 of what the finish reveals against the commitment shown before the bets.")]
    public async Task A_player_lists_the_rooms_joins_one_bets_and_is_paid_as_the_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xocdia001", "xocdiashow1");
        await using var client = await host.ConnectAsync(player);

        // The table list: the four rooms, each with its count (TableListViewTuLinh.ts:148-176).
        await client.SendAsync(Request("ShakeDiskPlugin", 1950));
        var list = await client.NextAsync(cmd: 1950);
        Assert.Equal(
            ["SD_HoangKimLongPlugin", "SD_HoaChuTuocPlugin", "SD_HaiHuyenVuPlugin", "SD_PhongBachHoPlugin"],
            list["plugins"]!.AsArray().Select(room => room!["pN"]!.GetValue<string>()));
        Assert.All(list["plugins"]!.AsArray(), room => Assert.Equal(0, room!["rmC"]!.GetValue<long>()));

        // Right after it, the player as the lobby tells it — the table list shows its name, money and avatar from it alone
        // (GV:629-655) — never with lr or lg, which close the game.
        var info = (await client.ReceiveAsync())[1]!.AsObject();
        Assert.Equal(
            (100L, player.PlayerId, "xocdiashow1", player.PlayerId.ToString(CultureInfo.InvariantCulture), Grant, 0L, Platform.GameHost.Realtime.Avatars.UrlFor(player.PlayerId), 14L),
            (info["cmd"]!.GetValue<long>(), info["id"]!.GetValue<long>(), info["dn"]!.GetValue<string>(), info["uid"]!.GetValue<string>(),
                info["As"]!["gold"]!.GetValue<long>(), info["As"]!["safe"]!.GetValue<long>(), info["a"]!.GetValue<string>(), info["gid"]!.GetValue<long>()));
        Assert.False(info.ContainsKey("lr") || info.ContainsKey("lg"), "lr or lg would close the game (GV:630-632)");

        // A room: answered (no plugins — that is the list), then its snapshot as the zone's first turn.
        await client.SendAsync(Request("SD_HoaChuTuocPlugin", 1950));
        var joined = await client.ReceiveAsync();
        Assert.Equal("""[5,{"cmd":1950,"gid":14}]""", joined.ToJsonString());
        var snapshot = await client.NextAsync(cmd: 202);
        Assert.Equal(7, snapshot["ets"]!.AsArray().Count);
        var me = Assert.Single(snapshot["ps"]!.AsArray());
        Assert.Equal((player.PlayerId.ToString(CultureInfo.InvariantCulture), "xocdiashow1", Grant), (me!["uid"]!.GetValue<string>(), me["dn"]!.GetValue<string>(), me["m"]!.GetValue<long>()));
        Assert.Equal(13, snapshot["coins"]!.AsArray().Count);

        // The next round: its commitment, in a room that shows MD5. Betting opens after the shake.
        var start = await client.NextAsync(cmd: 904, within: TimeSpan.FromSeconds(20));
        var md5 = start["md5"]!.GetValue<string>();
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);

        // Chẵn and Lẻ: exactly one wins, whatever the coins — 10,000 back as 19,800.
        await client.SendAsync(Request("SD_HoaChuTuocPlugin", 900, new JsonObject { ["eid"] = Even, ["v"] = 10_000 }));
        var first = await client.NextAsync(cmd: 900);
        Assert.Equal((Even, 10_000L, Grant - 10_000, 0L), (first["eid"]!.GetValue<int>(), first["b"]!.GetValue<long>(), first["m"]!.GetValue<long>(), first["teb"]!.GetValue<long>()));
        await client.SendAsync(Request("SD_HoaChuTuocPlugin", 900, new JsonObject { ["eid"] = Odd, ["v"] = 10_000 }));
        Assert.Equal(Grant - 20_000, (await client.NextAsync(cmd: 900))["m"]!.GetValue<long>());

        // The room is told the new chips under the bettor's name, and the gates' totals.
        var told = await client.NextAsync(cmd: 901, where: frame => frame["ets"]!.AsArray()[Odd]!["v"]!.GetValue<long>() == 10_000);
        Assert.Equal(10_000, told["ets"]!.AsArray()[Even]!["v"]!.GetValue<long>());
        Assert.Contains(told["ps"]!.AsArray(), bettor => bettor!["dn"]!.GetValue<string>() == "xocdiashow1");

        // The plate opened: the result and, in this room, what was hashed — its MD5 the commitment shown before any bet.
        var finish = await client.NextAsync(cmd: 907, within: TimeSpan.FromSeconds(15));
        var rt = finish["rt"]!.GetValue<int>();
        Assert.InRange(rt, 0, 4);
        var revealed = finish["rmd5"]!.GetValue<string>();
        Assert.Equal(md5, Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(revealed))));
        Assert.Equal(revealed[..revealed.IndexOf('|', StringComparison.Ordinal)], finish["rs"]!.GetValue<string>());
        Assert.False(finish.ContainsKey("ps"), "907 with ps would not reveal the MD5 (GV:1023)");

        // The money moved: my line by display name — my money now, what I won net — and the winning gate's winners by uid.
        var paid = await client.NextAsync(cmd: 908, within: TimeSpan.FromSeconds(15));
        var mine = Assert.Single(paid["ps"]!.AsArray());
        Assert.Equal(("xocdiashow1", Grant - 20_000 + 19_800, 0L), (mine!["dn"]!.GetValue<string>(), mine["m"]!.GetValue<long>(), mine["wm"]!.GetValue<long>()));
        var winningSide = rt % 2 == 0 ? Even : Odd;
        Assert.Contains(paid["ew"]!.AsArray(), gate =>
            gate!["eid"]!.GetValue<int>() == winningSide
            && gate["wns"]!.AsArray().Select(uid => uid!.GetValue<string>()).SequenceEqual([player.PlayerId.ToString(CultureInfo.InvariantCulture)]));

        Assert.Equal(Grant - 20_000 + 19_800, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// The room's queries, as a player plays a round: the history shows the round "waiting" and WITHOUT its result while it
    /// is in play — the coins are a secret until the plate opens — and with its result and net once paid; the ranking names
    /// the player with what it staked today; the player who was there is told of the one who came (200), and each lists the
    /// other, so the hidden players' page (1106) has nobody; the jackpot history and the invitations are answered empty (a
    /// spinner waits for each).
    /// </summary>
    [Fact]
    public async Task The_history_hides_a_round_in_play_and_the_ranking_and_the_rooms_players_are_told()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xocdia003", "xocdiashow3");
        var other = await host.SignUpAsync("xocdia004", "xocdiashow4");
        await using var client = await host.ConnectAsync(player);
        await using var watcher = await host.ConnectAsync(other);
        const string Room = "SD_PhongBachHoPlugin";
        await watcher.SendAsync(Request(Room, 1950));
        await watcher.NextAsync(cmd: 202);
        await client.SendAsync(Request(Room, 1950));
        await client.NextAsync(cmd: 202);
        // The player who was there is told of the one who came: by a 200 — or by its next snapshot, which already shows it.
        JsonObject? came = null;
        for (var deadline = DateTimeOffset.UtcNow.AddSeconds(15); came is null && DateTimeOffset.UtcNow < deadline;)
        {
            var told = await ExtensionAsync(watcher);
            came = told["cmd"]!.GetValue<long>() switch
            {
                200 when told["t"]!.GetValue<long>() == 1 => told["p"]!.AsObject(),
                202 => told["ps"]!.AsArray().Select(row => row!.AsObject()).FirstOrDefault(row => row["dn"]!.GetValue<string>() == "xocdiashow3"),
                _ => null,
            };
        }

        Assert.NotNull(came);
        Assert.Equal(
            (player.PlayerId.ToString(CultureInfo.InvariantCulture), "xocdiashow3", Grant),
            (came["uid"]!.GetValue<string>(), came["dn"]!.GetValue<string>(), came["m"]!.GetValue<long>()));

        await client.NextAsync(cmd: 904, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await client.SendAsync(Request(Room, 900, new JsonObject { ["eid"] = Even, ["v"] = 10_000 }));
        await client.NextAsync(cmd: 900);

        await client.SendAsync(Request(Room, 1954, new JsonObject { ["limit"] = 6, ["skip"] = 0 }));
        var inPlay = Assert.Single((await client.NextAsync(cmd: 1954))["items"]!.AsArray())!.AsObject();
        Assert.Equal((0L, 0L, 10_000L), (inPlay["st"]!.GetValue<long>(), inPlay["wm"]!.GetValue<long>(), inPlay["bs"]!.AsArray()[0]!["v"]!.GetValue<long>()));
        Assert.False(inPlay.ContainsKey("rs"), "a round in play carries no result");

        await client.SendAsync(Request(Room, 1106, new JsonObject { ["L"] = 6, ["S"] = 0 }));
        Assert.Empty((await client.NextAsync(cmd: 1106))["ps"]!.AsArray());

        var paid = await client.NextAsync(cmd: 908, within: TimeSpan.FromSeconds(15));
        await client.SendAsync(Request(Room, 1954, new JsonObject { ["limit"] = 6, ["skip"] = 0 }));
        var settled = Assert.Single((await client.NextAsync(cmd: 1954))["items"]!.AsArray())!.AsObject();
        var rt = paid["rt"]!.GetValue<int>();
        Assert.Equal((1L, (long)rt, rt % 2 == 0 ? 9_800L : -10_000L), (settled["st"]!.GetValue<long>(), settled["rs"]!.GetValue<long>(), settled["wm"]!.GetValue<long>()));

        await client.SendAsync(Request(Room, 1960, new JsonObject { ["t"] = "BET" }));
        var top = Assert.Single((await client.NextAsync(cmd: 1960))["d"]!.AsArray())!;
        Assert.Equal((1L, "xocdiashow3", 10_000L), (top["r"]!.GetValue<long>(), top["dN"]!.GetValue<string>(), top["m"]!.GetValue<long>()));

        await client.SendAsync(Request(Room, 1963, new JsonObject { ["limit"] = 5, ["skip"] = 0 }));
        Assert.Empty((await client.NextAsync(cmd: 1963))["items"]!.AsArray());
        await client.SendAsync(Request(Room, 303, new JsonObject { ["rid"] = "" }));
        Assert.Empty((await client.NextAsync(cmd: 303))["us"]!.AsArray());
    }

    /// <summary>
    /// The chat (102): a line written in a room is told to every zone in it — its writer's too, the client shows nothing of
    /// its own until it comes back — under its writer's uid, and to nobody in another room; a line longer than the client's
    /// box is told back to its writer alone, in the client's own words for it; a zone writes nothing in a room it is not in.
    /// </summary>
    [Fact]
    public async Task A_chat_line_is_told_to_its_room_and_a_line_too_long_to_its_writer_alone()
    {
        await using var host = await HostAsync();
        var writer = await host.SignUpAsync("xocdia005", "xocdiashow5");
        var neighbour = await host.SignUpAsync("xocdia006", "xocdiashow6");
        var elsewhere = await host.SignUpAsync("xocdia007", "xocdiashow7");
        await using var a = await host.ConnectAsync(writer);
        await using var b = await host.ConnectAsync(neighbour);
        await using var c = await host.ConnectAsync(elsewhere);
        const string Room = "SD_HaiHuyenVuPlugin";
        const string Other = "SD_HoangKimLongPlugin";
        foreach (var (client, plugin) in new[] { (a, Room), (b, Room), (c, Other) })
        {
            await client.SendAsync(Request(plugin, 1950));
            await client.NextAsync(cmd: 202);
        }

        // A round told: the narrator reads the chat from its first tick, before any round.
        await a.NextAsync(cmd: 904, within: TimeSpan.FromSeconds(20));
        await c.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = "không ở phòng này" }));
        await a.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = "xin chào cả phòng" }));
        var uid = writer.PlayerId.ToString(CultureInfo.InvariantCulture);
        foreach (var client in new[] { a, b })
        {
            var line = await client.NextAsync(cmd: 102);
            Assert.Equal((uid, "xin chào cả phòng"), (line["uid"]!.GetValue<string>(), line["mgs"]!.GetValue<string>()));
        }

        // 203 characters: over the client's box of 200 — back to its writer alone.
        await a.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = string.Join(' ', Enumerable.Repeat("dài", 51)) }));
        var tooLong = await a.NextAsync(cmd: 102);
        Assert.Equal((uid, "Không được chat quá dài!"), (tooLong["uid"]!.GetValue<string>(), tooLong["mgs"]!.GetValue<string>()));

        // The next line each of the others is told is its own: nothing of the line too long, nothing of the other room.
        await b.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = "chẵn" }));
        Assert.Equal(neighbour.PlayerId.ToString(CultureInfo.InvariantCulture), (await b.NextAsync(cmd: 102))["uid"]!.GetValue<string>());
        await c.SendAsync(Request(Other, 102, new JsonObject { ["mgs"] = "lẻ" }));
        Assert.Equal("lẻ", (await c.NextAsync(cmd: 102))["mgs"]!.GetValue<string>());

        Assert.Equal(
            "2:xin chào cả phòng|2:chẵn|0:lẻ",
            await host.Db.ScalarAsync<string>("SELECT string_agg(room || ':' || body, '|' ORDER BY id) FROM game.xocdia_chat"));
    }

    /// <summary>
    /// The virtual table (owner, 2026-10-15: "bàn ảo như Sicbo"; 2026-10-16: all virtual): the room's list holds guests — the
    /// crowd's names (kind 3) game 14 holds, the richest listed, coming in by the snapshot or a 200 — the crowd's chips fly in 901
    /// under no player's uid, last, so that the client flies them from its hidden players; a guest's click is one chip; the gates'
    /// totals hold the player's money and the table's; the payout pays the guests that clicked. Then the database holds the
    /// player's rows alone: its bet, its round, its ledger entries — nothing of the names, though they are real rows of players.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        await using var host = await HostAsync(virtualTable: true);
        // Before the host starts: the roster is read when it does.
        var bots = new List<long>();
        for (var i = 1; i <= NamesMade; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdguest{i:00}", $"xdguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            bots.Add(provisioned.Value);
        }

        var botUids = bots.Select(bot => bot.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync("xocdia009", "xocdiashow9");
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(player);
        const string Room = "SD_HoangKimLongPlugin";
        await client.SendAsync(Request(Room, 1950));
        Assert.Equal(1950, (await client.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());

        // The list as the client keeps it — its snapshot's, then every 200 — until a round begins.
        var listed = new HashSet<string>();
        JsonObject frame;
        do
        {
            frame = await ExtensionAsync(client);
            switch (frame["cmd"]!.GetValue<long>())
            {
                case 202:
                    listed = [.. frame["ps"]!.AsArray().Select(row => row!["uid"]!.GetValue<string>()).Where(uid => uid != me)];
                    break;
                case 200 when frame["t"]!.GetValue<long>() == 1:
                    listed.Add(frame["p"]!["uid"]!.GetValue<string>());
                    break;
                case 200:
                    listed.Remove(frame["p"]!["uid"]!.GetValue<string>());
                    break;
            }
        }
        while (frame["cmd"]!.GetValue<long>() != 904);

        Assert.InRange(listed.Count, 1, XocDiaTuLinhSeating.Listed);
        Assert.All(listed, uid => Assert.Contains(uid, botUids));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await client.SendAsync(Request(Room, 900, new JsonObject { ["eid"] = Even, ["v"] = 10_000 }));

        // Every 901 until the plate opens: the crowd's chips last, under no player's uid; a guest's, each a chip.
        var crowd = 0;
        var clicks = 0;
        long even = 0;
        while ((frame = await ExtensionAsync(client))["cmd"]!.GetValue<long>() != 907)
        {
            if (frame["cmd"]!.GetValue<long>() != 901)
            {
                continue;
            }

            var bettors = frame["ps"]!.AsArray();
            for (var i = 0; i < bettors.Count; i++)
            {
                var uid = bettors[i]!["uid"]!.GetValue<string>();
                var chips = bettors[i]!["b"]!.AsArray();
                if (uid == XocDiaTuLinhNarrator.CrowdUid)
                {
                    Assert.Equal(bettors.Count - 1, i);
                    crowd += chips.Count;
                }
                else if (botUids.Contains(uid))
                {
                    clicks += chips.Count;
                    Assert.All(chips, chip => Assert.Contains(chip!["v"]!.GetValue<long>(), XocDiaTuLinhWire.Chips));
                }
            }

            even = frame["ets"]!.AsArray()[Even]!["v"]!.GetValue<long>();
        }

        Assert.True(crowd > 0, "the crowd's chips flew");
        Assert.True(clicks > 0, "the seated guests clicked");
        Assert.True(even > 10_000, $"Chẵn holds the player's money and the table's: {even}");

        // The payout: the player's own line, and the guests that clicked.
        var paid = (await client.NextAsync(cmd: 908, within: TimeSpan.FromSeconds(15)))["ps"]!.AsArray().Select(row => row!["dn"]!.GetValue<string>()).ToList();
        Assert.Contains("xocdiashow9", paid);
        Assert.Contains(paid, name => name.StartsWith("xdguestshow", StringComparison.Ordinal));

        // Nothing of the virtual table in the database: the player's rows alone, no ledger entry for a name.
        var others = string.Join(',', bots);
        var players = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_player WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({players}) AND a.owner_id IN ({others})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.XocDiaRound})
            """));

        // Nor in the rows that name no bot (server-b6): the round's gates hold the player's stake alone — the guests' clicks are
        // only told — and the escrows took the player's one bet, and paid out as much, no more.
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.xocdia_bet WHERE player_id = {player.PlayerId}");
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(amount), 0)::bigint FROM game.xocdia_bet WHERE round_id = {round}"));
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.xocdia_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_gate WHERE round_id <> {round}"));
        var escrows = $"FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = {(short)AccountKind.XocDiaRoundEscrow}";
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0)::bigint {escrows}"));
        Assert.Equal(-10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount < 0), 0)::bigint {escrows}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) {escrows} AND a.owner_id <> {round}"));
    }

    /// <summary>
    /// The virtual table's guests talk (owner, 2026-10-15: bot chat, a switch of its own): a line of a guest the room's list
    /// shows comes to the player watching it, under the guest's uid, in the client's own words or one of its emotions — and
    /// nothing of it is written: the chat's table holds none.
    /// </summary>
    [Fact]
    public async Task The_virtual_tables_guests_talk_to_the_room_and_nothing_of_it_is_written()
    {
        await using var host = await HostAsync(virtualTable: true, chat: true);
        var bots = new List<long>();
        for (var i = 1; i <= NamesMade; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdtalk{i:00}", $"xdtalkshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            bots.Add(provisioned.Value);
        }

        var botUids = bots.Select(bot => bot.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync("xocdia010", "xocdiashow10");
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(player);
        const string Room = "SD_HoangKimLongPlugin";
        await client.SendAsync(Request(Room, 1950));
        Assert.Equal(1950, (await client.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());

        // The list as the client keeps it, until a line comes: an idle line within 6 s of the first round, a call sooner.
        var listed = new HashSet<string>();
        var until = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        JsonObject frame;
        do
        {
            frame = await ExtensionAsync(client);
            switch (frame["cmd"]!.GetValue<long>())
            {
                case 202:
                    listed = [.. frame["ps"]!.AsArray().Select(row => row!["uid"]!.GetValue<string>()).Where(uid => uid != me)];
                    break;
                case 200 when frame["t"]!.GetValue<long>() == 1:
                    listed.Add(frame["p"]!["uid"]!.GetValue<string>());
                    break;
                case 200:
                    listed.Remove(frame["p"]!["uid"]!.GetValue<string>());
                    break;
            }
        }
        while (frame["cmd"]!.GetValue<long>() != XocDiaTuLinhWire.Chat && DateTimeOffset.UtcNow < until);

        Assert.Equal(XocDiaTuLinhWire.Chat, frame["cmd"]!.GetValue<long>());
        var speaker = frame["uid"]!.GetValue<string>();
        Assert.Contains(speaker, botUids);
        Assert.Contains(speaker, listed);
        string[] words =
        [
            .. XocDiaTuLinhChatComposer.IdleLines, .. XocDiaTuLinhChatComposer.WonLines, .. XocDiaTuLinhChatComposer.LostLines, XocDiaTuLinhChatComposer.WonOnEven,
            XocDiaTuLinhChatComposer.LostOnOdd, .. XocDiaTuLinhChatComposerTests.CallsOf.Values.SelectMany(calls => calls),
            .. Enumerable.Range(1, XocDiaTuLinhChatComposer.EmotionCount).Select(emotion => "emo_" + emotion.ToString(CultureInfo.InvariantCulture)),
        ];
        Assert.Contains(frame["mgs"]!.GetValue<string>(), words);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_chat"));
    }

    /// <summary>
    /// A zone that joins is told its hidden users again once its client took the room in (GV:538-542, 1228-1254, 1771: a fade of
    /// 0.2 s after the 1950's answer, then showFull shows its list's count without them, until a 1105, a 200 or a 904): a 1105 a
    /// second or so after its snapshot, the same count. (A zone that comes while the plate is shaken is shown a fresh snapshot
    /// when betting opens, which carries them: this one comes once betting is open.)
    /// </summary>
    [Fact]
    public async Task A_zone_that_joins_is_told_its_hidden_users_again_once_its_client_took_the_room_in()
    {
        await using var host = await HostAsync();
        var watching = await host.SignUpAsync("xocdia013", "xocdiashow13");
        var player = await host.SignUpAsync("xocdia011", "xocdiashow11");
        await using var observer = await host.ConnectAsync(watching);
        await using var client = await host.ConnectAsync(player);
        const string Room = "SD_PhongBachHoPlugin";
        await observer.SendAsync(Request(Room, 1950));
        await observer.NextAsync(cmd: 202);
        await observer.NextAsync(cmd: 904, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(200), Ct);

        await client.SendAsync(Request(Room, 1950));
        Assert.Equal(1950, (await client.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        var snapshot = await client.NextAsync(cmd: 202);
        var shownAt = DateTimeOffset.UtcNow;
        Assert.Equal(XocDiaTuLinhWire.Playing, snapshot["gS"]!.GetValue<long>());

        // Every 1105 within three seconds of the snapshot: when it came, and the hidden users it told.
        var told = new List<(TimeSpan At, long Hidden)>();
        for (var left = TimeSpan.FromSeconds(3); left > TimeSpan.Zero; left = shownAt + TimeSpan.FromSeconds(3) - DateTimeOffset.UtcNow)
        {
            JsonArray frame;
            try
            {
                frame = await client.ReceiveAsync(left);
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                break;
            }

            if (frame[1] is JsonObject body && body["cmd"]!.GetValue<long>() == 1105)
            {
                told.Add((DateTimeOffset.UtcNow - shownAt, body["ruc"]!.GetValue<long>()));
            }
        }

        Assert.Contains(told, one => one.At >= TimeSpan.FromSeconds(0.7));
        Assert.All(told, one => Assert.Equal(snapshot["ruc"]!.GetValue<long>(), one.Hidden));
    }

    /// <summary>
    /// The rooms' virtual top (owner, 2026-10-16: "chưa có top ảo"): the ranking (1960) shows the crowd's names game 14 races
    /// today — ranked from 1, the most staked first, in whole thousands — beside the real stakers; none of it is written.
    /// </summary>
    [Fact]
    public async Task The_rooms_ranking_shows_the_virtual_tops_racers()
    {
        await using var host = await HostAsync(virtualTable: true, top: true);
        for (var i = 1; i <= NamesMade; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdtop{i:00}", $"xdtopshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
        }

        var player = await host.SignUpAsync("xocdia012", "xocdiashow12");
        await using var client = await host.ConnectAsync(player);
        await client.SendAsync(Request("SD_HoangKimLongPlugin", 1960, new JsonObject { ["t"] = "BET" }));
        var rows = (await client.NextAsync(cmd: 1960))["d"]!.AsArray().Select(row => row!.AsObject()).ToList();

        Assert.NotEmpty(rows);
        Assert.Equal(Enumerable.Range(1, rows.Count).Select(rank => (long)rank), rows.Select(row => row["r"]!.GetValue<long>()));
        Assert.All(rows, row => Assert.StartsWith("xdtopshow", row["dN"]!.GetValue<string>(), StringComparison.Ordinal));
        List<long> amounts = [.. rows.Select(row => row["m"]!.GetValue<long>())];
        Assert.All(amounts, amount => Assert.True(amount > 0 && amount % 1_000 == 0, $"{amount}"));
        Assert.Equal(amounts.OrderDescending(), amounts);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_bet"));
    }

    /// <summary>Sấp Đôi is not a gate of Hoàng Kim Long (six gates): a bet on it is refused unposted — words the client shows nothing for.</summary>
    [Fact]
    public async Task A_bet_on_a_gate_the_room_does_not_show_is_refused_and_moves_nothing()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xocdia002", "xocdiashow2");
        await using var client = await host.ConnectAsync(player);
        await client.SendAsync(Request("SD_HoangKimLongPlugin", 1950));
        Assert.Equal(1950, (await client.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(6, (await client.NextAsync(cmd: 202))["ets"]!.AsArray().Count);

        await client.SendAsync(Request("SD_HoangKimLongPlugin", 900, new JsonObject { ["eid"] = DoublePair, ["v"] = 1_000 }));

        Assert.Equal("Cược không hợp lệ", (await client.NextAsync(cmd: 1))["mgs"]!.GetValue<string>());
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_bet"));
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>The body of the next Extension frame, whatever its cmd.</summary>
    private static async Task<JsonObject> ExtensionAsync(DualClient client)
    {
        while (true)
        {
            var frame = await client.ReceiveAsync(TimeSpan.FromSeconds(20));
            if (frame.Count > 1 && frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body)
            {
                return body;
            }
        }
    }

    private static JsonArray Request(string plugin, long cmd, JsonObject? body = null)
    {
        body ??= [];
        body["cmd"] = cmd;
        return new JsonArray(6, "ShakeDisk", plugin, body);
    }

    private async Task<XocDiaHost> HostAsync(bool virtualTable = false, bool chat = false, bool top = false, bool jackpot = false, IBotKnobs? knobs = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(XocDiaTuLinhOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        return new XocDiaHost(db, virtualTable, chat, top, jackpot, knobs);
    }

    /// <summary>
    /// The real game host on an in-memory server and a fresh database, Xóc Đĩa on the short schedule — with its virtual table
    /// when asked, the game the only one that shows bots, its guests' chat, as fast as it goes, and its virtual top.
    /// </summary>
    private sealed class XocDiaHost : WebApplicationFactory<Program>
    {
        private readonly bool _virtualTable;
        private readonly bool _chat;
        private readonly bool _top;
        private readonly bool _jackpot;
        private readonly IBotKnobs? _knobs;

        public XocDiaHost(TestDatabase db, bool virtualTable, bool chat, bool top, bool jackpot = false, IBotKnobs? knobs = null)
        {
            Db = db;
            _knobs = knobs;
            _virtualTable = virtualTable;
            _chat = chat;
            _top = top;
            _jackpot = jackpot;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(CultureInfo.InvariantCulture) })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-xocdia", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>
        /// The Dual socket, logged in as the client does (DualSocket.ts:66-76): the ws token on the URL, the signature in the LogIn — in JSON,
        /// or in MessagePack unless <paramref name="json"/>.
        /// </summary>
        public async Task<DualClient> ConnectAsync(SignedIn player, bool json = true)
        {
            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, "/ws/dual?token=" + Uri.EscapeDataString(player.Tokens.WsToken)), Ct);
            var client = new DualClient(socket, json);
            await client.SendAsync(new JsonArray(
                1, "ShakeDisk", "", "", new JsonObject { ["info"] = """{"username":"x"}""", ["signature"] = player.Tokens.Signature, ["pid"] = 4, ["subi"] = true, ["slom"] = false }));
            Assert.Equal("""[1,true]""", (await client.ReceiveAsync()).ToJsonString());
            return client;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(CultureInfo.InvariantCulture));
            if (_virtualTable)
            {
                builder.UseSetting(XocDiaTuLinhHosting.VirtualEnabledKey, "true");
                // The crowd's names for game 14, sized for the test's: 40 seat names — some 8 of them Hoàng Kim Long's candidates,
                // the rest the small rooms' regulars — and 12 standing guests at the peak, each for its whole stint: most of the
                // names, the rest free.
                builder.UseSetting(CrowdUses.ReserveKey, NamesMade.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("Crowd:Uses:14:Seats:Size", "40");
                builder.UseSetting("Crowd:Uses:14:Guests:Size", "12");
            }

            if (_chat)
            {
                builder.UseSetting(XocDiaTuLinhHosting.VirtualChatEnabledKey, "true");
                builder.UseSetting(XocDiaTuLinhHosting.VirtualChatPerMinuteKey, "600");
            }

            if (_top)
            {
                // Two in three of the names race today, some ten a room. The places draw from the names no top races
                // (CrowdUses.Placeable), a third of them here: 12 seat names and 4 guests take most of those.
                builder.UseSetting(XocDiaTuLinhHosting.VirtualTopEnabledKey, "true");
                builder.UseSetting("Crowd:Uses:14:Racers:Size", "40");
                builder.UseSetting("Crowd:Uses:14:Seats:Size", "12");
                builder.UseSetting("Crowd:Uses:14:Guests:Size", "4");
            }

            if (_jackpot)
            {
                // Hoang Kim Long's jackpot (LAB ONLY): its switch, and public sign-up closed, as the sandbox has it.
                builder.UseSetting(JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId), "true");
                builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            }

            builder.ConfigureServices(services =>
            {
                services.AddSingleton(Short);
                if (_knobs is not null)
                {
                    // The bot settings in force, in place of the host's own (the last registration is the one resolved).
                    services.AddSingleton(_knobs);
                }
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The client's side of the Dual socket, JSON text as DualSocket sends it — or MessagePack, its default, unless <paramref name="json"/>.</summary>
    internal sealed class DualClient(WebSocket socket, bool json = true) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

        public Task SendAsync(JsonArray frame) =>
            json
                ? socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct)
                : socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct);

        /// <summary>The next frame.</summary>
        public async Task<JsonArray> ReceiveAsync(TimeSpan? within = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(within ?? Patience);
            var buffer = new byte[64 * 1024];
            var length = 0;
            while (true)
            {
                if (length == buffer.Length)
                {
                    Array.Resize(ref buffer, buffer.Length * 2);
                }

                var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
                length += result.Count;
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new Xunit.Sdk.XunitException($"The socket closed: {socket.CloseStatus} {socket.CloseStatusDescription}.");
                }

                if (result.EndOfMessage)
                {
                    Assert.Equal(json ? WebSocketMessageType.Text : WebSocketMessageType.Binary, result.MessageType);
                    return Assert.IsType<JsonArray>(json
                        ? WireCodec.DecodeJson(buffer.AsMemory(0, length), int.MaxValue)
                        : WireCodec.DecodeMessagePack(buffer.AsMemory(0, length), int.MaxValue));
                }
            }
        }

        /// <summary>The body of the next Extension frame of <paramref name="cmd"/> (and <paramref name="where"/>), the frames before it skipped.</summary>
        public async Task<JsonObject> NextAsync(long cmd, Func<JsonObject, bool>? where = null, TimeSpan? within = null)
        {
            var deadline = DateTimeOffset.UtcNow + (within ?? Patience);
            var skipped = new List<string>();
            while (true)
            {
                var left = deadline - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    throw new Xunit.Sdk.XunitException($"No frame of cmd {cmd} came; skipped: {string.Join(" ", skipped)}");
                }

                JsonArray frame;
                try
                {
                    frame = await ReceiveAsync(left);
                }
                catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
                {
                    throw new Xunit.Sdk.XunitException($"No frame of cmd {cmd} came; skipped: {string.Join(" ", skipped)}");
                }

                if (frame.Count > 1 && frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body
                    && body["cmd"]!.GetValue<long>() == cmd && (where is null || where(body)))
                {
                    Assert.Equal(14, body["gid"]!.GetValue<long>());
                    return body;
                }

                skipped.Add(frame.ToJsonString());
            }
        }

        public ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

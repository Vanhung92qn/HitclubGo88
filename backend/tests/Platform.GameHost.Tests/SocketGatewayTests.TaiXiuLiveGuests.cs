using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's own table (docs/THIET-KE-TAI-XIU-LIVE.md §12, §14; the owner, 2026-11-13: "dùng của riêng ta") on the real game host and a
/// real database, in JSON and in MessagePack: thirty crowd names (kind 3), twelve of them the table's regulars. A fake Dealer's round is open:
/// the guests bet in the totals (1957) and the room's count (1967) beside the page's own stake, and talk (1958, 1959); the page's line comes back
/// to it, a tag's brackets turned; four lines at once, and the fourth is refused in its box; a player who tipped all it had (1961) is refused its
/// line in the client's own words; another page joining mid-round finds the guests in its table (1950) and the chat in its history. A guest
/// tips the Dealer as the room's own tip line (t "TIP", a gift of the page's) in the chat and its history, shown only: no chat row, no tip
/// row, no ledger transaction. The round settles as the Dealer says, the guests with no bet row and no account, the reconciliation clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int TaiXiuLiveNames = 30;
    private const int TaiXiuLiveRegulars = 12;

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Tai_Xiu_Live_seats_its_guests_beside_the_players_and_tells_the_rooms_chat(bool json)
    {
        var settings = new Dictionary<string, string>
        {
            [TaiXiuLiveBotOptions.EnabledKey] = "true",
            [TaiXiuLiveBotOptions.ChatEnabledKey] = "true",
            [TaiXiuLiveBotOptions.ChatPerMinuteKey] = "600",
            // A guest's tip about every 2 s, not every half minute: the test sees one.
            [TaiXiuLiveBotOptions.TipEverySecondsKey] = "2",
            [CrowdUses.ReserveKey] = TaiXiuLiveNames.ToString(CultureInfo.InvariantCulture),
            // The regulars only, each for its whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{TaiXiuLive}:Seats:Size"] = TaiXiuLiveRegulars.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuLive}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        // The drivers', the tables' and the narrator's loops on real time: this test moves no clock.
        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= TaiXiuLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"txguest{i:00}", $"txguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"txguestshow{i:00}";
        }

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLive, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        // The road the client draws (28 at least): thirty past rounds, as the feed backfills a history.
        var history = DateTimeOffset.UtcNow.AddHours(-1);
        for (var i = 0; i < 30; i++)
        {
            await mirror.SettleFromHistoryAsync(TaiXiuLive, 2_000 + i, history.AddMinutes(i), $"{(i % 6) + 1}{((i / 6) % 6) + 1}3", null, null, null, false, history.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive) is { Results.Count: 30 } view ? view : null);

        var player = await host.SignUpAsync("txlive11", "txliveshow11");
        await using var page = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json);
        await LiveLogInAsync(page, player.Tokens.Signature);
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        await UntilTaiXiuLiveAsync(page, 1950);

        // A Dealer round of twenty seconds, ours on it: the guests sit down as it opens, and some bet before our close.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, session, TimeSpan.FromSeconds(20), Ct);
        Assert.Equal(session, (await UntilTaiXiuLiveAsync(page, 1955))["sessionId"]!.GetValue<long>());
        var round = desk.TableOf(TaiXiuLive)!.Table.Round!;
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 1_000, ["eid"] = "BIG", ["sid"] = session }));
        Assert.Equal(Grant - 1_000, (await UntilTaiXiuLiveAsync(page, 1952))["m"]!.GetValue<long>());

        // The totals with the guests' stakes beside the page's (1957), and the room counting them (1967) — whichever is told first.
        JsonObject? totals = null, room = null;
        for (var frames = 0; totals is null || room is null; frames++)
        {
            Assert.True(frames < 400, $"totals {totals?.ToJsonString()}, room {room?.ToJsonString()}");
            if ((await page.ReceiveAsync())[^1] is not JsonObject body)
            {
                continue;
            }

            if (body["cmd"]?.GetValue<long>() == 1957 && Bettors(body) >= 2 && body["bs"]![0]!["v"]!.GetValue<long>() >= 1_000)
            {
                totals ??= body;
            }
            else if (body["cmd"]?.GetValue<long>() == 1967 && body["uC"]!.GetValue<long>() >= 2)
            {
                room ??= body;
            }
        }

        // Every guest's stake a sum of the client's chips; the page and the regulars at the table (the bot layer's draw: about as many as
        // asked), never more names than exist.
        Assert.All(totals["bs"]!.AsArray(), gate => Assert.Equal(0, gate!["v"]!.GetValue<long>() % 1_000));
        Assert.InRange(Bettors(totals), 2, 1 + (2 * TaiXiuLiveNames));
        Assert.InRange(room["uC"]!.GetValue<long>(), 2, 1 + TaiXiuLiveNames);

        // The page's line comes back to it, trimmed, a tag's brackets turned; a guest talks.
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1958, ["mgs"] = "  chào <b>cả nhà</b>  " }));
        var own = await UntilTaiXiuLiveAsync(page, 1958, frame => frame["dn"]?.GetValue<string>() == "txliveshow11");
        Assert.Equal("chào ‹b›cả nhà‹/b›", own["mgs"]!.GetValue<string>());
        Assert.Equal("CHAT", own["t"]!.GetValue<string>());
        var guestLine = await UntilTaiXiuLiveAsync(page, 1958, frame => frame["dn"] is { } name && guests.ContainsValue(name.GetValue<string>()));
        Assert.DoesNotContain('<', guestLine["mgs"]!.GetValue<string>());

        // Four lines at once: the player's budget takes three, the fourth is refused in its own box — a red line without a name.
        for (var i = 0; i < 4; i++)
        {
            await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1958, ["mgs"] = $"dòng {i}" }));
        }

        Assert.Equal("Bạn không thể spam chat", (await UntilTaiXiuLiveAsync(page, 1958, frame => frame["dn"] is null))["mgs"]!.GetValue<string>());

        // A player who tipped all it had (the biggest gift, 10,000,000): its line is refused in its own box, in the client's own words.
        var broke = await host.SignUpAsync("txlive13", "txliveshow13");
        await using var poor = await host.ConnectAsync("tx-live", broke.Tokens.WsToken, json);
        await LiveLogInAsync(poor, broke.Tokens.Signature);
        await poor.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        await UntilTaiXiuLiveAsync(poor, 1950);
        await poor.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1961, ["m"] = 10_000_000, ["sid"] = session }));
        Assert.Equal(Grant - 10_000_000, (await UntilTaiXiuLiveAsync(poor, 1961))["ba"]!.GetValue<long>());
        await poor.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1958, ["mgs"] = "hết tiền rồi" }));
        Assert.Equal("Số dư của bạn phải trên 20.000 để có thể chat", (await UntilTaiXiuLiveAsync(poor, 1958, frame => frame["dn"] is null))["mgs"]!.GetValue<string>());

        // Another player joining mid-round: the guests in its table, the room's lines in its history, oldest first.
        var other = await host.SignUpAsync("txlive12", "txliveshow12");
        await using var joining = await host.ConnectAsync("tx-live", other.Tokens.WsToken, json);
        await LiveLogInAsync(joining, other.Tokens.Signature);
        await joining.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        var joined = await UntilTaiXiuLiveAsync(joining, 1950);
        Assert.Equal(session, joined["sessionId"]!.GetValue<long>());
        Assert.True(Bettors(joined) >= 2, joined["bs"]!.ToJsonString());
        Assert.True(joined["bs"]![0]!["v"]!.GetValue<long>() >= 1_000);
        await joining.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1959 }));
        var lines = (await UntilTaiXiuLiveAsync(joining, 1959))["d"]!.AsArray();
        Assert.InRange(lines.Count, 2, Platform.GameHost.Games.Live.Chat.LivestreamChat.HistoryLines);
        Assert.Contains(lines, line => line!["dn"]?.GetValue<string>() == "txliveshow11" && line["mgs"]!.GetValue<string>() == "chào ‹b›cả nhà‹/b›");
        Assert.Contains(lines, line => line!["dn"] is { } name && guests.ContainsValue(name.GetValue<string>()));
        Assert.DoesNotContain(lines, line => line!["dn"] is null);

        // 🔴 Its table told, the guests' next line comes as a line — never another table (1950 makes the client load the video again): a chat line
        // counts as nothing told, so it never leaves the zone waiting for a newer table.
        for (var frames = 0; ; frames++)
        {
            Assert.True(frames < 200, "no guest's line in 200 frames");
            if ((await joining.ReceiveAsync())[^1] is not JsonObject body)
            {
                continue;
            }

            Assert.NotEqual(1950, body["cmd"]?.GetValue<long>());
            if (body["cmd"]?.GetValue<long>() == 1958 && body["dn"] is { } speaker && guests.ContainsValue(speaker.GetValue<string>()))
            {
                break;
            }
        }

        // 🔴 A guest tips the Dealer (live-shared-1's TellTip): the room's own tip line, a gift of the page's, and in the history the page asks
        // for — shown only, the rows and the ledger counted below.
        var guestTip = await UntilTaiXiuLiveAsync(joining, 1958, frame => frame["t"]?.GetValue<string>() == "TIP"
            && frame["dn"] is { } name && guests.ContainsValue(name.GetValue<string>()));
        Assert.Contains(guestTip["tA"]!.GetValue<long>(), Platform.Protocol.TaiXiu.Live.TaiXiuLiveWire.TipAmounts);
        Assert.False(string.IsNullOrEmpty(guestTip["dN"]?.GetValue<string>()), guestTip.ToJsonString());
        await joining.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1959 }));
        var told = (await UntilTaiXiuLiveAsync(joining, 1959))["d"]!.AsArray();
        Assert.Contains(told, line => line!["t"]?.GetValue<string>() == "TIP" && line["dn"]?.GetValue<string>() == guestTip["dn"]!.GetValue<string>()
            && line["tA"]?.GetValue<long>() == guestTip["tA"]!.GetValue<long>());

        // Our close, the Dealer's 4-5-6: the page's Tài comes back 1,980; the guests' money stays in the host's memory.
        await ShiftLiveRoundAsync(host, round.Id, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(TaiXiuLive, session, "456", Ct);
        var finish = await UntilTaiXiuLiveAsync(page, 1956);
        Assert.Equal("456", finish["resultRaw"]!.GetValue<string>());
        Assert.Equal(1_980, finish["wns"]![0]!["wm"]!.GetValue<long>());
        Assert.Equal(Grant - 1_000 + 1_980, await MainBalanceAsync(host, "txlive11"));

        // The round's statistics list the page's bet and the guests' as the table showed them (its plan drawn again), each with its name.
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1965, ["sid"] = session }));
        var listed = (await UntilTaiXiuLiveAsync(page, 1965))["htr"]!.AsArray().SelectMany(gate => gate!["bs"]!.AsArray()).ToList();
        Assert.Contains(listed, bet => bet!["dn"]!.GetValue<string>() == "txliveshow11" && bet["m"]!.GetValue<long>() == 1_000);
        Assert.Contains(listed, bet => guests.ContainsValue(bet!["dn"]!.GetValue<string>()));
        Assert.All(listed, bet => Assert.Equal(0, bet!["m"]!.GetValue<long>() % 1_000));

        // No guest has a bet row, nor an account of the kinds a player holds (an escrow's owner is its round's id: the same numbers, not a guest).
        var ids = string.Join(',', guests.Keys);
        var playerKinds = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind IN ({playerKinds}) AND owner_id IN ({ids})"));
        Assert.True(await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind IN ({playerKinds})") > 0, "the check sees the players' accounts");

        // 🔴 The guests' lines and tips are shown only: not one chat row, and the one tip (row, chat row, ledger transaction) is the broke player's
        // 10,000,000 — the same questions see the page's own lines and that tip.
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.True(await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE kind = 1 AND player_id = {player.PlayerId}") > 0, "the check sees the page's lines");
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_chat WHERE kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(10_000_000, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.live_tip WHERE player_id = {broke.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>How many bet the gates of a 1957 or a 1950, the four together (a bettor of two gates counts twice).</summary>
    private static long Bettors(JsonObject frame) => frame["bs"]!.AsArray().Sum(gate => gate!["uC"]!.GetValue<long>());
}

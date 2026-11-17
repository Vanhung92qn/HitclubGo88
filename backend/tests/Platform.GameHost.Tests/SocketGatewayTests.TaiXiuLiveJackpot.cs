using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
/// Sunwin's jackpot shared on Tài Xỉu Live's table (live-core-4; the owner, 2026-11-13: the whole pot, among our players AND our guests, by stake),
/// on the real host and a real database, in JSON and in MessagePack: thirty crowd names, twelve of them at the table. A fake Dealer round opens with
/// its pot: the meter shows it (1955, and 1950 to a page joining mid-round); the page stakes Xỉu and Lẻ; the round closes on its own clock, the
/// guests' stakes told to the close; the Dealer's 3-3-3 with the mini slot's 3,3 pops on Xỉu and Lẻ. The page is told the pop and its own share (1956
/// <c>totalBetJackpotAmount</c>, <c>Jws</c>), its gold the ledger's; the shares add up to the pot to the coin, the guests' the rest. Then a pop of
/// Sunwin's our table did not run (a Dealer round too short for our window). The jackpot's history (1963, live-core-7: every pop the worker's
/// recorder saw) lists both, newest first — the one our table ran with the core's shares, the other shared among the guests on its gates, shown
/// only and never written; the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Tai_Xiu_Live_shares_a_sunwin_pop_among_its_players_and_its_guests(bool json)
    {
        const long Pot = 50_000_000;
        var settings = new Dictionary<string, string>
        {
            [TaiXiuLiveBotOptions.EnabledKey] = "true",
            [CrowdUses.ReserveKey] = TaiXiuLiveNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuLive}:Seats:Size"] = TaiXiuLiveRegulars.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuLive}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        // The drivers', the tables' and the narrator's loops on real time: this test moves no clock.
        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= TaiXiuLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"txpot{i:00}", $"txpotshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"txpotshow{i:00}";
        }

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLive, open: true, "the tests", "open for the tests", Ct));
        var mirror = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(mirror, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var history = DateTimeOffset.UtcNow.AddHours(-1);
        for (var i = 0; i < 30; i++)
        {
            await mirror.SettleFromHistoryAsync(TaiXiuLive, 3_000 + i, history.AddMinutes(i), $"{(i % 6) + 1}{((i / 6) % 6) + 1}4", null, null, null, false, history.AddMinutes(i), Ct);
        }

        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive) is { Results.Count: 30 } view ? view : null);

        var player = await host.SignUpAsync("txlive21", "txliveshow21");
        var uid = await host.Db.ScalarAsync<long>("SELECT id FROM identity.player WHERE username = 'txlive21'");
        await using var page = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json);
        await LiveLogInAsync(page, player.Tokens.Signature);
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        await UntilTaiXiuLiveAsync(page, 1950);

        // A Dealer round opening with its pot: the meter is Sunwin's.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, session, TimeSpan.FromSeconds(20), new LiveFakeJackpot(Pot, "3,3"), Ct);
        var start = await UntilTaiXiuLiveAsync(page, 1955);
        Assert.Equal((session, Pot), (start["sessionId"]!.GetValue<long>(), start["jackpotAmount"]!.GetValue<long>()));
        var round = desk.TableOf(TaiXiuLive)!.Table.Round!;
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 10_000, ["eid"] = "SMALL", ["sid"] = session }));
        await UntilTaiXiuLiveAsync(page, 1952);
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1952, ["b"] = 1_000, ["eid"] = "ODD", ["sid"] = session }));
        Assert.Equal(Grant - 11_000, (await UntilTaiXiuLiveAsync(page, 1952))["m"]!.GetValue<long>());

        // Another player joining mid-round sees the meter in its table.
        var other = await host.SignUpAsync("txlive22", "txliveshow22");
        await using var joining = await host.ConnectAsync("tx-live", other.Tokens.WsToken, json);
        await LiveLogInAsync(joining, other.Tokens.Signature);
        await joining.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal(Pot, (await UntilTaiXiuLiveAsync(joining, 1950))["jackpotAmount"]!.GetValue<long>());

        // Our close on its own clock — the guests' plan all put down before it, told to the close —, then the Dealer's 3-3-3 with 3,3: Xỉu and Lẻ pop.
        await UntilLiveAsync(() => desk.TableOf(TaiXiuLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round.Id ? closed : null);
        await feed.RevealAsync(TaiXiuLive, session, "333", new LiveFakeJackpot(Pot, "3,3"), Ct);
        var finish = await UntilTaiXiuLiveAsync(page, 1956, frame => frame["sessionId"]!.GetValue<long>() == session);
        Assert.Equal(("333", "SMALL,ODD", Pot), (finish["resultRaw"]!.GetValue<string>(), finish["betTypeResult"]!.GetValue<string>(), finish["totalBetJackpotAmount"]!.GetValue<long>()));
        var jws = Assert.Single(finish["Jws"]!.AsArray())!;
        Assert.Equal(uid.ToString(CultureInfo.InvariantCulture), jws["uid"]!.GetValue<string>());
        var share = jws["wm"]!.GetValue<long>();
        Assert.InRange(share, 1, Pot);
        var line = Assert.Single(finish["wns"]!.AsArray())!;
        Assert.Equal(21_780, line["wm"]!.GetValue<long>());
        Assert.Equal(Grant - 11_000 + 21_780 + share, line["m"]!.GetValue<long>());
        Assert.Equal(Grant - 11_000 + 21_780 + share, await MainBalanceAsync(host, "txlive21"));

        // The other page is told the pop, with no share of its own.
        var seen = await UntilTaiXiuLiveAsync(joining, 1956, frame => frame["sessionId"]!.GetValue<long>() == session);
        Assert.Equal((Pot, "[]"), (seen["totalBetJackpotAmount"]!.GetValue<long>(), seen["Jws"]!.ToJsonString()));

        // The pop as the core decided it: shared, to the coin; the page's share the one it was told; the guests' the rest, shown only.
        var pop = await host.Services.GetRequiredService<LiveJackpotStore>().ReadPopAsync(TaiXiuLive, session, Ct);
        Assert.NotNull(pop);
        Assert.Equal(LiveJackpotReason.Shared, pop.Reason);
        Assert.Equal(Pot, pop.Shares.Sum(s => s.Won));
        Assert.Equal(share, Assert.Single(pop.Shares, s => s.Wallet).Won);
        Assert.All(pop.Shares.Where(s => !s.Wallet), s => Assert.Contains(s.Name, guests.Values));
        Assert.Equal(share, pop.Paid);

        // A pop of Sunwin's our table did not run: a Dealer round too short for our window (5 s of betting — our 3 s margin and 5 s least
        // leave none), 5-5-5 with the mini slot's 5,5 on another pot: Tài and Lẻ pop, and no round of ours is there.
        const long Other = 70_000_000;
        var alone = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLive, alone, TimeSpan.FromSeconds(5), new LiveFakeJackpot(Other, "5,5"), Ct);
        await feed.RevealAsync(TaiXiuLive, alone, "555", new LiveFakeJackpot(Other, "5,5"), Ct);
        Assert.Null(await host.Services.GetRequiredService<LiveBetStore>().ReadRoundOfSessionAsync(TaiXiuLive, alone, Ct));

        // The worker's recorder (live-core-7) records Sunwin's two pops, once each.
        var recorder = new LiveSunwinPopRecorder(host.Db.App, new LiveRulesCatalog(), TimeProvider.System, NullLogger<LiveSunwinPopRecorder>.Instance);
        Assert.Equal(2, await recorder.RecordAsync(Ct));
        Assert.Equal(0, await recorder.RecordAsync(Ct));

        // The jackpot's history (the owner's (b)): Sunwin's two pops, newest first. The one our table did not run is shared among the guests the
        // virtual table's plan puts on its gates, by stake, to the coin — shown only; the one it ran lists the core's shares.
        await page.SendAsync(TaiXiuLiveFrame(new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        var listed = await UntilTaiXiuLiveAsync(page, 1963);
        Assert.Equal(2, listed["count"]!.GetValue<long>());
        var items = listed["items"]!.AsArray();
        Assert.Equal(2, items.Count);
        var theirs = items[0]!;
        Assert.Equal((Other, "5,5,5,5,5", alone), (theirs["jackpotValue"]!.GetValue<long>(), theirs["jackpotResult"]!.GetValue<string>(), theirs["sid"]!.GetValue<long>()));
        var made = theirs["wns"]!.AsArray();
        Assert.NotEmpty(made);
        Assert.All(made, w => Assert.Contains(w!["dn"]!.GetValue<string>(), guests.Values));
        Assert.Equal(Other, made.Sum(w => w!["wm"]!.GetValue<long>()));
        var item = items[1]!;
        Assert.Equal((Pot, "3,3,3,3,3", session), (item["jackpotValue"]!.GetValue<long>(), item["jackpotResult"]!.GetValue<string>(), item["sid"]!.GetValue<long>()));
        Assert.Contains(item["wns"]!.AsArray(), w => w!["dn"]!.GetValue<string>() == "txliveshow21" && w["wm"]!.GetValue<long>() == share && w["bA"]!.GetValue<long>() == 11_000);
        Assert.Equal(pop.Shares.Count, item["wns"]!.AsArray().Count);

        // 🔴 The guests' shares are never written: the core holds the one pop our table shared, nothing of the other.
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_jackpot_pop WHERE game_id = {TaiXiuLive}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}

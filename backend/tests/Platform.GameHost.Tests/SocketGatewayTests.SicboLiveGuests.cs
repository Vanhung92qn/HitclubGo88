using System.Globalization;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Sicbo.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Live's virtual table and its guests' tips on the real game host and a real database (docs/THIET-KE-SICBO-LIVE.md §4.4–§4.5): with the
/// table and its chat on and the crowd's names at the table, the page is shown the guests' chips in <c>tableBets</c> and <c>qbPlayerCount</c>
/// while a player's own answer (103) holds its own bets alone; the room is told DEALER_TIPS from crowd names, each a gift of the page's — shown
/// only. A player's real tip of 10 000 is the one tip row and the one tip transaction there is; no guest has a chat row, a tip row or a bet row;
/// the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int SicboLiveNames = 20;

    /// <summary>How many of them stand at the table at the audience's peak: half.</summary>
    private const int SicboLiveGuestsAtPeak = 10;

    /// <summary>How many of the guests' tips the test waits to hear.</summary>
    private const int SicboLiveGuestTipsHeard = 6;

    [Fact]
    public async Task Sicbo_Live_guests_show_on_the_table_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [SicboLiveBotOptions.EnabledKey] = "true",
            [SicboLiveBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [SicboLiveBotOptions.TipEverySecondsKey] = "1",
            [SicboLiveBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = SicboLiveNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{SicboLive}:Guests:Size"] = SicboLiveGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{SicboLive}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= SicboLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"sbguest{i:00}", $"sbguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"sbguestshow{i:00}";
        }

        // A past result: the page's road is never empty.
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var past = feed.NextSessionId();
        await feed.OpenAsync(SicboLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(SicboLive, past, "256", Ct);
        await UntilLiveAsync(() => desk.TableOf(SicboLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SicboLive, open: true, "the tests", "open for the tests", Ct));

        // The roster read the crowd's names when the host started — before they were made: read them now, as it does every five minutes.
        var crowd = host.Services.GetRequiredService<SicboLiveCrowd>();
        var names = await new SicboHistoryStore(host.Db.App, SicboVariants.TaiPhuGameId).ReadCrowdNamesAsync(Ct);
        crowd.Know(names);
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        var session = past + 1;
        await feed.OpenAsync(SicboLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(SicboLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // A page: its game socket makes the guests' audience; its chat socket hears the room.
        var player = await host.SignUpAsync("sbl021", "sblshow21");
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, player)}{SicboLiveQuery}");
        await ReceiveC5Async(page, code: 100);
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "sicbo_77783");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");

        // The guests' chips on the table the page is shown — and the player's own answer holds its own bet alone.
        var shown = await ReceiveSicboLiveAsync(page, frame => Code(frame) == 101 && frame["qbPlayerCount"]!.GetValue<int>() > 0);
        Assert.NotEmpty(shown["tableBets"]!.AsObject());
        await SendC5Async(page, """{"code":200,"tableId":"77783","gameId":"sb_77783","bets":[{"type":"big","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"big":10000}}""", (await ReceiveSicboLiveAsync(page, frame => Code(frame) == 103)).ToJsonString());

        // 🔴 The guests tip the dealer (TellTip): told the room as DEALER_TIPS, from a crowd name, a gift of the page's.
        var heard = new List<JsonObject>();
        while (heard.Count < SicboLiveGuestTipsHeard)
        {
            var told = (await ReceiveChatAsync(chat, "BACK_USER_EVENT"))["body"]!.AsObject();
            if (guests.ContainsValue(told["senderFullName"]!.GetValue<string>()))
            {
                heard.Add(told);
            }
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, (IReadOnlySet<long>)SicboLiveWire.Gifts);
        });

        // The player's real tip of 10 000: the page reads its balance; the room is told.
        await SendC5Async(page, """{"code":201,"roomId":"sicbo_77783","tableId":"77783","gameId":"sb_77783","amount":10000}""");
        Assert.Equal("""{"code":103,"bets":{}}""", (await ReceiveSicboLiveAsync(page, frame => Code(frame) == 103)).ToJsonString());
        Assert.Equal(Grant - 20_000, await MainBalanceAsync(host, "sbl021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, a bet row or a ledger transaction — the player's bet, tip and its one tip
        // transaction are all there is, the same questions seeing them.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {SicboLive} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(10_000, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.live_tip WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}

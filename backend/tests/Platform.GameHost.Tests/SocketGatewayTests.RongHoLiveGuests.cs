using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.RongHo.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ Live's virtual table and its guests' tips on the real game host and a real database (docs/THIET-KE-RONG-HO-LIVE.md §4.3, §4.5): with
/// the virtual table and its chat on, a page open and the crowd's names at the table, the page is shown the guests' chips on the table (more
/// than our players' money, with them counted), and the room is told DEALER_TIPS from crowd names, each a gift of the page's — shown only. A
/// player of the page says a line and tips 10 000 in real coins: the chat rows, the tip rows and the ledger's tip transactions are that player's
/// alone — not one of the guests' — and the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The crowd's names: enough that the quietest hour (about a quarter of the peak) still has a dozen guests standing.</summary>
    private const int RongHoLiveNames = 120;

    private const int RongHoLiveGuestsAtPeak = 60;

    private const int RongHoLiveGuestTipsHeard = 6;

    [Fact]
    public async Task Rong_Ho_Live_guests_bet_and_tip_on_the_page_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [RongHoLiveBotOptions.EnabledKey] = "true",
            [RongHoLiveBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [RongHoLiveBotOptions.TipEverySecondsKey] = "1",
            [RongHoLiveBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = RongHoLiveNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{RongHoLive}:Guests:Size"] = RongHoLiveGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{RongHoLive}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= RongHoLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"rhguest{i:00}", $"rhguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"rhguestshow{i:00}";
        }

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RongHoLive, open: true, "the tests", "open for the tests", Ct));
        // The roster read the crowd's names when the host started — before they were made — and reads again in five minutes: read them now,
        // as it does. Its own first read may land after ours and wipe them: the guests must stand three seconds in a row (read again if
        // wiped) — the way 321's and 323's guest tests wait.
        var crowd = host.Services.GetRequiredService<RongHoLiveCrowd>();
        var names = await new RongHoHistoryStore(host.Db.App, RongHoLive).ReadCrowdIdentitiesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.Id).Where(guests.ContainsKey).Order());
        var standing = 0;
        for (var tries = 0; standing < 3; tries++)
        {
            Assert.True(tries < 30, "the crowd's names never stood at the table");
            if (crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0)
            {
                standing++;
            }
            else
            {
                standing = 0;
                crowd.Know(names);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        }

        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(RongHoLive, session, TimeSpan.FromMinutes(1), Ct);
        var ours = await UntilLiveAsync(() => desk.TableOf(RongHoLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The round's plan has its guests' chips — every page is shown the same ones (a crowd big enough that some guests stand at any hour).
        var plan = host.Services.GetRequiredService<RongHoLiveVirtualTable>().PlanOf(ours);
        Assert.True(plan is { Bets.Count: > 0 }, $"{crowd.GuestsAt(ours.OpensAt).Count} guest(s) at the open drew no chip");

        // A page: its game socket makes the guests' audience, its chat socket hears the room.
        var player = await host.SignUpAsync("rhl021", "rhlshow21");
        using var page = await ConnectC5Async(host, $"?gameId=dt_314&token={await TicketOfAsync(host, player)}&tableId=314");
        await ReceiveC5Async(page, code: 100);
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "dragontiger_314");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");

        // The guests' chips on the table: money and players with none of ours yet — display only.
        var shown = await ReceiveRongHoAsync(page, frame => Is(frame, 101) && frame["players"]!.GetValue<int>() > 0);
        Assert.NotEmpty(shown["tableBets"]!.AsObject());

        // 🔴 The guests tip the dealer: told the room as DEALER_TIPS, from a crowd name, a gift of the page's.
        // Heard within two minutes (a turn every 1–1.5 s): a chat that keeps talking without a tip is a failure, not a wait for ever.
        var heard = new List<JsonObject>();
        var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        while (heard.Count < RongHoLiveGuestTipsHeard)
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, $"{heard.Count} of the guests' tips heard in two minutes");
            var told = (await ReceiveChatAsync(chat))["body"]!.AsObject();
            if (told["type"]?.GetValue<string>() is not "DEALER_TIPS")
            {
                continue;
            }

            if (guests.ContainsValue(told["senderFullName"]!.GetValue<string>()))
            {
                heard.Add(told);
            }
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, RongHoLiveChatComposer.TipShares.Select(share => share.Amount));
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"senderUserId":"rhlshow21","message":"Rồng đi ae","type":"MESSAGE"}}""");
        JsonObject echo;
        do
        {
            echo = (await ReceiveChatAsync(chat, "BACK_MESSAGE"))["body"]!.AsObject();
        }
        while (echo["senderFullName"]!.GetValue<string>() != "rhlshow21");

        await SendC5Async(page, """{"code":201,"tableId":"314","roomId":"dragontiger_314","amount":10000,"gameId":"dt_314"}""");
        await ReceiveRongHoAsync(page, frame => Is(frame, 108));
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "rhl021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, a bet or a ledger transaction.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.owner_id IN ({ids}) AND t.reference_kind IN ({LedgerReferenceKind.LiveRound}, {LedgerReferenceKind.LiveTip})
            """));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {RongHoLive} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {RongHoLive} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}

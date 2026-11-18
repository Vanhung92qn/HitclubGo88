using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Baccarat.LongBao;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo's guests on the real game host and a real database (docs/THIET-KE-BACCARAT-LONG-BAO.md §7): with the virtual table and its
/// chat on, a page open and the crowd's names at the table, the page sees the guests' chips and number on our round, and the room is told
/// DEALER_TIPS from crowd names, each a gift of the page's — shown only. A player of the page says a line and tips 10 000 in real coins: the
/// chat rows, the tip rows and the ledger's tip transactions are that player's alone — not one of the guests' — and the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int LongBaoNames = 20;
    private const int LongBaoGuestsAtPeak = 10;
    private const int LongBaoGuestTipsHeard = 6;

    private static readonly TimeSpan LongBaoChatWait = TimeSpan.FromSeconds(90);

    [Fact]
    public async Task Baccarat_Long_Bao_guests_stand_at_the_table_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [BaccaratLongBaoBotOptions.EnabledKey] = "true",
            [BaccaratLongBaoBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [BaccaratLongBaoBotOptions.TipEverySecondsKey] = "1",
            [BaccaratLongBaoBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = LongBaoNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{LongBao}:Guests:Size"] = LongBaoGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{LongBao}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };
        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= LongBaoNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"lgbguest{i:00}", $"lgbguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"lgbguestshow{i:00}";
        }

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(LongBao, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(LongBao, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The roster read the crowd's names when the host started — before they were made: read them now, as it does, until they stand.
        var crowd = host.Services.GetRequiredService<BaccaratLongBaoCrowd>();
        var names = await new BaccaratHistoryStore(host.Db.App, LongBao).ReadCrowdNamesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.PlayerId).Where(guests.ContainsKey).Order());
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

        // A page: it sees the guests' chips on our round (nobody of ours has bet).
        var player = await host.SignUpAsync("lgb021", "lgbshow21");
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, player)}{LongBaoQuery}");
        await ReceiveC5Async(page, code: 100);
        var crowded = await ReceiveBaccaratAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["players"]!.GetValue<int>() > 0);
        Assert.InRange(crowded["players"]!.GetValue<int>(), 1, LongBaoGuestsAtPeak);
        Assert.NotEmpty(crowded["tableBets"]!.AsObject());
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "baccarat_77779");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");

        // 🔴 The guests tip the dealer: told the room as DEALER_TIPS, from a crowd name, a gift of the page's.
        var heard = new List<JsonObject>();
        var deadline = DateTimeOffset.UtcNow + LongBaoChatWait;
        while (heard.Count < LongBaoGuestTipsHeard)
        {
            heard.Add(BodyOf(await ReceiveChatByAsync(chat, deadline, "the guests' tips", frame => Told(frame, "BACK_USER_EVENT", guests.ContainsValue))));
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, BaccaratLiveChatComposer.SmallTips);
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"message":"Long Bảo Cái đi","senderUserId":"lgbshow21","type":"MESSAGE"}}""");
        deadline = DateTimeOffset.UtcNow + LongBaoChatWait;
        await ReceiveChatByAsync(chat, deadline, "the player's line", frame => Told(frame, "BACK_MESSAGE", sender => sender == "lgbshow21"));
        await SendC5Async(page, """{"code":201,"roomId":"baccarat_77779","tableId":"77779","amount":10000}""");
        var tipped = BodyOf(await ReceiveChatByAsync(chat, deadline, "the player's tip", frame => Told(frame, "BACK_USER_EVENT", sender => sender == "lgbshow21")));
        Assert.Equal("10000-Fake", tipped["message"]!.GetValue<string>());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "lgb021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, or a bet; the room's rows and the ledger's tips are the player's alone.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {LongBao} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {LongBao} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.C5Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Jackpot's guests on the real game host and a real database (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.3, §4.6): with the virtual table and its
/// chat on, a page open and the crowd's names at the table, the page is shown the guests' chips on the gates beside our players', and the room is told
/// DEALER_TIPS from crowd names, each a gift of the page's — shown only. A player of the page says a line and tips 10 000 in real coins: the chat rows,
/// the tip rows and the ledger's tip transactions are that player's alone — not one of the guests' — and the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int TaiXiuJackpotNames = 20;

    /// <summary>How many of them stand at the table at the audience's peak: half (a place may not take more names than there are).</summary>
    private const int TaiXiuJackpotGuestsAtPeak = 10;

    /// <summary>How many of the guests' tips the test waits to hear.</summary>
    private const int TaiXiuJackpotGuestTipsHeard = 6;

    [Fact]
    public async Task Tai_Xiu_Jackpot_guests_bet_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [TaiXiuC5JackpotBotOptions.EnabledKey] = "true",
            [TaiXiuC5JackpotBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [TaiXiuC5JackpotBotOptions.TipEverySecondsKey] = "1",
            [TaiXiuC5JackpotBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = TaiXiuJackpotNames.ToString(CultureInfo.InvariantCulture),
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{TaiXiuJackpot}:Guests:Size"] = TaiXiuJackpotGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuJackpot}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= TaiXiuJackpotNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"txjguest{i:00}", $"txjguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"txjguestshow{i:00}";
        }

        // The roster read the crowd's names when the host started — before they were made: read them now, as it does, before the round opens
        // (a round's plan is drawn from the guests at its opening).
        var crowd = host.Services.GetRequiredService<TaiXiuC5JackpotCrowd>();
        var names = await new TaiXiuC5JackpotCrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct);
        crowd.Know(names);
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuJackpot, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuJackpot, session, TimeSpan.FromSeconds(20), Ct);
        await UntilLiveAsync(() => desk.TableOf(TaiXiuJackpot)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // A page: its game socket makes the guests' audience (told the table every second), its chat socket hears the room.
        var player = await host.SignUpAsync("txj021", "txjshow21");
        using var page = await ConnectC5Async(host, $"?gameId=sb_77782&token={await TicketOfAsync(host, player)}&tableId=77782");
        await ReceiveC5Async(page, code: 100);

        // The guests' chips are shown on the gates, money and players, though no bet of ours is on the table: display only.
        var shown = await ReceiveTaiXiuJackpotAsync(page, frame => frame["code"]!.GetValue<int>() == 101
            && frame["tableBetsPlayers"]!.AsObject().Sum(gate => gate.Value!.GetValue<long>()) > 0);
        Assert.True(shown["tableBets"]!.AsObject().Sum(gate => gate.Value!.GetValue<long>()) > 0);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({string.Join(',', guests.Keys)})"));

        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "sicbo_77782");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");

        // 🔴 The guests tip the dealer (TellTip): told the room as DEALER_TIPS, from a crowd name, a gift of the page's.
        var heard = new List<JsonObject>();
        while (heard.Count < TaiXiuJackpotGuestTipsHeard)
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
            Assert.True(TaiXiuC5JackpotWire.Gifts.Contains(amount), $"{amount} is no gift of the page's");
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"senderUserId":"txjshow21","message":"Xỉu đi ae","type":"MESSAGE"}}""");
        JsonObject echo;
        do
        {
            echo = (await ReceiveChatAsync(chat, "BACK_MESSAGE"))["body"]!.AsObject();
        }
        while (echo["senderFullName"]!.GetValue<string>() != "txjshow21");

        Assert.Equal("Xỉu đi ae", echo["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":201,"tableId":"77782","roomId":"sicbo_77782","amount":10000,"gameId":"sb_77782"}""");
        await ReceiveTaiXiuJackpotAsync(page, frame => frame["code"]!.GetValue<int>() == 108);
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "txj021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, a bet, or a ledger transaction — the page's line, its tip and its one tip transaction
        // are all there is, the same questions seeing them.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {TaiXiuJackpot} AND kind = 1"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {TaiXiuJackpot} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {TaiXiuJackpot} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(10_000, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.live_tip WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}

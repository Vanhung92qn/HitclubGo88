using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The gen-B Live games' tip to the dealer (15017 / 14017, docs/cong/go88/HOP-DONG-LIVE.md §2.4, §3) end to end on the real game host of a
/// gen-B portal and a real database, in JSON: the snapshot shows the tab's gifts (<c>tDC</c>); a gift clicked moves its price from the
/// tipper's main account to the house in the core's one transaction, to the TABLE's dealer whatever dealer the page names, and is told as
/// the room's tip line (<c>c</c> 999) to every page watching, the tipper's too, and in the history of a page that comes — nothing else
/// answers it, and the lobby's 317 says the gold left. A gift the tab never shows is refused silently, a balance below the gift and a
/// closed switch in words, too many tips too fast in words, nothing written for any of them.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task Tai_Xiu_Live_gen_B_takes_a_tip_to_the_tables_dealer_and_tells_it_to_the_room_and_the_lobby_its_gold()
    {
        // The drivers', the tables', the narrator's and the chat's loops on real time: this test moves no clock.
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        await host.StartBusAsync();
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();

        // The Dealer's round, its dealer the fake feed's ("Fake"): the table the narrator tells.
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => narrator.Open && narrator.LastTold is { View.Table.Dealer.SessionId: var told } && told == session ? narrator : null);

        var tipper = await host.SignUpAsync("gbtip01", "gbtipshow1");
        var other = await host.SignUpAsync("gbtip02", "gbtipshow2");
        using var card = await GenerationBCardAsync(host, tipper);
        await using var consumer = await host.StartLedgerConsumerAsync();
        var (page, table) = await JoinTaiXiuLiveGenBAsync(host, tipper);
        using var tipperPage = page;
        var (watching, _) = await JoinTaiXiuLiveGenBAsync(host, other);
        using var otherPage = watching;

        // The tab: on, its thirteen gifts (G T099/TXLiveController.ts:899); the table's dealer the one tipped.
        Assert.Equal(LiveGenerationBGifts.Desk().ToJsonString(), table["tDC"]!.ToJsonString());
        Assert.Equal("""{"iId":3,"v":5000,"iN":"Kem","dT":0}""", table["tDC"]!["iS"]![2]!.ToJsonString());
        Assert.Equal("Fake", table["dlN"]!.GetValue<string>());

        // A gift the tab never shows, or a request a right page cannot send (q 2, two gifts at once): nothing answered, nothing written. The
        // other player's, so the tipper's budget is whole for what follows.
        await SendTextAsync(watching, TaiXiuLiveGenBTip("""[{"eId":14,"q":1}]"""));
        await SendTextAsync(watching, TaiXiuLiveGenBTip("""[{"eId":3,"q":2}]"""));
        await SendTextAsync(watching, TaiXiuLiveGenBTip("""[{"eId":3,"q":1},{"eId":4,"q":1}]"""));
        var silent = await GenerationBLiveUntilAsync(watching, 15011, TaiXiuLiveGenBFrame("""{"cmd":15011}"""));
        Assert.DoesNotContain(silent, frame => frame["cmd"]!.GetValue<long>() is 1 or 15017);
        Assert.Equal(0L, await TipsOfAsync(host, other.PlayerId));

        // Gift 3, 5 000, the page naming another dealer and id (dN, dI): the table's dealer is tipped, the room told, the page answered nothing.
        await SendTextAsync(page, TaiXiuLiveGenBTip("""[{"eId":3,"q":1}]""", dealer: "NGUOI KHAC", dealerId: 77));
        foreach (var socket in new[] { page, watching })
        {
            var line = await UntilGenerationBLiveAsync(socket, 15008, frame => frame["c"]?.GetValue<long>() == LiveGenerationBWire.TipLine);
            Assert.True(line["tst"]!.GetValue<long>() > 0);
            line.Remove("tst");
            Assert.Equal("""{"cmd":15008,"fu":"gbtipshow1","mgs":"","c":999,"tU":"gbtipshow1","dlN":"Fake","dN":"Fake","iId":3}""", line.ToJsonString());
        }

        Assert.DoesNotContain(await GenerationBLiveUntilAsync(page, 15011, TaiXiuLiveGenBFrame("""{"cmd":15011}""")), frame => frame["cmd"]!.GetValue<long>() is 1 or 15017);
        Assert.Equal(
            "5000 Fake " + session,
            await host.Db.ScalarAsync<string>($"SELECT amount || ' ' || dealer_name || ' ' || dealer_session_id FROM game.live_tip WHERE player_id = {tipper.PlayerId}"));
        Assert.Equal(Grant - 5_000, await MainBalanceAsync(host, "gbtip01"));
        await GoldPushedAsync(card, Grant - 5_000);

        // A page that comes is told it in its history.
        await SendTextAsync(watching, TaiXiuLiveGenBFrame("""{"cmd":15000}"""));
        Assert.Contains(
            """{"fu":"gbtipshow1","mgs":"","c":999,"tU":"gbtipshow1","dlN":"Fake","dN":"Fake","iId":3}""",
            (await UntilGenerationBLiveAsync(watching, 15000))["cH"]!.AsArray().Select(line => line!.ToJsonString()));

        // The crown, 10 000 000, above what is left: refused in the page's own words, nothing written.
        await SendTextAsync(page, TaiXiuLiveGenBTip("""[{"eId":13,"q":1}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Refused, "Bạn không đủ tiền để tip");
        Assert.Equal(1L, await TipsOfAsync(host, tipper.PlayerId));

        // Five roses at once: the budget (3 at once, one more every 2 s; two spent above, at least one back) takes one to three and refuses the
        // rest too fast — none of those written.
        for (var i = 0; i < 5; i++)
        {
            await SendTextAsync(page, TaiXiuLiveGenBTip("""[{"eId":1,"q":1}]"""));
        }

        var burst = await GenerationBLiveUntilAsync(page, 15011, TaiXiuLiveGenBFrame("""{"cmd":15011}"""));
        var tooFast = burst.Count(frame => frame["cmd"]!.GetValue<long>() == 1);
        Assert.InRange(tooFast, 2, 4);
        Assert.All(burst.Where(frame => frame["cmd"]!.GetValue<long>() == 1), frame => AssertRefusedGenB(frame, LiveGenerationBWire.Refused, "Thao tác quá nhanh, vui lòng thử lại."));
        Assert.Equal(1L + 5 - tooFast, await TipsOfAsync(host, tipper.PlayerId));
        var left = Grant - 5_000 - (1_000 * (5 - tooFast));
        Assert.Equal(left, await MainBalanceAsync(host, "gbtip01"));
        await GoldPushedAsync(card, left);
    }

    [Fact]
    public async Task Xoc_Dia_Live_gen_B_takes_a_tip_to_the_tables_dealer_and_refuses_one_while_its_switch_is_closed()
    {
        await using var host = await GenerationBHostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(XocDiaLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<XocDiaLiveSevenGatesGame>>();

        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => narrator.Open && narrator.LastTold is { View.Table.Dealer.SessionId: var told } && told == session ? narrator : null);

        var tipper = await host.SignUpAsync("gbtip03", "gbtipshow3");
        var other = await host.SignUpAsync("gbtip04", "gbtipshow4");
        var (page, table) = await JoinXocDiaLiveGenBAsync(host, tipper);
        using var tipperPage = page;
        var (watching, _) = await JoinXocDiaLiveGenBAsync(host, other);
        using var otherPage = watching;
        Assert.Equal(LiveGenerationBGifts.Desk().ToJsonString(), table["tDC"]!.ToJsonString());

        // A rose, the page naming another dealer: the table's is tipped, the room told — the tipper's page too —, the page answered nothing.
        await SendTextAsync(page, XocDiaLiveGenBTip("""[{"eId":1,"q":1}]""", dealer: "NGUOI KHAC", dealerId: 77));
        foreach (var socket in new[] { page, watching })
        {
            var line = await UntilGenerationBLiveAsync(socket, 14008, frame => frame["c"]?.GetValue<long>() == LiveGenerationBWire.TipLine);
            line.Remove("tst");
            Assert.Equal("""{"cmd":14008,"fu":"gbtipshow3","mgs":"","c":999,"tU":"gbtipshow3","dlN":"Fake","dN":"Fake","iId":1}""", line.ToJsonString());
        }

        Assert.DoesNotContain(await GenerationBLiveUntilAsync(page, 14011, XocDiaLiveGenBFrame("""{"cmd":14011}""")), frame => frame["cmd"]!.GetValue<long>() is 1 or 14017);
        Assert.Equal("1000 Fake", await host.Db.ScalarAsync<string>($"SELECT amount || ' ' || dealer_name FROM game.live_tip WHERE player_id = {tipper.PlayerId}"));
        Assert.Equal(Grant - 1_000, await MainBalanceAsync(host, "gbtip03"));

        // A page that comes: its history's tip line with iB 0 — the only lines it shows —, the dealer in dN (T774/ChatXDLiveController.ts:206-222).
        await SendTextAsync(watching, XocDiaLiveGenBFrame("""{"cmd":14000}"""));
        Assert.Contains(
            """{"fu":"gbtipshow3","mgs":"","c":999,"tU":"gbtipshow3","dlN":"Fake","dN":"Fake","iId":1,"iB":0}""",
            (await UntilGenerationBLiveAsync(watching, 14000))["cH"]!.AsArray().Select(line => line!.ToJsonString()));

        // The owner closes the game: a tip is refused in the maintenance's words — code 3000, never 3006/3007, on which the page leaves —,
        // nothing written.
        Assert.NotNull(await switches.SetAsync(XocDiaLiveGenB, open: false, "the tests", "closed for the tests", Ct));
        await UntilLiveAsync(() => narrator.Open ? null : narrator);
        var before = await LedgerBalancesAsync(host, tipper.PlayerId);
        await SendTextAsync(page, XocDiaLiveGenBTip("""[{"eId":1,"q":1}]"""));
        AssertRefusedGenB(await UntilGenerationBLiveAsync(page, 1), LiveGenerationBWire.Refused, XocDiaLiveMaintenanceWords);
        Assert.Equal(1L, await TipsOfAsync(host, tipper.PlayerId));
        Assert.Equal(before, await LedgerBalancesAsync(host, tipper.PlayerId));
    }

    /// <summary>
    /// A tip nobody knows the fate of (CLAUDE.md §3.2 rule 10: the database lost around its COMMIT, say) is answered with NOTHING — never
    /// "refused", never sent again: here the desk took it and then could not tell, and the room's line and the ledger tell what it was.
    /// </summary>
    [Fact]
    public async Task A_gen_B_live_tip_nobody_knows_the_fate_of_is_answered_with_nothing()
    {
        await using var host = await GenerationBHostAsync(services: services => services
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ILiveBetDesk>(provider => new TipsOfUnknownFate(ActivatorUtilities.CreateInstance<LiveBetDesk>(provider))));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuLiveGenB, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var narrator = host.Services.GetRequiredService<LiveGenerationBNarrator<TaiXiuLiveBigSmallGame>>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuLiveGenB, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => narrator.Open && narrator.LastTold is { View.Table.Dealer.SessionId: var told } && told == session ? narrator : null);

        var tipper = await host.SignUpAsync("gbtip05", "gbtipshow5");
        var (page, _) = await JoinTaiXiuLiveGenBAsync(host, tipper);
        using var tipperPage = page;
        await SendTextAsync(page, TaiXiuLiveGenBTip("""[{"eId":2,"q":1}]"""));
        var answered = await GenerationBLiveUntilAsync(page, 15011, TaiXiuLiveGenBFrame("""{"cmd":15011}"""));
        Assert.DoesNotContain(answered, frame => frame["cmd"]!.GetValue<long>() is 1 or 15017);

        // Taken all the same: the room tells it, the ledger holds it once.
        if (!answered.Exists(frame => frame["cmd"]!.GetValue<long>() == 15008 && frame["c"]?.GetValue<long>() == LiveGenerationBWire.TipLine))
        {
            await UntilGenerationBLiveAsync(page, 15008, frame => frame["c"]?.GetValue<long>() == LiveGenerationBWire.TipLine);
        }

        Assert.Equal(1L, await TipsOfAsync(host, tipper.PlayerId));
        Assert.Equal(Grant - 2_000, await MainBalanceAsync(host, "gbtip05"));
    }

    private static string TaiXiuLiveGenBTip(string gifts, string dealer = "FAKE", long dealerId = -2) =>
        TaiXiuLiveGenBFrame($$"""{"cmd":15017,"eIds":{{gifts}},"sid":1,"aid":1,"dN":"{{dealer}}","dI":{{dealerId}}}""");

    private static string XocDiaLiveGenBTip(string gifts, string dealer = "FAKE", long dealerId = -2) =>
        XocDiaLiveGenBFrame($$"""{"cmd":14017,"eIds":{{gifts}},"sid":1,"aid":1,"dN":"{{dealer}}","dI":{{dealerId}}}""");

    private static Task<long> TipsOfAsync(GameHostOverDatabase host, long playerId) =>
        host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id = {playerId}");

    /// <summary>
    /// Sends <paramref name="probe"/> — a request answered with <paramref name="cmd"/> — and returns every frame the page got until that answer,
    /// that answer excluded: the zone's work loop serves a socket's requests in turn, so whatever answers the requests before the probe comes
    /// before it.
    /// </summary>
    private static async Task<List<JsonObject>> GenerationBLiveUntilAsync(WebSocket socket, long cmd, string probe)
    {
        await SendTextAsync(socket, probe);
        var seen = new List<JsonObject>();
        for (var frames = 0; frames < 200; frames++)
        {
            if (JsonNode.Parse(await ReceiveTextAsync(socket)) is JsonArray { Count: 2 } frame && frame[1] is JsonObject body)
            {
                if (body["cmd"]?.GetValue<long>() == cmd)
                {
                    return seen;
                }

                seen.Add(body);
            }
        }

        Assert.Fail($"No {cmd} in 200 frames.");
        return null!;
    }

    /// <summary>The core's desk, whose every tip is asked and then told as of no known fate: what a desk that lost the database at its COMMIT says.</summary>
    private sealed class TipsOfUnknownFate(ILiveBetDesk desk) : ILiveBetDesk
    {
        public LiveTableView? TableOf(short gameId) => desk.TableOf(gameId);

        public Task<LiveTableView> WaitForChangeAsync(short gameId, long sinceVersion, CancellationToken cancellationToken) =>
            desk.WaitForChangeAsync(gameId, sinceVersion, cancellationToken);

        public Task<LiveDeskAnswer> BetAsync(short gameId, long playerId, long loginId, IReadOnlyList<LiveBetLine> lines, CancellationToken cancellationToken) =>
            desk.BetAsync(gameId, playerId, loginId, lines, cancellationToken);

        public Task<LiveRequestFate> ReadRequestAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken) =>
            desk.ReadRequestAsync(gameId, playerId, roundId, requestId, cancellationToken);

        public Task<LivePlayerStanding> StandingAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
            desk.StandingAsync(roundId, playerId, cancellationToken);

        public Task<LivePlayerRounds> ReadPlayerRoundsAsync(short gameId, long playerId, int skip, int limit, bool inPlayToo, CancellationToken cancellationToken) =>
            desk.ReadPlayerRoundsAsync(gameId, playerId, skip, limit, inPlayToo, cancellationToken);

        public async Task<LiveTipAnswer> TipAsync(short gameId, Session session, long amount, CancellationToken cancellationToken)
        {
            await desk.TipAsync(gameId, session, amount, cancellationToken);
            return LiveTipAnswer.Unknown;
        }

        public Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, int count, CancellationToken cancellationToken) =>
            desk.ReadTopTippersAsync(gameId, count, cancellationToken);

        public Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken) =>
            desk.ReadRoundBetsAsync(gameId, sessionId, limit, cancellationToken);

        public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(short gameId, int count, CancellationToken cancellationToken) =>
            desk.ReadTopWinnersAsync(gameId, count, cancellationToken);
    }

    /// <summary>The lobby's next 317 that says <paramref name="gold"/>, the ones before it let by — within 50 frames.</summary>
    private static async Task GoldPushedAsync(WebSocket card, long gold)
    {
        var seen = new List<string>();
        for (var frames = 0; frames < 50; frames++)
        {
            var text = await ReceiveTextAsync(card);
            if (JsonNode.Parse(text) is JsonArray { Count: 2 } frame && frame[1] is JsonObject body && body["cmd"]?.GetValue<long>() == 317
                && body["As"]!["gold"]!.GetValue<long>() == gold)
            {
                return;
            }

            seen.Add(text[..Math.Min(160, text.Length)]);
        }

        Assert.Fail($"No 317 of gold {gold}: {string.Join(" | ", seen)}");
    }
}

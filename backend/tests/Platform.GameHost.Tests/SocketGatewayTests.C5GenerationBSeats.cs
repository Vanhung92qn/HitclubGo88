using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The eight C5 tables' seats on a generation-B host (steps C2–C4 of docs/cong/THIET-KE-C5-DOI-B.md), on the real database, the Dealer faked
/// by the core's feed: the lanes' own games, as the host registers them. Sunwin's wire is its own tests', unchanged (SocketGatewayTests.C5Live,
/// the lanes' end-to-end tests).
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// The eight tables as a generation-B page names them (MessageCardGameHandler.ts, Go88 T642:198-205, Hitclub T643:196-203), the Sunwin id
    /// of each (none where it is the same: Roulette's), and a gate each takes a bet on, as its Sunwin page sends it (the lanes' tests).
    /// </summary>
    private static readonly GenerationBC5Table[] GenerationBC5Tables =
    [
        new(320, "314", "lctp_dragontiger_314", "dt_314", "dragon", 10_000),
        new(321, "77786", "lctp_xocdia_77786", "xd_77786", "even", 10_000),
        new(322, "77783", "lctp_sicbo_77783", "sb_77783", "big", 10_000),
        new(323, "77784", "lctp_baucua_77784", "bc_77784", "chicken", 10_000),
        new(324, "77778", "lctp_baccarat_77778", "bacca_77778", "banker", 10_000),
        new(327, "77782", "lctp_sicbo_77782", "sb_77782", "big", 10_000),
        new(328, "77779", "lctp_baccarat_77779", "bacca_77779", "banker", 10_000),
        new(435, "77886", "lctp_roulette_77886", null, "black", 20_000),
    ];

    /// <summary>
    /// Step C2: a generation-B page's command names its table by the page's <c>lctp_*</c> id — the bundles put the URL's id in every
    /// command (C5XocDiaLiveBigWinBuild.ts:7268-7271) — and each of the eight seats takes it: 103, its gate's total, after the COMMIT, and on
    /// the real ledger the round's one transaction, the bet in the live escrow (AK 73). A command that names the Sunwin id of the same table
    /// names another game on this wire: dropped, before the bet that follows it — the 103 holds the second bet alone, the ledger one
    /// transaction.
    /// </summary>
    [Fact]
    public async Task A_generation_b_page_of_each_c5_table_bets_by_its_lctp_id_and_a_command_naming_the_sunwin_id_is_dropped()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                // The lanes' own games, their real rules; the tables' sweep, the driver and the heartbeat on real time.
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var switches = new GameSwitchStore(host.Db.App);
        var player = await host.SignUpAsync("c5genb10", "c5genbshow10");

        var sessions = new Dictionary<short, long>();
        var first = feed.NextSessionId();
        foreach (var (table, index) in GenerationBC5Tables.Select((table, index) => (table, index)))
        {
            Assert.NotNull(await switches.SetAsync(table.GameId, open: true, "the tests", "open for the tests", Ct));
            sessions[table.GameId] = first + index;
            await feed.OpenAsync(table.GameId, sessions[table.GameId], TimeSpan.FromMinutes(1), Ct);
        }

        foreach (var table in GenerationBC5Tables)
        {
            var round = (await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
                && open.SessionId == sessions[table.GameId] ? open : null)).Id;
            using var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={table.TableId}&gameId={table.PageGameId}");
            await ReceiveC5Async(page, code: 100);

            if (table.SunwinGameId is { } sunwin)
            {
                await SendC5Async(page, BetOf(table, sunwin, table.Amount * 2));
            }

            await SendC5Async(page, BetOf(table, table.PageGameId, table.Amount));
            Assert.Equal($$"""{"{{table.Gate}}":{{table.Amount}}}""", (await ReceiveC5Async(page, code: 103))["bets"]!.ToJsonString());
            Assert.Equal(
                $"{table.GameId}: 1 transaction, escrow {table.Amount}",
                await host.Db.ScalarAsync<string>(
                    $"""
                    SELECT '{table.GameId}: ' || count(DISTINCT t.id) || ' transaction, escrow '
                           || coalesce(sum(e.amount) FILTER (WHERE a.kind = {(short)AccountKind.LiveRoundEscrow}), 0)
                      FROM ledger.transaction AS t
                      JOIN ledger.entry AS e ON e.transaction_id = t.id
                      JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE t.reference_kind = {LedgerReferenceKind.LiveRound} AND t.reference_id = {round}
                    """));
        }

        Assert.Equal(Grant - GenerationBC5Tables.Sum(table => table.Amount), await MainBalanceAsync(host, "c5genb10"));
    }

    /// <summary>
    /// Step C3: a refusal on the generation-B wire carries the code its table's bundle shows (docs/cong/THIET-KE-C5-DOI-B.md §8.1,
    /// SimmsJsonC5Dialect.CodeOf) — never Sunwin's 1, which no generation-B page reads as a refusal. Three kinds, end to end through each of
    /// the eight seats: a bet with no round open (409 in every bundle), a bet under the least (405 where the bundle has its own code, else
    /// 408 and the seat's words), and a bet over the purse (406 or 413). Nothing is taken: the main balance is the grant, no round of ours has
    /// a transaction.
    /// </summary>
    [Fact]
    public async Task A_generation_b_page_of_each_c5_table_is_refused_in_its_bundles_own_codes_never_in_sunwins_1()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var switches = new GameSwitchStore(host.Db.App);
        var player = await host.SignUpAsync("c5genb11", "c5genbshow11");

        var pages = new Dictionary<short, WebSocket>();
        try
        {
            foreach (var table in GenerationBC5Tables)
            {
                Assert.NotNull(await switches.SetAsync(table.GameId, open: true, "the tests", "open for the tests", Ct));
                pages[table.GameId] = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={table.TableId}&gameId={table.PageGameId}");
            }

            // No round of any table yet: the desk has none open.
            foreach (var table in GenerationBC5Tables)
            {
                await SendC5Async(pages[table.GameId], BetOf(table, table.PageGameId, table.Amount));
                Assert.Equal((table.GameId, 409), (table.GameId, (await RefusalOfAsync(pages[table.GameId]))["code"]!.GetValue<int>()));
            }

            var first = feed.NextSessionId();
            foreach (var (table, index) in GenerationBC5Tables.Select((table, index) => (table, index)))
            {
                await feed.OpenAsync(table.GameId, first + index, TimeSpan.FromMinutes(1), Ct);
            }

            var rounds = new List<long>();
            foreach (var (table, index) in GenerationBC5Tables.Select((table, index) => (table, index)))
            {
                rounds.Add((await UntilLiveAsync(() => desk.TableOf(table.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
                    && open.SessionId == first + index ? open : null)).Id);
                var ownCodes = table.GameId is 322 or 327 or 435;
                var page = pages[table.GameId];

                await SendC5Async(page, BetOf(table, table.PageGameId, 1));
                var under = await RefusalOfAsync(page);
                Assert.Equal((table.GameId, ownCodes ? 405 : 408), (table.GameId, under["code"]!.GetValue<int>()));
                Assert.False(string.IsNullOrEmpty(under["message"]?.GetValue<string>()), $"{table.GameId}: no words with {under}");

                await SendC5Async(page, BetOf(table, table.PageGameId, 2 * Grant));
                Assert.Equal(
                    (table.GameId, ownCodes || table.GameId == 324 ? 406 : 413),
                    (table.GameId, (await RefusalOfAsync(page))["code"]!.GetValue<int>()));
            }

            Assert.Equal(Grant, await MainBalanceAsync(host, "c5genb11"));
            Assert.Equal(
                0L,
                await host.Db.ScalarAsync<long>(
                    $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveRound} AND reference_id IN ({string.Join(", ", rounds)})"));
        }
        finally
        {
            foreach (var page in pages.Values)
            {
                page.Dispose();
            }
        }
    }

    /// <summary>
    /// Step C3, Sicbo's voided round on the generation-B wire (the lead's choice B, 15/12): the page that bet in it is told the seat's words
    /// under 418 — Sicbo Big Win's default, which shows them — and never Sunwin's 406, which it reads as short of coins; then the empty 103
    /// that clears its table. The stake is back on the main balance, and from step C4 the page is told it in a 102.
    /// </summary>
    [Fact]
    public async Task A_generation_b_sicbo_page_is_told_a_voided_round_in_418_with_its_words_never_in_406()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var player = await host.SignUpAsync("c5genb12", "c5genbshow12");
        var sicbo = GenerationBC5Tables.Single(table => table.GameId == 322);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(sicbo.GameId, open: true, "the tests", "open for the tests", Ct));

        var session = feed.NextSessionId();
        await feed.OpenAsync(sicbo.GameId, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(sicbo.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open
            && open.SessionId == session ? open : null)).Id;
        using var page = await ConnectC5Async(host, $"?token={player.Tokens.Signature}&tableId={sicbo.TableId}&gameId={sicbo.PageGameId}");
        await ReceiveC5Async(page, code: 100);
        await SendC5Async(page, BetOf(sicbo, sicbo.PageGameId, sicbo.Amount));
        Assert.Equal($$"""{"{{sicbo.Gate}}":{{sicbo.Amount}}}""", (await ReceiveC5Async(page, code: 103))["bets"]!.ToJsonString());
        Assert.Equal(Grant - sicbo.Amount, await MainBalanceAsync(host, "c5genb12"));

        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(sicbo.GameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(round, "the tests", Ct));

        var notice = await RefusalOfAsync(page);
        Assert.Equal(
            $$"""{"code":418,"message":"Ván #{{session.ToString(CultureInfo.InvariantCulture)}} đã bị huỷ, tiền cược đã được hoàn"}""",
            notice.ToJsonString(Unescaped));
        Assert.Equal("""{"code":103,"bets":{}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant, await MainBalanceAsync(host, "c5genb12"));

        // Step C4: the refunded balance, read after the refund committed, right after the 103.
        Assert.Equal($"102 {Grant}", BalanceFrameOf(await ReceiveC5Async(page)));
    }

    /// <summary>
    /// The page's next refusal: the first frame of Sunwin's refusal code 1 or of a code from 400 up, what comes before it (the table's state,
    /// its balance) skipped. A refusal in the wrong code is returned as it is, to fail on, not skipped past.
    /// </summary>
    private static async Task<JsonObject> RefusalOfAsync(WebSocket page)
    {
        for (var seen = 0; seen < 20; seen++)
        {
            var frame = await ReceiveC5Async(page);
            if (frame["code"]!.GetValue<int>() is 1 or >= 400)
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No refusal in 20 frames.");
    }

    private static string BetOf(GenerationBC5Table table, string gameId, long amount) =>
        $$"""{"code":200,"tableId":"{{table.TableId}}","gameId":"{{gameId}}","bets":[{"type":"{{table.Gate}}","amount":{{amount}}}]}""";

    /// <summary>A C5 table as a generation-B page names it, its Sunwin id (null: the same), and a gate it takes a bet of <paramref name="Amount"/> on.</summary>
    private sealed record GenerationBC5Table(short GameId, string TableId, string PageGameId, string? SunwinGameId, string Gate, long Amount);
}

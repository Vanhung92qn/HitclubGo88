using System.Globalization;
using System.Text.Json;
using Games.Volta;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313's REST lists on a generation-B host (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §5 W3, W5–W7; step V3), as the page reads them, over the
/// money written by the live money's own store: the balance a string of the ledger's; the results strip's percents before its counts; the decided
/// matches and the player's bets paged by the page's <c>index</c> and <c>size</c>, with how many there are to page through — the player's own
/// rounds only, the one in play listed "Active", the refunded one not at all.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_volta_page_pages_its_own_bets_with_the_one_in_play_and_without_the_refunded_one_and_reads_its_balance_as_a_string()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
            });
        var player = await host.SignUpAsync("voltalists1", "voltalistsshow1");
        var other = await host.SignUpAsync("voltalists2", "voltalistsshow2");

        // Before the host runs, on the money's own store and its lease: eight matches of 313 — the player's six settled (Away won the even
        // ones, Home the odd), the player's seventh refunded (no result in time), the eighth the other player's alone (Home won) —, each with
        // its MD5 and its code on the display table, the starts 30 minutes back and on.
        var world = await LiveWorld.CreateAsync(host.Db, Ct, game: Volta);
        var store = new LiveBetStore(host.Db.App, host.Db.Ledger, new LiveRulesCatalog(), TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(Volta, "seed", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("No lease.");
        var matches = new VoltaMatchStore(host.Db.App);
        var dbNow = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp())"), TimeSpan.Zero);
        const long First = 9_000_000_000_313_900;
        var away = VoltaGates.IdOf(VoltaGate.Away);
        var rounds = new long[8];
        for (var i = 0; i < 8; i++)
        {
            var session = First + i;
            await matches.RecordMatchAsync(VoltaMatchSighting.Of(Volta, session, $"Home {i}", $"Away {i}", dbNow.AddMinutes(i - 30), dbNow.AddMinutes(i - 29),
                null, null, null, Md5Of(i), $"code_{i}", null)!, Ct);
            await world.DealerOpensAsync(session, TimeSpan.FromMinutes(1), Ct);
            var round = await store.OpenNextAsync(lease, LiveWorld.Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
            rounds[i] = round.Id;
            if (i < 7)
            {
                await SeedVoltaBetAsync(host, store, round.Id, player.PlayerId, away, 10_000);
            }

            if (i is 0 or 7)
            {
                await SeedVoltaBetAsync(host, store, round.Id, other.PlayerId, i == 0 ? away : VoltaGates.IdOf(VoltaGate.Home), 5_000);
            }

            await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await store.CloseDueAsync(lease, Ct));
            if (i == 6)
            {
                await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);
                Assert.True(await store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, LiveWorld.Timing, null, Ct));
                Assert.True(await store.RefundAsync(lease, round.Id, Ct));
                continue;
            }

            var homeWon = i % 2 == 1 || i == 7;
            Assert.Equal(LiveSettleResult.Settled, (await world.DealerResultAsync(session, homeWon ? $"Home {i}\tAway {i}\t1\t0" : $"Home {i}\tAway {i}\t0\t1", Ct)).Result);
            Assert.True(await store.SettleAsync(lease, round.Id, Ct));
        }

        Assert.True(await store.OfferLeaseAsync(lease, Ct));

        // The host's own round, on a match 20 s ahead: the player bets on it through the desk.
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();
        const long Playing = First + 50;
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '20 seconds')"), TimeSpan.Zero);
        await matches.RecordFrameAsync(Volta, "https://player.example", Ct);
        await matches.RecordMatchAsync(VoltaMatchSighting.Of(Volta, Playing, "Portugal", "England", start, null, null, null, null, Md5Of(50), null, null)!, Ct);
        await new LiveRoundStore(host.Db.App).OpenAsync(Volta, Playing, DateTimeOffset.UtcNow, start, null, false, "Portugal – England", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: Playing }, seconds: 30);
        var answer = await desk.BetAsync(Volta, player.PlayerId, await LoginOfAsync(host, player.PlayerId), [new LiveBetLine(away, 20_000)], Ct);
        Assert.Equal(LiveBetFate.Taken, answer.Placement.Answer?.Fate);
        var playing = answer.RoundId!.Value;

        // The list names a match as the board read it, on the board's own beat: once it has read this one (a loaded machine reads it after
        // the desk's round opened).
        var board = host.Server.Services.GetRequiredService<VoltaBoard>();
        await EventuallyAsync(() => board.ReadOf(Volta).Matches.Any(match => match.EventId == Playing), seconds: 30);

        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", player.Tokens.Signature);

        // The balance: the ledger's, a string whose thousands are dots.
        var coins = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.NotNull(coins);
        foreach (var path in new[] { "/volta/user/getUserByToken", $"/volta/user/getBalanceUser?token={player.Tokens.Signature}" })
        {
            using var user = JsonDocument.Parse(await http.GetStringAsync(path, Ct));
            Assert.Equal(JsonValueKind.String, user.RootElement.GetProperty("balance").ValueKind);
            Assert.Equal(VoltaClassicSimmsJsonBodies.Balance(coins.Value), user.RootElement.GetProperty("balance").GetString());
        }

        Assert.Contains('.', VoltaClassicSimmsJsonBodies.Balance(coins.Value));

        // The player's bets, 5 a page as the page asks them: seven — the one in play first, then the six settled —, the refunded one and the
        // other player's not among them.
        const string Bets = "/volta/volta/bet/groupReporting?check-total=true&index={0}&size=5&status=Active&status=Settled";
        using var firstBets = await GetTwiceAsync(http, string.Format(CultureInfo.InvariantCulture, Bets, 0));
        using var secondBets = await GetTwiceAsync(http, string.Format(CultureInfo.InvariantCulture, Bets, 1));
        Assert.Equal(7, firstBets.RootElement.GetProperty("0").GetInt32());
        Assert.Equal(7, secondBets.RootElement.GetProperty("0").GetInt32());
        var listed = firstBets.RootElement.GetProperty("1").EnumerateArray().Concat(secondBets.RootElement.GetProperty("1").EnumerateArray()).ToList();
        Assert.Equal(5, firstBets.RootElement.GetProperty("1").GetArrayLength());
        Assert.Equal(2, secondBets.RootElement.GetProperty("1").GetArrayLength());
        Assert.Equal(
            new[] { playing, rounds[5], rounds[4], rounds[3], rounds[2], rounds[1], rounds[0] }.Select(id => id.ToString(CultureInfo.InvariantCulture)),
            listed.Select(row => row[0].GetString()));

        var inPlay = listed[0];
        Assert.Equal(("Active", "Volta League", "Portugal vs England", "Away", 20_000L, JsonValueKind.Null),
            (inPlay[12].GetString(), inPlay[3].GetString(), inPlay[4].GetString(), inPlay[5].GetString(), inPlay[9].GetInt64(), inPlay[13].ValueKind));
        Assert.Equal(await FirstBetAtAsync(host, playing, player.PlayerId), inPlay[1].GetString());
        Assert.EndsWith("Z", inPlay[1].GetString(), StringComparison.Ordinal);
        for (var i = 0; i < 6; i++)
        {
            var row = listed[6 - i];
            var returned = await host.Db.ScalarAsync<long>(
                $"SELECT returned FROM game.live_bet_player WHERE round_id = {rounds[i].ToString(CultureInfo.InvariantCulture)} AND player_id = {player.PlayerId.ToString(CultureInfo.InvariantCulture)}");
            Assert.Equal(i % 2 == 0 ? 19_800 : 0, returned);
            Assert.Equal(("Settled", "Volta League", $"Home {i} vs Away {i}", "Away", 10_000L, returned, i % 2 == 0 ? "0:1" : "1:0"),
                (row[12].GetString(), row[3].GetString(), row[4].GetString(), row[5].GetString(), row[9].GetInt64(), row[13].GetInt64(), row[14].GetString()));
            Assert.Equal(await FirstBetAtAsync(host, rounds[i], player.PlayerId), row[1].GetString());
        }

        // The results strip: the seven decided, oldest first; the percents Home and Away won, then the counts.
        using var statistics = await EventuallyTwiceAsync(http, "/volta/volta/statistics", body => body.RootElement[0].GetArrayLength() == 7);
        Assert.Equal(["A", "H", "A", "H", "A", "H", "H"], statistics.RootElement[0].EnumerateArray().Select(letter => letter.GetString()));
        Assert.Equal((57, 43, 4, 3), (statistics.RootElement[1].GetInt32(), statistics.RootElement[2].GetInt32(), statistics.RootElement[3].GetInt32(),
            statistics.RootElement[4].GetInt32()));

        // The decided matches, 4 a page: seven, newest first, each with its league, its start, its MD5 and its code.
        const string History = "/volta/volta/history?check-total=true&fromDate=2026-12-15&index={0}&matchType=1&size=4&timezoneOffset=-420";
        using var firstMatches = await GetTwiceAsync(http, string.Format(CultureInfo.InvariantCulture, History, 0));
        using var secondMatches = await GetTwiceAsync(http, string.Format(CultureInfo.InvariantCulture, History, 1));
        Assert.Equal((7, 7), (firstMatches.RootElement.GetProperty("0").GetInt32(), secondMatches.RootElement.GetProperty("0").GetInt32()));
        Assert.Equal((4, 3), (firstMatches.RootElement.GetProperty("1").GetArrayLength(), secondMatches.RootElement.GetProperty("1").GetArrayLength()));
        var decided = firstMatches.RootElement.GetProperty("1").EnumerateArray().Concat(secondMatches.RootElement.GetProperty("1").EnumerateArray()).ToList();
        int[] newestFirst = [7, 5, 4, 3, 2, 1, 0];
        for (var at = 0; at < newestFirst.Length; at++)
        {
            var i = newestFirst[at];
            var row = decided[at];
            Assert.Equal((VoltaClassicFrames.Iso(dbNow.AddMinutes(i - 30)), "Volta League", $"Home {i}", $"Away {i}", i % 2 == 1 || i == 7 ? $"Home {i}" : $"Away {i}"),
                (row[0].GetString(), row[1].GetString(), row[2].GetString(), row[3].GetString(), row[11].GetString()));
            Assert.Equal((Md5Of(i), $"code_{i}"), (row[13].GetProperty("h").GetString(), row[13].GetProperty("r").GetString()));
        }
    }

    /// <summary>A match's MD5 as the tests write it (32 hex digits, its number last).</summary>
    private static string Md5Of(int match) => "6ad3c6baccc2cd9c4bdf6206cd7c" + match.ToString("x4", CultureInfo.InvariantCulture);

    /// <summary>A bet taken on our round <paramref name="roundId"/> through the money's store, as the desk would post it.</summary>
    private static async Task SeedVoltaBetAsync(GameHostOverDatabase host, LiveBetStore store, long roundId, long playerId, short gate, long amount)
    {
        var request = new LiveBetRequest(Guid.NewGuid(), await LoginOfAsync(host, playerId), playerId, [new LiveBetLine(gate, amount)]);
        var outcome = await store.PostBetBatchAsync(LiveWorld.Batch(roundId, request), Ct);
        Assert.All(outcome.Answers.Values, taken => Assert.Equal(LiveBetFate.Taken, taken.Fate));
    }

    private static Task<long> LoginOfAsync(GameHostOverDatabase host, long playerId) =>
        host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>When the player's first bet of the round was taken, as the page is told it.</summary>
    private static async Task<string> FirstBetAtAsync(GameHostOverDatabase host, long roundId, long playerId) =>
        VoltaClassicFrames.Iso(new DateTimeOffset(await host.Db.ScalarAsync<DateTime>(
            $"SELECT first_bet_at FROM game.live_bet_player WHERE round_id = {roundId.ToString(CultureInfo.InvariantCulture)} AND player_id = {playerId.ToString(CultureInfo.InvariantCulture)}"),
            TimeSpan.Zero));

    /// <summary>A body the page parses twice, parsed twice.</summary>
    private static async Task<JsonDocument> GetTwiceAsync(HttpClient http, string path)
    {
        using var once = JsonDocument.Parse(await http.GetStringAsync(path, Ct));
        return JsonDocument.Parse(once.RootElement.GetString()!);
    }

    private static async Task<JsonDocument> EventuallyTwiceAsync(HttpClient http, string path, Func<JsonDocument, bool> ready)
    {
        JsonDocument? body = null;
        await EventuallyAsync(async () =>
        {
            body?.Dispose();
            body = await GetTwiceAsync(http, path);
            return ready(body);
        });
        return body!;
    }
}

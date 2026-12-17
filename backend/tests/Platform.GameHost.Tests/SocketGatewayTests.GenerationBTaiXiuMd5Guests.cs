using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's virtual table on the real game host and a real database (Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13): with it
/// on and the crowd's names at the table, its guests' chips are told with a player's real bet wherever the sides' totals are — the window's 2007,
/// a new zone's 2000, the lobby's 1015 and 2011, the close's <c>tUB</c>/<c>tUS</c> — and listed under their names in the session's detail (2009),
/// whose sums the client adds up itself (TKP5:152-183): they are the totals the round showed. Its guests chat in the room. 🔴 Display only: no
/// guest has a bet, a ledger account or an entry; the ledger moved for the real bet alone.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int Md5GuestNames = 20;

    /// <summary>How many of them stand at the table: half (a place may not take more names than there are).</summary>
    private const int Md5GuestsAtPeak = 10;

    /// <summary>The round's betting time here: every chip of the table is down by nine tenths of it, waited for on the real clock.</summary>
    private const int Md5GuestsBettingSeconds = 10;

    [Fact]
    public async Task Tai_xiu_md5s_guests_show_in_every_total_and_in_the_sessions_detail_and_chat_and_write_no_bet_nor_ledger_entry()
    {
        var settings = new Dictionary<string, string>
        {
            [TaiXiuMd5BotOptions.EnabledKey] = "true",
            [TaiXiuMd5BotOptions.ChatEnabledKey] = "true",
            [TaiXiuMd5Options.BettingSecondsKey] = Md5GuestsBettingSeconds.ToString(CultureInfo.InvariantCulture),
            [CrowdUses.ReserveKey] = Md5GuestNames.ToString(CultureInfo.InvariantCulture),
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:Size"] = Md5GuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };
        await using var host = await Md5HostAsync(settings);
        var round = await OpenMd5RoundAsync(host);
        var view = host.Services.GetRequiredKeyedService<TaiXiuRoundView>(TaiXiuMd5Game.GameId);
        var table = host.Services.GetRequiredKeyedService<TaiXiuMd5VirtualTable>(TaiXiuMd5Game.GameId);
        var player = await host.SignUpAsync("md5guest00", "md5guestshow00");
        var watcher = await host.SignUpAsync("md5guest99", "md5guestshow99");
        using var mini = await GenerationBMiniAsync(host, player);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(mini, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");

        // The real bet first, well inside the betting time: the ledger's count from before it.
        var lastBefore = await host.Db.ScalarAsync<long>("SELECT coalesce(max(id), 0) FROM ledger.transaction");
        await SendTextAsync(mini, Md5Bet(round.Sid, 30_000, eid: 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":30000}]}]""", await ReceiveTextAsync(mini));

        // The crowd's names, made now: the roster read none when the host started — a read that found none says nothing, and the round is drawn
        // once they are known.
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= Md5GuestNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"md5crowd{i:00}", $"md5crowdshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"md5crowdshow{i:00}";
        }

        var crowd = host.Services.GetRequiredKeyedService<TaiXiuMd5Crowd>(TaiXiuMd5Game.GameId);
        crowd.Know(await new TaiXiuMd5CrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct));
        Assert.NotEmpty(crowd.GuestsAt(round.OpensAt));
        var plan = Assert.IsType<TaiXiuMd5DrawnRound>(table.DrawnOf(round.Sid, round.OpensAt, round.ClosesAt)).Plan;
        Assert.NotEmpty(plan.Bets);
        Assert.All(plan.Bets, bet => Assert.Contains(bet.PlayerId, guests.Keys));
        var all = plan.All;
        var (tai, taiPlayers, xiu, xiuPlayers) = (30_000 + all.TaiStake, 1 + all.TaiPlayers, all.XiuStake, all.XiuPlayers);

        // Every chip is down by nine tenths of the betting time, on the clock that stamped the opening: the next 2007 tells them all with the
        // real bet, and the lobby's 1015 the same money.
        await UntilAsync(() => Task.FromResult(view.Since(round.OpensAt) >= TimeSpan.FromSeconds(Md5GuestsBettingSeconds * TaiXiuMd5VirtualPlan.LastShare) ? "" : null),
            TimeSpan.FromSeconds(Md5GuestsBettingSeconds + 5));
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        var totals = $$"""[5,{"cmd":2007,"bs":[{"eid":1,"v":{{tai}},"bc":{{taiPlayers}}},{"eid":2,"v":{{xiu}},"bc":{{xiuPlayers}}}]}]""";
        Assert.Equal(totals, await UntilTextAsync(mini, frame => frame.StartsWith("""[5,{"cmd":2007,""", StringComparison.Ordinal)));
        // The lobby was told its icon's money as it stood when it followed (0), then this.
        var lobbyTotals = $$$"""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":{{{tai}}}},{"eid":2,"v":{{{xiu}}}}]}}]""";
        Assert.Equal(lobbyTotals, await UntilTextAsync(lobby, frame => frame == lobbyTotals));

        // A zone that comes now: its 2000 shows the same; a lobby that follows now, its 2011.
        using (var late = await GenerationBMiniAsync(host, watcher))
        {
            await SendTextAsync(late, Md5Text(2000));
            var snapshot = JsonNode.Parse(await UntilTextAsync(late, frame => frame.StartsWith("""[5,{"cmd":2000,""", StringComparison.Ordinal)))![1]!.AsObject();
            Assert.Equal(
                (tai, taiPlayers, xiu, xiuPlayers),
                (snapshot["bs"]![0]!["v"]!.GetValue<long>(), snapshot["bs"]![0]!["bc"]!.GetValue<int>(),
                    snapshot["bs"]![1]!["v"]!.GetValue<long>(), snapshot["bs"]![1]!["bc"]!.GetValue<int>()));
        }

        // A zone with no window open: MD5's window, once open, tells the zone its own frames instead of the icon's (TXN5:217-240).
        using (var follower = await GenerationBMiniAsync(host, watcher))
        {
            await SendTextAsync(follower, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
            var icon = JsonNode.Parse(await UntilTextAsync(follower, frame => frame.StartsWith("""[5,{"cmd":2011,""", StringComparison.Ordinal)))![1]!.AsObject();
            Assert.Equal($$"""[{"eid":1,"v":{{tai}}},{"eid":2,"v":{{xiu}}}]""", icon["bs"]!.ToJsonString());
        }

        // The close: each side's players with the guests (2006's tUB/tUS) — or, seen late, the result snapshot's bc.
        var playing = PlayOutAsync(host, round);
        var close = JsonNode.Parse(await UntilTextAsync(mini, frame => frame.StartsWith("""[5,{"cmd":2006,""", StringComparison.Ordinal)
            || frame.StartsWith("""[5,{"cmd":2000,""", StringComparison.Ordinal) && JsonNode.Parse(frame)![1]!["gS"]!.GetValue<long>() == 3))![1]!.AsObject();
        var played = await playing;
        if (close["cmd"]!.GetValue<long>() == 2006)
        {
            Assert.Equal((taiPlayers, xiuPlayers), (close["tUB"]!.GetValue<int>(), close["tUS"]!.GetValue<int>()));
        }
        else
        {
            Assert.Equal(
                (taiPlayers, xiuPlayers),
                (close["bs"]![0]!["bc"]!.GetValue<int>(), close["bs"]![1]!["bc"]!.GetValue<int>()));
        }

        // 2009: every chip under its guest's name beside the real bet, in the order they went down; the client's sums are the round's totals.
        await SendTextAsync(mini, Md5Text(2009, $$""" "sid":"{{round.Sid}}","aid":"1" """));
        var detail = JsonNode.Parse(await UntilTextAsync(mini, frame => frame.StartsWith("""[5,{"cmd":2009,""", StringComparison.Ordinal)))![1]!.AsObject();
        Assert.True(detail["ended"]!.GetValue<bool>());
        var lines = detail["bs"]!.AsArray()
            .SelectMany(entry => entry!["bs"]!.AsArray().Select(line => (Name: entry["dn"]!.GetValue<string>(), Eid: line!["eid"]!.GetValue<int>(),
                Amount: line["b"]!.GetValue<long>(), At: line["crt"]!.GetValue<long>())))
            .ToList();
        Assert.Equal(plan.Bets.Count + 1, lines.Count);
        Assert.Equal(tai, lines.Where(line => line.Eid == 1).Sum(line => line.Amount));
        Assert.Equal(xiu, lines.Where(line => line.Eid == 2).Sum(line => line.Amount));
        Assert.Equal(taiPlayers, lines.Where(line => line.Eid == 1).Select(line => line.Name).Distinct().Count());
        Assert.Equal(xiuPlayers, lines.Where(line => line.Eid == 2).Select(line => line.Name).Distinct().Count());
        Assert.Contains(("md5guestshow00", 1, 30_000L), lines.Select(line => (line.Name, line.Eid, line.Amount)));
        Assert.All(lines.Where(line => line.Name != "md5guestshow00"), line => Assert.Contains(line.Name, guests.Values));
        // A guest's chip went down within the betting, after the session's start as the popup prints it (TKP5:145-146).
        var start = detail["st"]!.GetValue<long>();
        Assert.All(
            lines.Where(line => line.Name != "md5guestshow00"),
            line => Assert.InRange(line.At, start, start + (long)(Md5GuestsBettingSeconds * 1000 * TaiXiuMd5VirtualPlan.LastShare)));

        // The guests chat in the room: lines under their names, words only (the 2 minutes the round was played out made the banter due).
        var said = await UntilAsync(
            async () => await host.Db.ScalarAsync<long>(
                $"SELECT count(*) FROM game.chat_message WHERE game_id = {TaiXiuMd5Game.GameId} AND player_id IN ({string.Join(',', guests.Keys)})") is > 0 and var count
                ? (object)count
                : null,
            TimeSpan.FromSeconds(15));
        TestContext.Current.TestOutputHelper?.WriteLine($"the guests said {said} lines");

        // 🔴 Display only: no guest bet, account or entry; the ledger moved for the real bet alone — its transactions are the round's, their
        // players' entries the player's, and the house's capital moved by what that bet alone makes it.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id}"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE player_id IN ({ids})"));
        // A player's accounts (an escrow's owner is its round, a number a guest's id may be too).
        Assert.Equal(0, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id IN ({ids}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})"));
        // The checks below saw the round's money: its bet and its settlement.
        Assert.Equal(
            "tx:md5-bet,tx:md5-settle",
            await host.Db.ScalarAsync<string>(
                $"SELECT string_agg(split_part(idempotency_key, ':', 1) || ':' || split_part(idempotency_key, ':', 2), ',' ORDER BY id) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.GameRound} AND reference_id = {round.Id}"));
        // Since before the bet: the round's transactions, and the house's capital topped up from the coin issuance (a house matter, no player's).
        Assert.Equal(0, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM ledger.transaction
             WHERE id > {lastBefore}
               AND NOT (reference_kind = {(short)LedgerReferenceKind.GameRound} AND reference_id = {round.Id})
               AND idempotency_key NOT LIKE 'house-topup:%'
            """));
        Assert.Equal(
            player.PlayerId.ToString(CultureInfo.InvariantCulture),
            await host.Db.ScalarAsync<string>(
                $"""
                SELECT string_agg(DISTINCT a.owner_id::text, ',')
                  FROM ledger.entry AS e
                  JOIN ledger.account AS a ON a.id = e.account_id
                   AND a.kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})
                 WHERE e.transaction_id > {lastBefore}
                """));
        var payout = (await new Platform.Ledger.Tests.TaiXiu.TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct)).Single().Payout!.Value;
        Assert.Equal(played.Dice!.Value.Total > 10 ? 59_400 : 0, payout);
        Assert.Equal(30_000 - payout, await CapitalMovedByAsync(host, round.Id));
    }

    /// <summary>The next text frame <paramref name="wanted"/> takes, the others passed over (the chat's 2008, a 2007 before): patient for 60 s.</summary>
    private static async Task<string> UntilTextAsync(WebSocket socket, Func<string, bool> wanted)
    {
        var passed = new List<string>();
        for (var i = 0; i < 64; i++)
        {
            var frame = (await ReceiveTextAtAsync(socket, System.Diagnostics.Stopwatch.StartNew(), TimeSpan.FromSeconds(60))).Frame;
            if (wanted(frame))
            {
                return frame;
            }

            passed.Add(frame);
        }

        Assert.Fail($"Not in 64 frames: {string.Join(" ", passed)}");
        return null!;
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Identity;
using Platform.Protocol.BauCua.FourReels;

namespace Platform.GameHost.Tests;

public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// 2012's virtual table end to end (the owner, 2026-12-26; docs/cong/go88/HOP-DONG-BAU-CUA.md §4): switched on by its master key with
    /// crowd names of its own, its guests are in the room beside the player, bet through the 1401s, are paid in the 1407, talk — and a page
    /// that comes back reads what was said (<c>cH</c>) —, while the database holds the player's one bet and nothing of a guest.
    /// </summary>
    [Fact]
    public async Task The_2012_rooms_guests_are_listed_bet_are_paid_and_talk_and_the_database_holds_only_the_players_own()
    {
        const int Names = 60;
        await using var host = await FourReelsHostAsync(new Dictionary<string, string>
        {
            [BauCuaFourReelsOptions.BotsSection + ":Enabled"] = "true",
            [BauCuaFourReelsOptions.BotsSection + ":ChatEnabled"] = "true",
            [BauCuaFourReelsOptions.BotsSection + ":ChatPerHour"] = "3600",
            [CrowdUses.ReserveKey] = Names.ToString(CultureInfo.InvariantCulture),
            [$"Crowd:Uses:{BauCuaFourReelsOptions.GameId}:Seats:Size"] = "40",
        });
        // The names before the host starts: it reads its roster as its first round comes.
        var identity = new PostgresIdentityService(
            host.Db.App, host.Db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(CultureInfo.InvariantCulture) }).Build()),
            new PostgresClusterBus(host.Db.App, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared), TimeProvider.System, NullLogger<PostgresIdentityService>.Instance);
        var guests = new HashSet<string>();
        for (var i = 1; i <= Names; i++)
        {
            guests.Add((await identity.ProvisionCrowdIdentityAsync($"bcguest{i:00}", $"bcguestshow{i:00}", Ct)).Value.ToString(CultureInfo.InvariantCulture));
        }

        // The host's clock beside the database's: what the guests say waits on it.
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var clock = Task.Run(async () =>
        {
            while (!ended.IsCancellationRequested)
            {
                await Task.Delay(50, CancellationToken.None);
                host.Clock.Advance(TimeSpan.FromMilliseconds(50));
            }
        }, Ct);
        try
        {
            var player = await host.SignUpAsync("bcfour12", "bcfourshow12");
            var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
            var (room, _) = await JoinFourReelsRoomAsync(host, player);
            await using var held = room;
            await NextFourReelsRoundAsync(host, room);
            await room.SendAsync(FourReelsBet(eid: 1, amount: 10_000));

            // Up to four rounds, until guests bet, were paid and talked: every frame the client would read.
            HashSet<string> bet = [], paid = [];
            List<(string Uid, string Words)> said = [];
            var mine = false;
            for (var finished = 0; finished < 2 || (finished < 4 && (bet.Count == 0 || paid.Count == 0 || said.Count < 3));)
            {
                if (await room.ReceiveAsync() is not [_, JsonObject body, ..])
                {
                    continue;
                }

                switch (body["cmd"]!.GetValue<long>())
                {
                    case BauCuaFourReelsWire.OthersBet:
                        foreach (var bettor in body["ps"]!.AsArray().Where(bettor => (string)bettor!["uid"]! != me))
                        {
                            bet.Add((string)bettor!["uid"]!);
                            Assert.All(bettor["b"]!.AsArray(), gate => Assert.True((long)gate!["v"]! > 0));
                            Assert.All(bettor["b"]!.AsArray(), gate => Assert.True((long)body["ets"]!.AsArray().Single(total => (long)total!["eid"]! == (long)gate!["eid"]!)!["v"]! >= (long)gate!["v"]!));
                        }

                        Assert.True((long)body["tTU"]! > 1, body.ToJsonString());
                        break;
                    case BauCuaFourReelsWire.FinishGame:
                        finished++;
                        mine |= body["ps"]!.AsArray().Any(row => (string)row!["uid"]! == me);
                        paid.UnionWith(body["ps"]!.AsArray().Select(row => (string)row!["uid"]!).Where(uid => uid != me));
                        break;
                    case 102:
                        said.Add(((string)body["uid"]!, (string)body["mgs"]!));
                        break;
                }
            }

            Assert.True(mine, "the player's own payment");
            Assert.NotEmpty(bet);
            Assert.NotEmpty(paid);
            Assert.True(said.Count >= 3, $"{said.Count} lines");
            Assert.All(bet.Concat(paid).Concat(said.Select(line => line.Uid)), uid => Assert.Contains(uid, guests));

            // The page comes back: guests with their gold, counted, and the lines it had read before, in order, on their own times.
            var (back, shown) = await JoinFourReelsRoomAsync(host, await host.SignUpAsync("bcfour13", "bcfourshow13"));
            await using (back)
            {
                var people = shown["ps"]!.AsArray();
                Assert.Contains(people, row => guests.Contains((string)row!["uid"]!) && (long)row!["m"]! > 0);
                Assert.Equal(people.Count, shown["tTU"]!.GetValue<long>());
                var kept = shown["cH"]!.AsArray();
                Assert.InRange(kept.Count, 3, BauCuaFourReelsNarrator.LinesShown);
                var before = said.TakeLast(3).ToList();
                var at = kept.Select((line, i) => (line, i)).Single(entry => ((string)entry.line!["uid"]!, (string)entry.line!["mgs"]!) == before[0]).i;
                Assert.Equal(before, kept.Skip(at).Take(3).Select(line => ((string)line!["uid"]!, (string)line!["mgs"]!)));
                Assert.Equal(kept.Select(line => (long)line!["tst"]!).Order(), kept.Select(line => (long)line!["tst"]!));
            }

            // Nothing of a guest in the database: the player's one bet, no ledger entry of a name's.
            var players = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
            Assert.Equal(1L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_bet"));
            Assert.Equal(10_000L, await host.Db.ScalarAsync<long>("SELECT coalesce(sum(stake), 0)::bigint FROM game.baucua_round_player"));
            Assert.Equal(0L, await host.Db.ScalarAsync<long>(
                $"""
                SELECT count(*)
                  FROM ledger.entry AS e
                  JOIN ledger.account AS a ON a.id = e.account_id
                  JOIN ledger."transaction" AS t ON t.id = e.transaction_id
                 WHERE a.kind IN ({players}) AND a.owner_id IN ({string.Join(',', guests)}) AND t.kind <> {(short)TransactionKind.CoinIssue}
                """));
        }
        finally
        {
            await ended.CancelAsync();
            await clock;
        }
    }
}

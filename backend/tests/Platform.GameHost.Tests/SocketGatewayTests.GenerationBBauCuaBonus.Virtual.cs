using System.Globalization;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Bonus's virtual table end to end on the generation-B minigame socket (the owner's ticket of 2026-12-27; docs/cong/go88/
/// HOP-DONG-BAU-CUA-BONUS.md §4.1): switched on with crowd names of its own, its guests sit at the table beside the player and are
/// counted (23020), bet through the 23007s, are paid in the 23006 by the round's OWN cells — what each got back is checked against the
/// chips the frames showed it put down —, and they talk (23008), a page that comes back reading what was said (<c>cH</c>). 🔴 Display
/// only: the database holds the player's one bet and nothing of a guest — no bet, no position, no ledger entry.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int BonusGuestNames = 60;

    [Fact]
    public async Task The_bonus_tables_guests_sit_bet_are_paid_by_its_cells_and_talk_while_the_database_holds_only_the_players_own()
    {
        await using var host = await BonusHostAsync(new Dictionary<string, string>
        {
            [BauCuaBonusOptions.BotsSection + ":Enabled"] = "true",
            [BauCuaBonusOptions.BotsSection + ":ChatEnabled"] = "true",
            [BauCuaBonusOptions.BotsSection + ":ChatPerHour"] = "3600",
            [CrowdUses.ReserveKey] = BonusGuestNames.ToString(CultureInfo.InvariantCulture),
            // Two thirds of the names seated for their whole stint: as many at the table from the first round to the last.
            [$"{CrowdUses.UsesKey}:{BauCuaBonusOptions.GameId}:Seats:Size"] = "40",
            [$"{CrowdUses.UsesKey}:{BauCuaBonusOptions.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        });

        // The names before the host starts: its narrator reads the crowd's roster as its first round comes.
        var names = new Dictionary<string, string>();
        for (var i = 1; i <= BonusGuestNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"bcbcrowd{i:00}", $"bcbcrowdshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            names[provisioned.Value.ToString(CultureInfo.InvariantCulture)] = $"bcbcrowdshow{i:00}";
        }

        // The host's clock beside the database's: the round's phases and the guests' chips wait on it.
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var clock = Task.Run(
            async () =>
            {
                while (!ended.IsCancellationRequested)
                {
                    await Task.Delay(50, CancellationToken.None);
                    host.Clock.Advance(TimeSpan.FromMilliseconds(50));
                }
            },
            Ct);
        try
        {
            var player = await host.SignUpAsync("bcbonus21", "bcbonusshow21");
            var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
            using var mini = await GenerationBMiniAsync(host, player);
            await SendTextAsync(mini, BonusText(BauCuaBonusWire.Subscribe));
            await BonusFrameAsync(mini, BauCuaBonusWire.Subscribe, []);
            var sid = await BonusBettingAsync(mini, []);
            await SendTextAsync(mini, BonusText(BauCuaBonusWire.Bet, $""" "eid":0,"b":10000,"aid":1,"sid":{sid} """));

            // Up to five rounds, until the guests have been seen seated, betting, paid and talking: every frame the client reads.
            HashSet<string> seated = [], bet = [], paid = [];
            List<(string Uid, string Words)> said = [];
            var chips = new Dictionary<string, long[]>();
            var mine = false;
            var checkedWinners = 0;
            // Whether every chip of the round now narrated was seen here: only then is what a guest got back worked out from them.
            var whole = false;
            for (var finished = 0;
                finished < 2 || (finished < 5 && (seated.Count == 0 || bet.Count == 0 || paid.Count == 0 || checkedWinners == 0 || said.Count < 2));)
            {
                var body = JsonNode.Parse(await ReceiveTextAsync(mini))!.AsArray()[1]!.AsObject();
                switch (body["cmd"]!.GetValue<long>())
                {
                    case BauCuaBonusWire.Subscribe:
                        // A table in place of what was told: the round's earlier chips are not all in hand.
                        whole = false;
                        break;
                    case BauCuaBonusWire.Start:
                        chips.Clear();
                        whole = true;
                        break;
                    case BauCuaBonusWire.Seats:
                        seated.UnionWith(body["tPs"]!.AsArray().Select(seat => (string)seat!["uid"]!).Where(uid => uid != me));
                        Assert.Equal(body["tPs"]!.AsArray().Count, body["tTU"]!.GetValue<int>());
                        break;
                    case BauCuaBonusWire.UpdateBetting:
                        var totals = body["bs"]!.AsArray().ToDictionary(gate => (int)gate!["eid"]!, gate => (long)gate!["v"]!);
                        foreach (var seat in body["ps"]!.AsArray().Where(seat => (string)seat!["uid"]! != me))
                        {
                            var uid = (string)seat!["uid"]!;
                            bet.Add(uid);
                            if (!chips.TryGetValue(uid, out var own))
                            {
                                own = new long[Gates.Count];
                                chips[uid] = own;
                            }

                            foreach (var gate in seat["b"]!.AsArray())
                            {
                                var eid = (int)gate!["eid"]!;
                                var amount = (long)gate["v"]!;
                                Assert.True(amount > 0, body.ToJsonString());
                                Assert.True(totals[eid] >= amount, body.ToJsonString());
                                Assert.True(BauCuaBonusWire.TryGateOf(eid, out var on));
                                own[on] += amount;
                            }
                        }

                        Assert.True(body["tTU"]!.GetValue<long>() > 1, body.ToJsonString());
                        break;
                    case BauCuaBonusWire.End:
                        finished++;
                        mine |= body["ps"]!.AsArray().Any(row => (string)row!["uid"]! == me);
                        var dice = BonusDiceOf(body["rs"]!["d"]!.AsArray());
                        var cells = BonusCellsOf(body["rs"]!["bse"]!.AsArray());
                        foreach (var row in body["ps"]!.AsArray().Where(row => (string)row!["uid"]! != me))
                        {
                            var uid = (string)row!["uid"]!;
                            paid.Add(uid);
                            var got = (long)row["wm"]!;
                            Assert.True((long)row["m"]! > 0, body.ToJsonString());
                            if (!whole)
                            {
                                continue;
                            }

                            // What the round's dice and ITS cells pay the chips this guest was shown putting down, the stake included.
                            var own = chips.GetValueOrDefault(uid) ?? new long[Gates.Count];
                            var returned = Enumerable.Range(0, Gates.Count).Sum(gate => own[gate] * Paytable.ReturnMultiple((Animal)gate, dice, cells));
                            Assert.Equal(returned, got);
                            checkedWinners += got > 0 ? 1 : 0;
                        }

                        whole = false;
                        break;
                    case BauCuaBonusWire.Chat:
                        said.Add(((string)body["uid"]!, (string)body["mgs"]!));
                        break;
                    default:
                        break;
                }
            }

            Assert.True(mine, "the player's own payment");
            Assert.NotEmpty(seated);
            Assert.NotEmpty(bet);
            Assert.NotEmpty(paid);
            Assert.True(checkedWinners > 0, "no guest was paid by the round's cells");
            Assert.True(said.Count >= 2, $"{said.Count} lines");
            Assert.All(seated.Concat(bet).Concat(paid).Concat(said.Select(line => line.Uid)), uid => Assert.Contains(uid, names.Keys));

            // A page that comes back: the guests seated with the money the table shows them, counted, and the lines said before it came.
            using var again = await GenerationBMiniAsync(host, await host.SignUpAsync("bcbonus22", "bcbonusshow22"));
            await SendTextAsync(again, BonusText(BauCuaBonusWire.Subscribe));
            var table = await BonusFrameAsync(again, BauCuaBonusWire.Subscribe, []);
            var people = table["tPs"]!.AsArray();
            Assert.Contains(people, seat => names.ContainsKey((string)seat!["uid"]!) && (long)seat!["m"]! > 0);
            Assert.Equal(people.Count, table["tTU"]!.GetValue<int>());
            var kept = table["cH"]!.AsArray();
            Assert.InRange(kept.Count, 1, BauCuaBonusNarrator.ChatShown);
            Assert.All(kept, line => Assert.Equal(names[(string)line!["uid"]!], (string)line!["fu"]!));
            Assert.Contains(kept, line => ((string)line!["uid"]!, (string)line!["mgs"]!) == said[^1]);

            // Nothing of a guest in the database: the player's one bet and position, no ledger entry of a name's.
            var crowd = string.Join(',', names.Keys);
            var accounts = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
            Assert.Equal(1L, await host.Db.ScalarAsync<long>(
                $"""
                SELECT count(*) FROM game.baucua_bet AS b
                  JOIN game.baucua_round AS r ON r.id = b.round_id
                 WHERE r.game_id = {BauCuaBonusOptions.GameId}
                """));
            Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baucua_round_player WHERE player_id IN ({crowd})"));
            Assert.Equal(0L, await host.Db.ScalarAsync<long>(
                $"""
                SELECT count(*)
                  FROM ledger.entry AS e
                  JOIN ledger.account AS a ON a.id = e.account_id
                  JOIN ledger."transaction" AS t ON t.id = e.transaction_id
                 WHERE a.kind IN ({accounts}) AND a.owner_id IN ({crowd}) AND t.kind <> {(short)TransactionKind.CoinIssue}
                """));
        }
        finally
        {
            await ended.CancelAsync();
            await clock;
        }
    }

    /// <summary>The three dice of a 23006, from the eids the frame carries to the family's gates.</summary>
    private static Dice BonusDiceOf(JsonArray dice)
    {
        int[] gates = [.. dice.Select(eid =>
        {
            Assert.True(BauCuaBonusWire.TryGateOf((int)eid!, out var gate));
            return gate;
        })];
        return new Dice((Animal)gates[0], (Animal)gates[1], (Animal)gates[2]);
    }

    /// <summary>The cells of a 23006 or a 23026, as the rules read them.</summary>
    private static IReadOnlyList<BonusCell> BonusCellsOf(JsonArray cells) =>
        [.. cells.Select(cell =>
        {
            Assert.True(BauCuaBonusWire.TryGateOf((int)cell!["eid"]!, out var gate));
            return new BonusCell((Animal)gate, (int)cell["mc"]!, (int)cell["pm"]!);
        })];
}

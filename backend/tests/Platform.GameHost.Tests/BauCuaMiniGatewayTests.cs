using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Mini;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Mini;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.BauCua.Mini;
using Platform.Protocol.Cc30;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Mini end to end — the real game host on the one cc30 socket path, a real database, the socket spoken as the
/// bundle speaks it (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §3–§4): the join, a bet on a cell, the five phases in order,
/// the dice kept back until <c>sr</c>, the player's own frame at <c>f</c> and the ledger after it; the "x2"; and a socket
/// that leaves and comes back to its own cells.
/// </summary>
public sealed class BauCuaMiniGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const string Service = BauCuaMiniWire.ServiceId;

    /// <summary>A round of ~9 s: the approved phases, shortened — betting kept long enough for a slow host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(5),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(1),
        finish: TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A whole round as the client plays it: joined, one cell bet, the five phases told in order and each carrying its own
    /// clock, the dice out only from <c>sr</c>, and the finish telling what the cell gave back — which the ledger agrees with,
    /// whether the round won or lost.
    /// </summary>
    [Fact]
    public async Task A_player_joins_bets_on_a_cell_and_is_paid_as_the_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini01", "bcminione");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);

        var join = await JoinAsync(client, player.Tokens.Signature);
        var table = join[Service]!.AsObject();
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000", table["rob"]!.GetValue<string>());
        Assert.Equal(0L, join["jackpot"]![BauCuaMiniWire.SecondJackpotKey]!.GetValue<long>());
        // A player who holds nothing in the round gets no frame of its own (§4.1).
        Assert.Null(join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]);

        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);
        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        var gn = RoundNumber(betting);
        Assert.True(betting["nt"]!.GetValue<long>() > betting["st"]!.GetValue<long>(), "A phase carries its own clock.");
        Assert.Null(betting["dr"]);

        // One cell, the client's own numbering: Tôm (3) with 10,000 added.
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["delay"] = 0,
            ["gn"] = gn,
            ["commandId"] = "b-1",
            ["bettingDetails"] = new JsonArray { new JsonObject { ["type"] = BauCuaMiniGates.Shrimp, ["betAmount"] = 10_000 } },
        });

        var taken = await client.NextAsync(m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private", Ct);
        var mine = taken.Data[Service]!["data"]!.AsObject();
        Assert.Equal("b-1", mine["commandId"]!.GetValue<string>());
        Assert.Equal("1:0,2:0,3:10000,4:0,5:0,6:0", mine["bds"]!.GetValue<string>());
        Assert.Equal(mine["bds"]!.GetValue<string>(), mine["le"]!["bds"]!.GetValue<string>());

        // The lock comes before any result, and carries no dice.
        var locked = await NextPhaseAsync(client, BauCuaMiniWire.PhaseEndBetting);
        Assert.Null(locked["dr"]);
        Assert.Equal(gn, locked["gn"]!.GetValue<string>());

        var result = await NextPhaseAsync(client, BauCuaMiniWire.PhaseShowResult);
        var dice = result["dr"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray();
        Assert.Equal(3, dice.Length);
        Assert.All(dice, cell => Assert.True(BauCuaMiniGates.IsCell(cell), $"A die shows a cell 1..6, not {cell}."));

        // The finish: the table's frame, and this player's own — the cells it held and what they gave back.
        var finish = await NextPhaseAsync(client, BauCuaMiniWire.PhaseFinish);
        Assert.Equal(dice, finish["dr"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray());
        var paid = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private"
                && m.Data[Service]!["data"]!["cs"]!.GetValue<string>() == BauCuaMiniWire.PhaseFinish,
            Ct);
        var row = paid.Data[Service]!["data"]!.AsObject();
        Assert.Equal("1:0,2:0,3:10000,4:0,5:0,6:0", row["brs"]!.GetValue<string>());
        // What the round returned never travels with the bets (§4.4).
        Assert.Null(row["bds"]);

        var multiple = Paytable.ReturnMultiple((Animal)BauCuaMiniGates.GateOf(BauCuaMiniGates.Shrimp), DiceOf(dice));
        Assert.Equal(10_000 * multiple, row["wam"]!.GetValue<long>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 10_000 + (10_000 * multiple), Assert.Single(balances).Gold);
    }

    /// <summary>
    /// "Cược X2" doubles what the player holds on every cell, and a socket that joins again — what the bundle does after a
    /// panic, 5998 having no <c>glt</c> — is given its own cells back.
    /// </summary>
    [Fact]
    public async Task The_x2_doubles_every_cell_and_a_second_join_gives_the_cells_back()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini02", "bcminitwo");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);

        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        var gn = RoundNumber(betting);
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["delay"] = 0,
            ["gn"] = gn,
            ["commandId"] = "b-1",
            ["bettingDetails"] = new JsonArray
            {
                new JsonObject { ["type"] = BauCuaMiniGates.Gourd, ["betAmount"] = 1_000 },
                new JsonObject { ["type"] = BauCuaMiniGates.Deer, ["betAmount"] = 2_000 },
            },
        });
        await client.NextAsync(m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private", Ct);

        await client.RequestAsync(BauCuaMiniWire.BetX2, new JsonObject
        {
            ["serviceId"] = Service, ["token"] = player.Tokens.Signature, ["gn"] = gn, ["commandId"] = "x2-1",
        });
        var doubled = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private"
                && m.Data[Service]!["data"]!["commandId"]?.GetValue<string>() == "x2-1",
            Ct);
        Assert.Equal("1:2000,2:0,3:0,4:0,5:0,6:4000", doubled.Data[Service]!["data"]!["bds"]!.GetValue<string>());

        // Joining again, as the bundle does after a panic: the player's own frame comes with the answer.
        var again = await JoinAsync(client, player.Tokens.Signature);
        var row = again[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal("1:2000,2:0,3:0,4:0,5:0,6:4000", row["bds"]!.GetValue<string>());
        Assert.Equal(gn, again[Service]!["gn"]!.GetValue<string>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 6_000, Assert.Single(balances).Gold);
    }

    /// <summary>A bet of a cell the game does not have is refused with one code, and nothing of it reaches the ledger.</summary>
    [Fact]
    public async Task A_bet_on_no_cell_is_refused_with_one_code()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini03", "bcminithree");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);

        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["gn"] = RoundNumber(betting),
            ["commandId"] = "b-bad",
            ["bettingDetails"] = new JsonArray { new JsonObject { ["type"] = 7, ["betAmount"] = 1_000 } },
        });

        var refused = await client.NextAsync(m => m.Event == BauCuaMiniWire.Error, Ct);
        var codes = refused.Payload.AsArray();
        // gameState reads the last of the array and Director the first: one element, so they read the same (§4.5).
        Assert.Equal(BauCuaMiniWire.BetFailed, Assert.Single(codes)!["code"]!.GetValue<string>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant, Assert.Single(balances).Gold);
    }

    /// <summary>
    /// The four REST calls the bundle makes, over the host's own pipeline after a real round that popped the jackpot
    /// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §7): history/getLastResult, history/getUserHistory,
    /// action/5998/getTopWinnersInfo and jackpothistory/rng. Every expected value is read from the database or from the
    /// frames, never from the code that answers. The two auth rules go with them: the three authenticated calls answer 401
    /// without a body to a token of nobody, and the jackpot history answers 200 with no Authorization at all.
    /// </summary>
    [Fact]
    public async Task The_four_REST_calls_answer_what_the_bundle_reads()
    {
        await using var host = await HostAsync(jackpot: true);
        var player = await host.SignUpAsync("bcmini04", "bcminifour");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);

        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        var name = RoundNumber(betting);
        var gn = long.Parse(name[1..], CultureInfo.InvariantCulture);
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["delay"] = 0,
            ["gn"] = name,
            ["commandId"] = "b-1",
            ["bettingDetails"] = new JsonArray { new JsonObject { ["type"] = BauCuaMiniGates.Shrimp, ["betAmount"] = 10_000 } },
        });
        await client.NextAsync(m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private", Ct);

        // The operator asks while the round still takes bets; its close decides it (V910: gate 0, whoever bet).
        var asked = await new BauCuaJackpotAsker(host.Db.App, [BauCuaMiniOptions.GameId], [BauCuaMiniOptions.GameId])
            .AskAsync(BauCuaMiniOptions.GameId, BauCuaMiniGame.JackpotGate, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        var finish = await NextPhaseAsync(client, BauCuaMiniWire.PhaseFinish);
        Assert.Equal(name, finish["gn"]!.GetValue<string>());
        var cells = finish["dr"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray();
        var multiple = Paytable.ReturnMultiple((Animal)BauCuaMiniGates.GateOf(BauCuaMiniGates.Shrimp), DiceOf(cells));
        await SettledAsync(host, gn);

        var lucky = await host.Db.ScalarAsync<int>($"SELECT jp_ticket FROM game.baucua_round WHERE game_id = {BauCuaMiniOptions.GameId} AND gn = {gn}");
        var won = await host.Db.ScalarAsync<long>(
            $"""
            SELECT coalesce(sum(s.won), 0)::bigint
              FROM game.jackpot_share AS s
              JOIN game.jackpot_pop AS p ON p.id = s.pop_id
              JOIN game.baucua_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
             WHERE p.game_id = {BauCuaMiniOptions.GameId} AND r.gn = {gn} AND s.player_id = {player.PlayerId}
            """);
        Assert.True(won > 0, "The round's pop paid this player a share.");

        using var http = host.Server.CreateClient();

        // 1. The result popup: the three animals as CELLS wrapped in objects, and the round's lucky number.
        var results = await GetAsync(http, player.Tokens.Signature, $"/cc30/history/getLastResult?gameId={BauCuaMiniWire.LobbyGameId}&size=10");
        var round = Assert.Single(
            results["data"]!["resultList"]!.AsArray(),
            item => item!["gameNum"]!.GetValue<string>() == name)!;
        Assert.Equal(cells, round["symbolList"]!.AsArray().Select(symbol => symbol!["type"]!.GetValue<int>()).ToArray());
        Assert.Equal(lucky, round["jpTn"]!.GetValue<int>());
        Assert.True(round["timeMilli"]!.GetValue<long>() > 0);

        // 2. The player's own history: one round a page, the gate by NAME, and the ticket block of the pop it shared.
        var history = await GetAsync(http, player.Tokens.Signature, $"/cc30/history/getUserHistory?gameId={BauCuaMiniWire.LobbyGameId}&size=1&curPage=1");
        var mine = Assert.Single(history["data"]!["resultList"]!.AsArray())!;
        Assert.Equal(name, mine["gameNum"]!.GetValue<string>());
        Assert.Equal(1, history["data"]!["curPage"]!.GetValue<int>());
        var item = Assert.Single(mine["items"]!.AsArray())!;
        Assert.Equal(("TOM", 10_000L, 10_000L * (multiple - 1)), (item["code"]!.GetValue<string>(), item["value"]!.GetValue<long>(), item["gain"]!.GetValue<long>()));
        Assert.Equal(10_000L * (multiple - 1), mine["gain"]!.GetValue<long>());
        Assert.Equal(
            cells.Select(cell => BauCuaMiniGates.NameOfGate(BauCuaMiniGates.GateOf(cell))).ToArray(),
            mine["result"]!.AsArray().Select(name => name!.GetValue<string>()).ToArray());
        // 10,000 bought ten tickets, the block ending at the lucky number (§6).
        Assert.Equal($"{lucky - 9}|{lucky}|{lucky}", mine["jpTns"]!.GetValue<string>());

        // 3. The top winners of the business day: the crowd is not in it, and a player that lost is not either.
        var top = await GetAsync(http, player.Tokens.Signature, "/cc30/action/5998/getTopWinnersInfo?size=10");
        var winners = top["data"]!["winners"]!.AsArray();
        if (multiple > 1)
        {
            var first = Assert.Single(winners, winner => winner!["displayName"]!.GetValue<string>() == "bcminifour")!;
            Assert.Equal(10_000L * (multiple - 1), first["winAmount"]!.GetValue<long>());
            Assert.True(first["rank"]!.GetValue<int>() >= 1);
        }
        else
        {
            Assert.DoesNotContain(winners, winner => winner!["displayName"]!.GetValue<string>() == "bcminifour");
        }

        // 4. The jackpot history: {total, data} at the ROOT, and no Authorization anywhere.
        using var plain = await http.GetAsync(new Uri($"/cc30/jackpothistory/rng?serviceId={BauCuaMiniWire.LobbyGameId}&from=0&size=6&type=DAILOC-DAICAT", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        var page = JsonNode.Parse(await plain.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(1L, page["total"]!.GetValue<long>());
        var pop = Assert.Single(page["data"]!.AsArray())!;
        Assert.Equal(("bcminifour", 10_000L, won, BauCuaMiniWire.PopType), (
            pop["dn"]!.GetValue<string>(), pop["betAmt"]!.GetValue<long>(), pop["jpAmt"]!.GetValue<long>(), pop["jpType"]!.GetValue<string>()));
        Assert.True(pop["time"]!.GetValue<long>() > 0);

        // A page asking for no tier of this game is answered empty, not with the pop of another name.
        using var other = await http.GetAsync(new Uri($"/cc30/jackpothistory/rng?serviceId={BauCuaMiniWire.LobbyGameId}&type=DAICAT", UriKind.Relative), Ct);
        Assert.Equal("""{"total":0,"data":[]}""", await other.Content.ReadAsStringAsync(Ct));

        // A token of nobody: 401 with no body, on each of the three authenticated calls.
        foreach (var path in new[]
                 {
                     $"/cc30/history/getLastResult?gameId={BauCuaMiniWire.LobbyGameId}",
                     $"/cc30/history/getUserHistory?gameId={BauCuaMiniWire.LobbyGameId}",
                     "/cc30/action/5998/getTopWinnersInfo",
                 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
            request.Headers.TryAddWithoutValidation("Authorization", "sig_nobody");
            using var refused = await http.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal(string.Empty, await refused.Content.ReadAsStringAsync(Ct));
        }
    }

    /// <summary>
    /// The top on a host that reads the bot settings from the database, as the portals' do (the owner, 2026-12-29: the board stood empty):
    /// the business day's racers of the crowd by 4012's row — the shared virtual top, worked out here from the same names and settings — with
    /// the day's real winner among them at its real net, ranked together and cut to the ten the bundle asks for; its top switched off, the
    /// real winners alone.
    /// </summary>
    [Fact]
    public async Task The_top_is_the_days_racers_of_the_crowd_with_the_real_winners_among_them_and_the_real_ones_alone_with_the_top_off()
    {
        await using var host = await HostAsync(settingsFromDatabase: true);
        var player = await host.SignUpAsync("bcmini11", "bcminitop1");
        var loser = await host.SignUpAsync("bcmini12", "bcminitop2");
        await LayTopAsync(host.Db, topOn: true, player.PlayerId, loser.PlayerId);
        using var http = host.Server.CreateClient();

        // The racers' amounts go up as the day goes by: a call between two readings that agree is answered at one of them.
        IReadOnlyList<CrowdTopWinner> racers;
        IReadOnlyList<(int Rank, string Name, long Net)> shown;
        do
        {
            racers = await RacersAsync(host.Db);
            shown = await TopAsync();
        }
        while (!racers.SequenceEqual(await RacersAsync(host.Db)));

        Assert.Equal(CrowdTop.Most, racers.Count);
        Assert.Equal(
            [(1, "bcminitop1", 1_000_000_000L), .. racers.Take(9).Select((racer, place) => (place + 2, racer.DisplayName, racer.Won))],
            shown);
        Assert.All(shown.Skip(1), row => Assert.StartsWith("minitop", row.Name, StringComparison.Ordinal));

        // The top off, in a version in force at once: the host reads the settings again within its period.
        await LayTopVersionAsync(host.Db, topOn: false);
        await host.Services.GetRequiredService<BotSettingsCache>().ReadAsync(Ct);
        Assert.Equal([(1, "bcminitop1", 1_000_000_000L)], await TopAsync());

        async Task<IReadOnlyList<(int Rank, string Name, long Net)>> TopAsync()
        {
            var reply = await GetAsync(http, player.Tokens.Signature, "/cc30/action/5998/getTopWinnersInfo?size=10");
            return [.. reply["data"]!["winners"]!.AsArray().Select(row => (row!["rank"]!.GetValue<int>(), row["displayName"]!.GetValue<string>(), row["winAmount"]!.GetValue<long>()))];
        }
    }

    /// <summary>4012's virtual top of the business day by now, worked out from the database as a host reads it.</summary>
    private static async Task<IReadOnlyList<CrowdTopWinner>> RacersAsync(TestDatabase db)
    {
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var names = await new CrowdNameStore(db.App).ReadAsync(Ct);
        Assert.Equal(CrowdSize, names.Count);
        var settings = new BotSettingsHistory((await new BotSettingsStore(db.App).ReadAsync(0, TimeSpan.FromDays(3650), Ct)).Versions);
        var now = TimeProvider.System.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        return CrowdTop.Over(
            BauCuaMiniOptions.GameId, day, day, now,
            each => CrowdTop.DayOf(BauCuaMiniOptions.GameId, CrowdTopBoard.Wins, each, names, settings, calendar), settings, calendar);
    }

    private const int CrowdSize = 400;

    /// <summary>
    /// The crowd's names (kind 3: a player row and nothing else), made a month ago; the settings with 4012's top; and a round of today, settled,
    /// that <paramref name="winner"/> won a billion of and <paramref name="loser"/> lost — laid as it ended, the triggers off.
    /// </summary>
    private static async Task LayTopAsync(TestDatabase db, bool topOn, long winner, long loser)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        await OwnerAsync(db, "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_at) VALUES "
            + string.Join(", ", Enumerable.Range(0, CrowdSize).Select(place =>
            {
                var id = 700_001 + place;
                var code = string.Concat(Enumerable.Range(0, 8).Select(digit => Alphabet[(int)(id / (long)Math.Pow(Alphabet.Length, digit) % Alphabet.Length)]));
                return $"({id}, 3, 'minicrowd{place}', 'minitop{place}', repeat('h', 20), '{code}', '{id}', now() - interval '30 days')";
            })));
        await LayTopVersionAsync(db, topOn);
        await OwnerAsync(db, $"""
            SET LOCAL session_replication_role = replica;
            WITH laid AS (
                INSERT INTO game.baucua_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               closed_at, settled_at, die1, die2, die3, jp_ticket)
                SELECT {BauCuaMiniOptions.GameId}, 1, 3, 1000, t, t + interval '3 s', t + interval '23 s', t + interval '24 s', t + interval '26 s',
                       t + interval '32 s', t + interval '23 s', t + interval '26 s', 0, 1, 2, 123456
                  FROM (SELECT now() - interval '33 s' AS t) AS v
             RETURNING id)
            INSERT INTO game.baucua_round_player (round_id, player_id, stake, returned)
            SELECT laid.id, bet.player_id, 1000, bet.returned
              FROM laid, (VALUES ({winner}, 1000001000::bigint), ({loser}, 0::bigint)) AS bet(player_id, returned)
            """);
    }

    /// <summary>A version of the bot settings in force since ten days back: 4012 with twenty racers, its top on or off, no other game taking a name.</summary>
    private static Task LayTopVersionAsync(TestDatabase db, bool topOn) => OwnerAsync(db, $"""
        WITH newest AS (SELECT max(version) AS v FROM game.bot_settings_version),
             made AS (INSERT INTO game.bot_settings_version (version, base_version, effective_at, reserve, created_by, note)
                      SELECT v + 1, v, now() - interval '10 days', 2000, NULL, 'the tests: a virtual top' FROM newest RETURNING version)
        INSERT INTO game.bot_game_settings (version, game_id, visible, seats_size, seats_stay, guests_size, guests_stay, day_permille, racers,
                                            per_desk_most, bet_percent, audience_peak, chat_on, chat_per_hour, icon_permille, talk_unwatched,
                                            history_lines, tip_every_seconds, tips_per_minute, top_on, leader_least, leader_most)
        SELECT made.version, g.game_id, g.visible, 0, g.seats_stay, 0, g.guests_stay, g.day_permille,
               CASE WHEN g.game_id = {BauCuaMiniOptions.GameId} THEN 20 ELSE 0 END, g.per_desk_most, g.bet_percent, g.audience_peak, g.chat_on,
               g.chat_per_hour, g.icon_permille, g.talk_unwatched, g.history_lines, g.tip_every_seconds, g.tips_per_minute,
               CASE WHEN g.game_id = {BauCuaMiniOptions.GameId} THEN {(topOn ? "true" : "false")} ELSE g.top_on END, g.leader_least, g.leader_most
          FROM made, newest, game.bot_game_settings AS g
         WHERE g.version = newest.v
        """);

    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A GET as the bundle sends it: the socket signature raw in Authorization; the body of a 200, parsed.</summary>
    private static async Task<JsonNode> GetAsync(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>Waits for round <paramref name="gn"/> to be settled: the history shows settled rounds alone.</summary>
    private static async Task SettledAsync(BauCuaMiniTestHost host, long gn)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var status = await host.Db.ScalarAsync<short>($"SELECT status FROM game.baucua_round WHERE game_id = {BauCuaMiniOptions.GameId} AND gn = {gn}");
            if (status == (short)BauCuaRoundStatus.Settled)
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new InvalidOperationException($"Round #{gn} never settled.");
    }

    /// <summary>The dice as the family reads them, from the cells the wire sent.</summary>
    private static Dice DiceOf(int[] cells) => new(
        (Animal)BauCuaMiniGates.GateOf(cells[0]),
        (Animal)BauCuaMiniGates.GateOf(cells[1]),
        (Animal)BauCuaMiniGates.GateOf(cells[2]));

    /// <summary>
    /// The round's number as the frame carries it, checked to be the text the client needs: it puts <c>gn</c> straight into
    /// <c>InfoMyResultMatch.matchId</c> (BGL:21-24) and the statistics popup calls <c>matchId.replace("#", "")</c> on it
    /// (SPC:107), so a bare number throws inside the reveal and the clock never stops. A bet echoes this same text back
    /// (GS:819, GS:876).
    /// </summary>
    private static string RoundNumber(JsonObject frame)
    {
        var gn = frame["gn"]!.GetValue<string>();
        Assert.StartsWith("#", gn, StringComparison.Ordinal);
        Assert.True(long.TryParse(gn[1..], CultureInfo.InvariantCulture, out var number) && number > 0, $"\"{gn}\" names a round.");
        return gn;
    }

    /// <summary>The next table frame of <paramref name="phase"/> on the presence channel.</summary>
    private static async Task<JsonObject> NextPhaseAsync(Cc30Client client, string phase)
    {
        var message = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "presence"
                && m.Data[Service]!["data"]!["cs"]!.GetValue<string>() == phase,
            Ct);
        return message.Data[Service]!["data"]!.AsObject();
    }

    /// <summary>The join, asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync(Cc30Wire.JoinGame, new JsonObject
            {
                ["serviceId"] = Service, ["token"] = token, ["delay"] = 0, ["commandId"] = commandId,
            });
            var answer = await client.NextAsync(m => m.Event is BauCuaMiniWire.JoinGameResult or BauCuaMiniWire.Error, Ct);
            if (answer.Event == BauCuaMiniWire.JoinGameResult)
            {
                Assert.Equal(commandId, answer.Data["commandId"]!.GetValue<string>());
                return answer.Data;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException("The game never opened a round.");
    }

    /// <param name="jackpot">The game's jackpot switched on as the portals switch it (deploy/compose.portal.yml), sign-up closed with it.</param>
    /// <param name="settingsFromDatabase">The bot settings read from the database, as the portals read them.</param>
    private async Task<BauCuaMiniTestHost> HostAsync(bool jackpot = false, bool settingsFromDatabase = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BauCuaMiniOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        return new BauCuaMiniTestHost(db, jackpot, settingsFromDatabase);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Bầu Cua Mini on the short schedule.</summary>
    private sealed class BauCuaMiniTestHost : GameHostFactory
    {
        private readonly bool _jackpot;
        private readonly bool _settingsFromDatabase;

        public BauCuaMiniTestHost(TestDatabase db, bool jackpot, bool settingsFromDatabase)
        {
            Db = db;
            _jackpot = jackpot;
            _settingsFromDatabase = settingsFromDatabase;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-bcmini", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&sv=v5&env=portal&games=all&ssid={Uri.EscapeDataString(token)}&EIO=3&transport=websocket&t=x";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            // The generation-B portal: 4012 is one of the games only those portals serve (WireDialects.GamesOf).
            builder.UseSetting("Platform:Portal", "hitclub");
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_jackpot)
            {
                // As the portals write it: the switch on, and public sign-up closed with it (JackpotSwitch).
                builder.UseSetting(JackpotSwitch.EnabledKey(BauCuaMiniOptions.GameId), "true");
                builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            }

            if (_settingsFromDatabase)
            {
                builder.UseSetting(BotSettingsCache.SourceKey, BotSettingsCache.DatabaseSource);
            }

            builder.ConfigureServices(services =>
                services.AddKeyedSingleton(BauCuaMiniOptions.GameId, BauCuaMiniOptions.Production with { Schedule = Short }));
            // The fixture's databases are stamped with Sunwin's name: the guard reads this one's as the portal it runs for.
            builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub")));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}

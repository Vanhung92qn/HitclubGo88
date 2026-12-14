using System.Globalization;
using System.Text;
using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Tài Xỉu crowd on the real game host (P7c §5; docs/THIET-KE-P7C.md): with the crowd switched on in the game's settings,
/// the host's own director bets both pools a chunk at a time through the real bet writer while the round takes bets.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// A 12-second round, the crowd on (200 names, 50 million a side, one chunk a second, a loss ceiling of 30 million) and a
    /// person who puts 20 million on Tài early: every chunk is a real bet of the sum of its shares, by its side's pool; the
    /// crowd leans to Xỉu, closing most of the person's 20 million a share at a time, within the ceiling (which the store
    /// holds whatever the room: TaiXiuCrowdStoreTests); each side's last chunk lands just before the close, so the balancing
    /// refund falls on the pool's chunks and the person is matched in full; the round settles with the books balanced; and
    /// what the client is shown — a bet's answer, "Thống kê" — counts the crowd's names, never its pools.
    /// </summary>
    [Fact]
    public async Task The_crowd_bets_a_round_in_chunks_each_a_real_bet_of_its_shares_and_never_past_the_loss_ceiling()
    {
        const long Cap = 30_000_000;
        await using var host = await HostAsync(settings: new Dictionary<string, string> { [TaiXiuOptions.BettingSecondsKey] = "12" });
        var world = new TaiXiuWorld(host.Db);
        var taiPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        var xiuPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        await AsOwnerAsync(host.Db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(400));
        await AsOwnerAsync(host.Db,
            $"""
            UPDATE game.crowd_settings
               SET enabled = true, peak_bettors = 200, peak_stake = 50000000, hourly_percent = array_fill(100::smallint, ARRAY[24]),
                   jitter_percent = 0, chunk_ms = 1000, share_max = 10000000, counter_cap = {Cap}, counter_step_max = 5000000,
                   counter_percent = 50, counter_quiet_ms = 3000, changed_at = now(), changed_by = 'test'
             WHERE game_id = 100
            """);

        var round = await OpenTaiXiuRoundAsync(host);
        var person = await world.PlayerAsync(100_000_000, Ct);
        var personBet = TaiXiuWorld.Bet(person, Side.Tai, 20_000_000);
        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, personBet), Ct)).Refused);

        // Mid-round, a player bets on Tài from the client: its answer counts the crowd's names on Tài, not the pool — the
        // positions are the person, the pool and this player, and the crowd's names shown so far replace the pool.
        var shown = await LandedCrowdNamesAsync(host.Db, round.Id, Side.Tai, atLeast: 3);
        host.Clock.Advance(TimeSpan.FromSeconds(2)); // the narrator reads the totals again (once a second, on the host's clock)
        await Task.Delay(1_000, Ct);
        var player = await host.SignUpAsync("crowdwatch1", "crowdwatchsh1");
        await using var mini = await MiniGameAsync(host, player, json: false);
        await mini.SendAsync(TaiXiuBet(round.Sid, TaiXiuClassicWire.Tai, 10_000));
        var answer = (await mini.ReceiveAsync())[1]!;
        Assert.Equal(1000, answer["cmd"]!.GetValue<long>());
        Assert.True(answer["tU"]!.GetValue<long>() >= 2 + shown, answer.ToJsonString());

        await PastTheCloseAsync(host.Db, round.Id);

        // Every chunk's bet, if it landed: the pool of its side, its side, the sum of its shares.
        var chunks = await host.Db.ScalarAsync<string>(
            $"""
            SELECT string_agg(format('%s|%s|%s|%s|%s', c.side, c.chunk_no,
                                     (SELECT sum(a) FROM unnest(c.amounts) AS a), b.amount, b.player_id || ':' || b.side), ' ' ORDER BY c.side, c.chunk_no)
              FROM game.crowd_chunk AS c
              LEFT JOIN game.bet AS b ON b.request_id = c.request_id
             WHERE c.round_id = {round.Id}
            """);
        var rows = chunks.Split(' ').Select(row => row.Split('|')).ToList();
        foreach (var side in new[] { 1, 2 })
        {
            var mine = rows.Where(row => row[0] == side.ToString(CultureInfo.InvariantCulture)).ToList();
            Assert.True(mine.Count >= 5, chunks);
            Assert.Equal(Enumerable.Range(0, mine.Count).Select(n => n.ToString(CultureInfo.InvariantCulture)), mine.Select(row => row[1]));
            var landed = mine.Where(row => row[3].Length > 0).ToList();
            Assert.True(landed.Count >= mine.Count - 1, chunks);
            Assert.All(landed, row => Assert.Equal(row[2], row[3]));
            Assert.All(landed, row => Assert.Equal($"{(side == 1 ? taiPool.Id : xiuPool.Id)}:{side}", row[4]));
        }

        // The crowd leaned to the lighter side (Xỉu), never past the ceiling — the writer holds it whatever the timing. How far
        // it leaned depends on how many of its chunks met the room before the quiet window: in time — every chunk a bet, six
        // or more of Xỉu's 3 s or more before the close — most of the person's 20 million. A database too slow to take them
        // in time (a CI box running two suites at once: "no answer to COMMIT", a chunk's outcome unknown, or chunks pushed
        // into the quiet window) leaves fewer of them, and the lean says nothing of the pump then.
        var poolTai = await host.Db.ScalarAsync<long>($"SELECT stake FROM game.round_player WHERE round_id = {round.Id} AND player_id = {taiPool.Id}");
        var poolXiu = await host.Db.ScalarAsync<long>($"SELECT stake FROM game.round_player WHERE round_id = {round.Id} AND player_id = {xiuPool.Id}");
        var xiuInTime = await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM game.crowd_chunk AS c
              JOIN game.bet AS b ON b.request_id = c.request_id
              JOIN game.round AS r ON r.id = c.round_id
             WHERE c.round_id = {round.Id} AND c.side = 2 AND r.closes_at - b.placed_at >= interval '3 seconds'
            """);
        var allLanded = rows.All(row => row[3].Length > 0);
        var inTime = allLanded && xiuInTime >= 6;
        Assert.True(poolXiu - poolTai <= Cap, $"Tài pool {poolTai}, Xỉu pool {poolXiu}; chunks {chunks}");
        if (inTime)
        {
            Assert.True(poolXiu - poolTai >= 10_000_000, $"Tài pool {poolTai}, Xỉu pool {poolXiu}, {xiuInTime} Xỉu chunk(s) in time; chunks {chunks}");
        }

        // Each side's last chunk landed in the last seconds of betting — a chunk later when one of them was lost.
        var lastLanded = await host.Db.ScalarAsync<double>(
            $"""
            SELECT min(extract(epoch FROM r.closes_at - t.placed_at))::float8
              FROM game.round AS r
              CROSS JOIN LATERAL (SELECT max(b.placed_at) AS placed_at
                                    FROM game.bet AS b JOIN game.crowd_chunk AS c ON c.request_id = b.request_id
                                   WHERE b.round_id = r.id
                                   GROUP BY c.side) AS t
             WHERE r.id = {round.Id}
            """);
        Assert.InRange(lastLanded, 0.0, allLanded ? 3.0 : 4.2);

        var played = await PlayOutAsync(host, round);
        Assert.Equal(RoundStatus.Settled, played.Status);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE request_id = '{personBet.RequestId}'"));
        await LedgerProbe.AssertReconciledAsync(host.Db, await host.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"), Ct);

        // "Thống kê" (1007): every row a client adds up — each side's totals and refunds the round's own, the names of each
        // side as many as its players count, and no pool among them.
        var detail = (await RequestAsync(mini, SessionDetail(round.Sid)))[1]!["bs"]!.AsArray();
        var totals = await world.Store.ReadSideTotalsAsync(round.Id, Ct);
        var pools = await host.Db.ScalarAsync<string[]>($"SELECT array_agg(display_name) FROM identity.player WHERE id IN ({taiPool.Id}, {xiuPool.Id})");
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var mine = detail.Where(row => row!["eid"]!.GetValue<long>() == (int)side).ToList();
            Assert.Equal(
                await host.Db.ScalarAsync<long>($"SELECT stake FROM game.round_side WHERE round_id = {round.Id} AND side = {(int)side}"),
                mine.Sum(row => row!["b"]!.GetValue<long>()));
            Assert.Equal(
                await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(refund), 0)::bigint FROM game.bet WHERE round_id = {round.Id} AND side = {(int)side}"),
                mine.Sum(row => row!["rf"]!.GetValue<long>()));
            Assert.Equal(side == Side.Tai ? totals.TaiPlayers : totals.XiuPlayers, mine.Select(row => row!["dn"]!.GetValue<string>()).Distinct().Count());
            Assert.DoesNotContain(mine, row => pools.Contains(row!["dn"]!.GetValue<string>()));
        }
    }

    /// <summary>
    /// The crowd's names split between the games (Crowd:Uses; docs/THIET-KE-BOT-CHUNG.md §2.2): of 400 names Bầu Cua seats 40 and
    /// holds up to 100 as guests, and 80 race in Sicbo's top today — a round of Tài Xỉu shows only names free at its opening.
    /// </summary>
    [Fact]
    public async Task With_the_names_split_between_the_games_a_round_shows_only_names_free_at_its_opening()
    {
        var split = new Dictionary<string, string>
        {
            [TaiXiuOptions.BettingSecondsKey] = "12",
            [CrowdUses.ReserveKey] = "400",
            ["Crowd:Uses:16:Seats:Size"] = "40",
            ["Crowd:Uses:16:Guests:Size"] = "100",
            ["Crowd:Uses:407:Racers:Size"] = "80",
        };
        await using var host = await HostAsync(settings: split);
        var world = new TaiXiuWorld(host.Db);
        var taiPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        var xiuPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        await AsOwnerAsync(host.Db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(400));
        await AsOwnerAsync(host.Db,
            """
            UPDATE game.crowd_settings
               SET enabled = true, peak_bettors = 200, peak_stake = 50000000, hourly_percent = array_fill(100::smallint, ARRAY[24]),
                   jitter_percent = 0, chunk_ms = 1000, share_max = 10000000, counter_cap = 30000000, counter_step_max = 5000000,
                   counter_percent = 50, counter_quiet_ms = 3000, changed_at = now(), changed_by = 'test'
             WHERE game_id = 100
            """);

        var round = await OpenTaiXiuRoundAsync(host);
        await PastTheCloseAsync(host.Db, round.Id);

        var shown = await host.Db.ScalarAsync<long[]>(
            $"""
            SELECT coalesce(array_agg(DISTINCT i.id), ARRAY[]::bigint[])
              FROM game.crowd_chunk AS c
              CROSS JOIN LATERAL unnest(c.identity_ids) AS i (id)
             WHERE c.round_id = {round.Id}
            """);
        var uses = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(split.ToDictionary(pair => pair.Key, pair => (string?)pair.Value)).Build());
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var held = Enumerable.Range(1, 400).Select(i => 500_000L + i).Where(id => !CrowdNames.IsFree(id, round.OpensAt, uses, calendar)).ToList();

        // The round showed names, the split held a good part of the crowd away from it, and none of those is among them.
        Assert.True(shown.Length >= 50, $"the round showed {shown.Length} name(s)");
        Assert.True(held.Count >= 80, $"only {held.Count} of the 400 names were held away");
        Assert.Empty(shown.Intersect(held));
    }

    /// <summary>
    /// The crowd's names chat in the face bots' place (P7d; owner, 2026-10-16: "Tên đám đông chat"): the face bots off and their
    /// chat on, the host that drives the rounds has the names of the round's crowd talk — a line at once, another once its
    /// clock is past the cadence — each a crowd identity's, never a pool's, under the identity's own name.
    /// </summary>
    [Fact]
    public async Task With_the_face_bots_off_the_names_of_the_rounds_crowd_chat_from_the_host_that_drives_the_rounds()
    {
        await using var host = await HostAsync(settings: new Dictionary<string, string>
        {
            [TaiXiuOptions.BettingSecondsKey] = "12",
            [TaiXiuBotOptions.ChatEnabledKey] = "true",
        });
        var world = new TaiXiuWorld(host.Db);
        var taiPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        var xiuPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        await AsOwnerAsync(host.Db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(400));
        await AsOwnerAsync(host.Db,
            """
            UPDATE game.crowd_settings
               SET enabled = true, peak_bettors = 200, peak_stake = 50000000, hourly_percent = array_fill(100::smallint, ARRAY[24]),
                   jitter_percent = 0, chunk_ms = 1000, share_max = 10000000, counter_cap = 30000000, counter_step_max = 5000000,
                   counter_percent = 50, counter_quiet_ms = 3000, changed_at = now(), changed_by = 'test'
             WHERE game_id = 100
            """);

        var round = await OpenTaiXiuRoundAsync(host);
        await LandedCrowdNamesAsync(host.Db, round.Id, Side.Tai, atLeast: 1);
        await ChatLinesAsync(host.Db, atLeast: 1);
        host.Clock.Advance((TaiXiuClassicBotDirector.IdleChatEvery * 2) + TimeSpan.FromSeconds(1));
        var lines = await ChatLinesAsync(host.Db, atLeast: 2);

        Assert.All(lines, line => Assert.InRange(line.PlayerId, 500_001, 500_400));
        Assert.All(lines, line => Assert.Equal($"crowdshow{line.PlayerId - 500_000}", line.DisplayName));
    }

    // The chat's newest lines, once at least so many were written.
    private static async Task<IReadOnlyList<ChatLineRecord>> ChatLinesAsync(TestDatabase db, int atLeast)
    {
        var chat = new TaiXiuChatStore(db.App, TaiXiuClassicGame.GameId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            var lines = (await chat.ReadNewestAsync(15, timeout.Token)).Lines;
            if (lines.Count >= atLeast)
            {
                return lines;
            }

            await Task.Delay(100, timeout.Token);
        }
    }

    // How many crowd names a side of the round shows — its landed chunks' identities — once at least so many have landed.
    private static async Task<long> LandedCrowdNamesAsync(TestDatabase db, long roundId, Side side, int atLeast)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            var names = await db.ScalarAsync<long>(
                $"""
                SELECT count(DISTINCT i.id)
                  FROM game.crowd_chunk AS c
                  JOIN game.bet AS b ON b.request_id = c.request_id
                  CROSS JOIN LATERAL unnest(c.identity_ids) AS i (id)
                 WHERE c.round_id = {roundId} AND c.side = {(int)side}
                """);
            if (names >= atLeast)
            {
                return names;
            }

            await Task.Delay(100, timeout.Token);
        }
    }

    // A funded player with a live login, made a crowd player (kind 3) as the owner: a pool.
    private static async Task<TestPlayer> CrowdPlayerAsync(TaiXiuWorld world, TestDatabase db, long funds)
    {
        var player = await world.PlayerAsync(funds, Ct);
        await AsOwnerAsync(db, $"UPDATE identity.player SET kind = 3 WHERE id = {player.Id}");
        return player;
    }

    // Crowd identities made a day ago: a player row and nothing else.
    private static string CrowdIdentitiesSql(int count)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        var sql = new StringBuilder(
            "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_at) VALUES ");
        for (var i = 1; i <= count; i++)
        {
            var id = 500_000 + i;
            var code = new char[8];
            var value = id;
            for (var c = 7; c >= 0; c--)
            {
                code[c] = Alphabet[value % Alphabet.Length];
                value /= Alphabet.Length;
            }

            sql.Append(CultureInfo.InvariantCulture, $"{(i > 1 ? ", " : "")}({id}, 3, 'crowd{i}', 'crowdshow{i}', repeat('h', 20), '{new string(code)}', '{id}', now() - interval '1 day')");
        }

        return sql.ToString();
    }

    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    // Until the database's clock is past the round's close, by a margin: its last chunks had their chance.
    private static async Task PastTheCloseAsync(TestDatabase db, long roundId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!await db.ScalarAsync<bool>($"SELECT clock_timestamp() > closes_at + interval '1 second' FROM game.round WHERE id = {roundId}"))
        {
            await Task.Delay(200, timeout.Token);
        }
    }
}

using System.Globalization;
using System.Text;
using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The big entries of Tài Xỉu's crowd on the real game host (P7d; docs/THIET-KE-BOT-CHUNG.md §3.2): with the entries on in the
/// game's settings, the host's own director writes a few chunks a round of ONE share each under a big name, and bets each as
/// the pool's real bet — as every chunk, through the round's crowd lock and its loss ceiling.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// A 12-second round, the crowd on with its entries at the most (20 a round on average, 50 to 100 million each) and few big
    /// names, so they run out before the entries do: every big chunk is one share under a big name, on the side that name takes
    /// this round, a name once at the most; each lands as a real bet of its amount by the pool of its side, never in the quiet
    /// end of betting; no ordinary chunk shows a big name; the round settles with the books balanced; and its session detail
    /// shows each entry once under its big name, as written.
    /// </summary>
    [Fact]
    public async Task Big_entries_are_real_pool_bets_of_one_share_under_a_big_name_on_its_side_once_a_round()
    {
        await using var host = await HostAsync(settings: new Dictionary<string, string> { [TaiXiuOptions.BettingSecondsKey] = "12" });
        var world = new TaiXiuWorld(host.Db);
        var taiPool = await CrowdPlayerAsync(world, host.Db, 2_000_000_000);
        var xiuPool = await CrowdPlayerAsync(world, host.Db, 2_000_000_000);
        await AsOwnerAsync(host.Db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(400));
        await AsOwnerAsync(host.Db, BigNamesSql(16));
        await AsOwnerAsync(host.Db, CrowdWithBigEntriesSql(counterCap: 5_000_000_000));

        var round = await OpenTaiXiuRoundAsync(host);
        await PastTheCloseAsync(host.Db, round.Id);

        var chunks = await ChunksAsync(host.Db, round.Id);
        var big = chunks.Where(chunk => chunk.Big).ToList();
        var described = string.Join(' ', big.Select(chunk => $"{chunk.Side}:{chunk.Ids[0]}:{chunk.Amounts[0]}"));

        // Entries were written: each one share under a big name, on its side this round, 50 to 100 million; a name once.
        Assert.True(big.Count >= 3, $"{big.Count} big entr(ies): {described}");
        Assert.All(big, chunk =>
        {
            var name = Assert.Single(chunk.Ids);
            Assert.True(CrowdSplit.IsBigName(name), $"{name} is no big name");
            Assert.Equal(CrowdSplit.SideOf(name, round.Id), chunk.Side);
            Assert.InRange(Assert.Single(chunk.Amounts), 50_000_000, 100_000_000);
        });
        Assert.Equal(big.Count, big.Select(chunk => chunk.Ids[0]).Distinct().Count());

        // A big name never shows in an ordinary chunk.
        var ordinary = chunks.Where(chunk => !chunk.Big).ToList();
        Assert.True(ordinary.Count >= 10, $"{ordinary.Count} ordinary chunk(s)");
        Assert.DoesNotContain(ordinary.SelectMany(chunk => chunk.Ids), CrowdSplit.IsBigName);

        // Each entry a real bet of its share by its side's pool, outside the quiet end (1.5 s) of betting.
        var landed = big.Where(chunk => chunk.BetAmount is not null).ToList();
        Assert.True(landed.Count >= big.Count - 1, described);
        Assert.All(landed, chunk =>
        {
            Assert.Equal(chunk.Amounts[0], chunk.BetAmount);
            Assert.Equal(chunk.Side == Side.Tai ? taiPool.Id : xiuPool.Id, chunk.BetPlayer);
            Assert.True(chunk.BeforeClose > 1.5, $"an entry landed {chunk.BeforeClose} s before the close");
        });

        var played = await PlayOutAsync(host, round);
        Assert.Equal(RoundStatus.Settled, played.Status);
        await LedgerProbe.AssertReconciledAsync(host.Db, await host.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"), Ct);

        // "Thống kê" (1007): each landed entry once, under its big name, on its side, as written — what the day's top adds up;
        // each side's rows still its own stake, and as many names as its players.
        var player = await host.SignUpAsync("bigwatch1", "bigwatchshow1");
        await using var mini = await MiniGameAsync(host, player, json: false);
        var detail = (await RequestAsync(mini, SessionDetail(round.Sid)))[1]!["bs"]!.AsArray();
        var names = await DisplayNamesAsync(host.Db, big.Select(chunk => chunk.Ids[0]));
        Assert.All(landed, chunk =>
        {
            var row = Assert.Single(detail, shown => shown!["dn"]!.GetValue<string>() == names[chunk.Ids[0]]);
            Assert.Equal((chunk.Amounts[0], (long)chunk.Side), (row!["b"]!.GetValue<long>(), row["eid"]!.GetValue<long>()));
        });
        var totals = await world.Store.ReadSideTotalsAsync(round.Id, Ct);
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var mine = detail.Where(row => row!["eid"]!.GetValue<long>() == (int)side).ToList();
            Assert.Equal(
                await host.Db.ScalarAsync<long>($"SELECT stake FROM game.round_side WHERE round_id = {round.Id} AND side = {(int)side}"),
                mine.Sum(row => row!["b"]!.GetValue<long>()));
            Assert.Equal(side == Side.Tai ? totals.TaiPlayers : totals.XiuPlayers, mine.Select(row => row!["dn"]!.GetValue<string>()).Distinct().Count());
        }
    }

    /// <summary>
    /// The same round with a loss ceiling of 20 million: every entry is skipped — never written smaller, never thrown — and the
    /// round goes on, its chunks to the last seconds of betting, the pools within the ceiling. The ceiling bounds the pools'
    /// LEAN, so the lighter side's room reaches twice it when the pools lean the other way (an entry there would close the
    /// lean); at 20 million that room is at most 40 million, under the least an entry stakes (50 million), whatever the round's
    /// timing. A ceiling of 40 million left up to 80 — on a slow host an entry on the lighter side fitted, rightly.
    /// </summary>
    [Fact]
    public async Task A_big_entry_the_loss_ceiling_has_no_room_for_is_skipped_never_made_smaller_and_the_round_goes_on()
    {
        const long Cap = 20_000_000;
        await using var host = await HostAsync(settings: new Dictionary<string, string> { [TaiXiuOptions.BettingSecondsKey] = "12" });
        var world = new TaiXiuWorld(host.Db);
        var taiPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        var xiuPool = await CrowdPlayerAsync(world, host.Db, 1_000_000_000);
        await AsOwnerAsync(host.Db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(400));
        await AsOwnerAsync(host.Db, BigNamesSql(16));
        await AsOwnerAsync(host.Db, CrowdWithBigEntriesSql(Cap));

        var round = await OpenTaiXiuRoundAsync(host);
        await PastTheCloseAsync(host.Db, round.Id);

        var chunks = await ChunksAsync(host.Db, round.Id);
        Assert.DoesNotContain(chunks, chunk => chunk.Big);
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var mine = chunks.Where(chunk => chunk.Side == side).ToList();
            Assert.True(mine.Count >= 5, $"{mine.Count} chunk(s) on {side}");
            Assert.InRange(mine.Where(chunk => chunk.BeforeClose is not null).Min(chunk => chunk.BeforeClose!.Value), 0.0, 3.0);
        }

        var poolTai = await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.round_player WHERE round_id = {round.Id} AND player_id = {taiPool.Id}");
        var poolXiu = await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.round_player WHERE round_id = {round.Id} AND player_id = {xiuPool.Id}");
        Assert.InRange(Math.Abs(poolTai - poolXiu), 0, Cap);
    }

    /// <summary>A chunk of the round as stored, with its bet if it landed: how long before the close it did.</summary>
    private sealed record StoredCrowdChunk(Side Side, long[] Ids, long[] Amounts, bool Big, long? BetAmount, long? BetPlayer, double? BeforeClose);

    private static async Task<List<StoredCrowdChunk>> ChunksAsync(TestDatabase db, long roundId)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            SELECT c.side, c.identity_ids, c.amounts, c.big, b.amount, b.player_id,
                   extract(epoch FROM r.closes_at - b.placed_at)::float8
              FROM game.crowd_chunk AS c
              JOIN game.round AS r ON r.id = c.round_id
              LEFT JOIN game.bet AS b ON b.request_id = c.request_id
             WHERE c.round_id = {roundId}
             ORDER BY c.side, c.chunk_no
            """);
        var chunks = new List<StoredCrowdChunk>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            chunks.Add(new StoredCrowdChunk(
                (Side)reader.GetInt16(0),
                reader.GetFieldValue<long[]>(1),
                reader.GetFieldValue<long[]>(2),
                reader.GetBoolean(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetDouble(6)));
        }

        return chunks;
    }

    private static async Task<Dictionary<long, string>> DisplayNamesAsync(TestDatabase db, IEnumerable<long> ids)
    {
        await using var command = db.Admin.CreateCommand(
            $"SELECT id, display_name FROM identity.player WHERE id IN ({string.Join(", ", ids.Append(0))})");
        var names = new Dictionary<long, string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }

    // The crowd on, as the crowd's own tests have it, with its big entries at the most: 20 a round on average, 50 to 100
    // million each; the quiet end of the production (1.5 s).
    private static string CrowdWithBigEntriesSql(long counterCap) =>
        $"""
        UPDATE game.crowd_settings
           SET enabled = true, peak_bettors = 200, peak_stake = 50000000, hourly_percent = array_fill(100::smallint, ARRAY[24]),
               jitter_percent = 0, chunk_ms = 1000, share_max = 10000000, counter_cap = {counterCap}, counter_step_max = 5000000,
               counter_percent = 50, counter_quiet_ms = 1500, big_entries_peak = 20, big_stake_mean = 50000000,
               big_stake_max = 100000000, changed_at = now(), changed_by = 'test'
         WHERE game_id = 100
        """;

    // The first `count` big names (CrowdSplit.IsBigName) from 600,001 on, made a day ago as crowd identities: a player row each.
    private static string BigNamesSql(int count)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        var ids = Enumerable.Range(600_001, 100_000).Where(id => CrowdSplit.IsBigName(id)).Take(count).ToList();
        var sql = new StringBuilder(
            "INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_at) VALUES ");
        for (var i = 0; i < ids.Count; i++)
        {
            var code = new char[8];
            var value = ids[i];
            for (var c = 7; c >= 0; c--)
            {
                code[c] = Alphabet[value % Alphabet.Length];
                value /= Alphabet.Length;
            }

            sql.Append(CultureInfo.InvariantCulture, $"{(i > 0 ? ", " : "")}({ids[i]}, 3, 'crowdbig{i + 1}', 'crowdbigshow{i + 1}', repeat('h', 20), '{new string(code)}', '{ids[i]}', now() - interval '1 day')");
        }

        return sql.ToString();
    }
}

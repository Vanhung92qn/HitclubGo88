using System.Net;
using System.Text.Json;
using Games.Slots;
using Games.Slots.ThanTai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Identity;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B Thần Tài's histories (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12; THIET-KE-SLOT-LON.md step 4) through the real API of a
/// hitclub portal, on a real database: the bet history as T075/SlotLSCView asks it (<c>game_id=vgs_204</c>, the session in X-TOKEN) and the
/// jackpot history as T074/SlotLSHView asks it (<c>game_id=204</c>, no session). Every key the cells read, every number against the spin
/// the store wrote; each line's pay read again with 2204's own table adds up to what the spin's lines paid.
/// </summary>
public sealed class GenBBigSlotHistoryTests(PostgresFixture fixture)
{
    private const string Password = "secret123";
    private const short ThanTai = SlotMachines.ThanTaiWildPopsGid;

    private static readonly int[] AllLines = [.. Enumerable.Range(0, ThanTaiGrid.LineCount)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    /// <summary>Queens, Kings and Jacks a reel each: no line pays (SocketGatewayTests' ThanTaiBlank). Row 0 is the bottom one.</summary>
    private static readonly short[] Blank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];

    /// <summary>
    /// Five Aces on this client's lid 3 ([2,1,0,1,2] from the top, T075/LinesBgController.ts:10), which is Sunwin's lid 4: read with
    /// Sunwin's table, the spin would pay another line.
    /// </summary>
    private static readonly short[] AcesOnLine3 = [5, 6, 8, 8, 5, 7, 5, 8, 5, 8, 7, 6, 5, 8, 8];

    /// <summary>Five Jackpots on the top row: this client's lid 1 pops.</summary>
    private static readonly short[] JackpotsOnLine1 = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 1, 1, 1, 1, 1];

    /// <summary>Five Jackpots on the bottom row: lid 2.</summary>
    private static readonly short[] JackpotsOnLine2 = [1, 1, 1, 1, 1, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];

    /// <summary>Five Wilds on the middle row: lid 0, the spin's pool-or-pay line (8,000 line stakes, or the jackpot when it pays more).</summary>
    private static readonly short[] WildsOnLine0 = [7, 6, 8, 8, 8, 0, 0, 0, 0, 0, 7, 6, 8, 8, 8];

    /// <summary>Three lucky cats: the bonus round. Three scatters: three free spins.</summary>
    private static readonly short[] ThreeCats = [10, 6, 8, 8, 8, 7, 10, 8, 8, 8, 7, 6, 10, 8, 8];
    private static readonly short[] ThreeScatters = [9, 6, 8, 8, 8, 7, 9, 8, 8, 8, 7, 6, 9, 8, 8];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Than_tais_bet_history_is_the_session_holders_2204_spins_each_lines_pay_read_again_as_the_spin_was_paid()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "bigslot01", "bigshows1");
        var other = await SignUpAsync(api, "bigslot02", "bigshows2");
        var mine = await SpinWorldAsync(api, me.PlayerId);
        var theirs = await SpinWorldAsync(api, other.PlayerId);

        var blank = await mine.SpinAsync(100, AllLines, Blank);
        var aces = await mine.SpinAsync(100, AllLines, AcesOnLine3);
        var pop = await mine.SpinAsync(1_000, AllLines, JackpotsOnLine1);
        Assert.True(pop.Jackpot);
        var cats = await mine.SpinAsync(100, AllLines, ThreeCats);
        Assert.NotNull(cats.Bonus);
        var scatters = await mine.SpinAsync(100, TenLines, ThreeScatters);
        Assert.Equal(3, scatters.FreeSpinsWon);
        // The next spin at 100 is free, on the ten lines that won it, whatever lines it names.
        var free = await mine.SpinAsync(100, AllLines, AcesOnLine3);
        Assert.True(free.Free);
        await theirs.SpinAsync(100, AllLines, AcesOnLine3);

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 6, "vgs_204");
        var (rows, total) = AssertPage(page);
        Assert.Equal(6, total);
        Assert.Equal(
            [free.SpinId, scatters.SpinId, cats.SpinId, pop.SpinId, aces.SpinId, blank.SpinId],
            rows.Select(row => row.GetProperty("_source").GetProperty("id").GetInt64()));
        foreach (var row in rows)
        {
            await AssertBigSlotRowAsync(api, row);
        }

        // The lines this client numbers: five Aces paid on its lid 3.
        Assert.Contains((short)3, YourBet(rows[4]).PayLines);
        Assert.Contains((short)3, YourBet(rows[0]).PayLines);
        // The pop's line, the money it took on it.
        var popped = YourBet(rows[3]);
        Assert.Equal([1], popped.JackpotLines!);
        Assert.Equal(pop.JackpotWon, popped.LineWins![IndexOf(popped.PayLines, 1)]);
        // The free spin: nothing left the wallet, its lines are the ten that won it.
        Assert.Equal(0, rows[0].GetProperty("_source").GetProperty("game_stake").GetInt64());
        Assert.Equal(TenLines.Select(line => (short)line).ToArray(), YourBet(rows[0]).BetLines);

        // A page further on: the same total, the oldest spin alone.
        using var last = await HistoryAsync(client, me.Session, from: 5, size: 6, "vgs_204");
        var (lastRows, lastTotal) = AssertPage(last);
        Assert.Equal(6, lastTotal);
        Assert.Equal(blank.SpinId, Assert.Single(lastRows).GetProperty("_source").GetProperty("id").GetInt64());

        // Asked by any other name, an empty page: the mini slots' prefix, the canonical id.
        foreach (var game in new[] { "vgmn_204", "vgs_2204", "204" })
        {
            using var empty = await HistoryAsync(client, me.Session, from: 0, size: 6, game);
            var (emptyRows, emptyTotal) = AssertPage(empty);
            Assert.Empty(emptyRows);
            Assert.Equal(0, emptyTotal);
        }
    }

    [Fact]
    public async Task Than_tais_jackpot_history_is_2204s_pops_each_with_the_line_that_popped_and_its_game_the_number_204()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "bigpop01", "bigshowp1");
        var other = await SignUpAsync(api, "bigpop02", "bigshowp2");
        var mine = await SpinWorldAsync(api, me.PlayerId);
        var theirs = await SpinWorldAsync(api, other.PlayerId);

        var myPop = await mine.SpinAsync(1_000, AllLines, JackpotsOnLine1);
        // An operator's order of a pop: the store lays it on a line played.
        var theirPop = await theirs.SpinAsync(100, TenLines, null);
        await mine.SpinAsync(100, AllLines, ThreeScatters);
        var freePop = await mine.SpinAsync(100, AllLines, JackpotsOnLine1);
        Assert.True(myPop.Jackpot && theirPop.Jackpot && freePop.Jackpot && freePop.Free);

        // A pop whose spin P7b took: kept without its lines, older than every spin. A row only the compaction writes: the triggers off.
        var kept = await api.Db.ScalarAsync<long>("SELECT min(id) - 1 FROM game.slot_spin");
        await AsCompactionAsync(api.Db, $"""
            INSERT INTO game.slot_pop_kept (spin_id, game_id, player_id, stake, jackpot_won, symbols, created_at, batch_id)
            VALUES ({kept}, {ThanTai}, {other.PlayerId}, 10000, 7654321, ARRAY[{string.Join(',', JackpotsOnLine2)}]::smallint[], '2026-11-01T03:00:00Z', 0)
            """);

        var (reply, raw) = await JackpotsAsync(client, "204", offset: 0, limit: 6);
        var (rows, total) = AssertJackpotPage(reply);
        Assert.Equal(4, total);
        Assert.Equal([freePop.SpinId, theirPop.SpinId, myPop.SpinId, kept], rows.Select(row => row.GetProperty("content").GetProperty("sessionId").GetInt64()));

        var freeLines = await AssertSpunPopAsync(api, rows[0], freePop.SpinId, "bigshowp1", 100, freeSpin: true);
        Assert.Equal([1], freeLines);
        var theirLines = await AssertSpunPopAsync(api, rows[1], theirPop.SpinId, "bigshowp2", 100, freeSpin: false);
        Assert.Contains(Assert.Single(theirLines), TenLines);
        var myLines = await AssertSpunPopAsync(api, rows[2], myPop.SpinId, "bigshowp1", 1_000, freeSpin: false);
        Assert.Equal([1], myLines);

        // The kept pop: its line read across every line, no free-spin flag, as kept.
        var keptRow = rows[3];
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T03:00:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), keptRow.GetProperty("timestamp").GetInt64());
        var content = keptRow.GetProperty("content");
        AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId", "symbols", "jpWL");
        Assert.Equal("bigshowp2", content.GetProperty("displayName").GetString());
        Assert.Equal(10_000, content.GetProperty("betting").GetInt64());
        Assert.Equal(7_654_321, content.GetProperty("jackpot").GetInt64());
        Assert.Equal(JsonValueKind.Number, content.GetProperty("gameId").ValueKind);
        Assert.Equal(204, content.GetProperty("gameId").GetInt32());
        Assert.Equal(JackpotsOnLine2, Shorts(content.GetProperty("symbols")));
        Assert.Equal([2], Ints(content.GetProperty("jpWL")));

        // A page of one, skipping one: the same total.
        var (second, _) = await JackpotsAsync(client, "204", offset: 1, limit: 1);
        var (secondRows, secondTotal) = AssertJackpotPage(second);
        Assert.Equal(4, secondTotal);
        Assert.Equal(theirPop.SpinId, Assert.Single(secondRows).GetProperty("content").GetProperty("sessionId").GetInt64());

        // Asked by the canonical id or a bet history's name, an empty page.
        foreach (var game in new[] { "2204", "vgs_204" })
        {
            var (empty, _) = await JackpotsAsync(client, game, offset: 0, limit: 6);
            var (emptyRows, emptyTotal) = AssertJackpotPage(empty);
            Assert.Empty(emptyRows);
            Assert.Equal(0, emptyTotal);
        }

        Assert.DoesNotContain("bigpop0", raw, StringComparison.Ordinal);
    }

    /// <summary>
    /// The reading the history shows, as pure functions: a pool-or-pay line that popped shows the pool's money and is the pop's line; one
    /// that did not shows its pay; a reading that does not pay as the spin was paid shows no line's money, and a pop then an empty line list;
    /// a kept pop finds its line across every line of the machine.
    /// </summary>
    [Fact]
    public void A_reading_shows_its_lines_money_only_as_the_spin_was_paid_and_a_kept_pop_finds_its_line_across_every_line()
    {
        var machine = SlotMachines.Of(ThanTai)!;

        // Five Wilds against a pool that pays more: the line pops, its money the pool's.
        var wilds = Spin(machine, WildsOnLine0, 100, AllLines, jackpotWon: 2_000_000);
        var popped = SimmsJsonRest.BigSlotYourBetOf(machine, wilds);
        Assert.Equal([0], popped.JackpotLines!);
        Assert.Equal(2_000_000, popped.LineWins![IndexOf(popped.PayLines, 0)]);
        Assert.Equal(wilds.Won + wilds.JackpotWon, popped.LineWins.Sum());

        // The same against a pool that pays less: the line keeps its 8,000 line stakes; no pop.
        var paid = SimmsJsonRest.BigSlotYourBetOf(machine, Spin(machine, WildsOnLine0, 100, AllLines, jackpotWon: 0));
        Assert.Null(paid.JackpotLines);
        Assert.Equal(800_000, paid.LineWins![IndexOf(paid.PayLines, 0)]);

        // Not as it was paid: a coin more, a line moved, a pop stored without one.
        var aces = Spin(machine, AcesOnLine3, 100, AllLines, jackpotWon: 0);
        Assert.NotNull(SimmsJsonRest.BigSlotYourBetOf(machine, aces).LineWins);
        Assert.Null(SimmsJsonRest.BigSlotYourBetOf(machine, aces with { Won = aces.Won + 1 }).LineWins);
        Assert.Null(SimmsJsonRest.BigSlotYourBetOf(machine, aces with { PaidLines = [4] }).LineWins);
        var askew = SimmsJsonRest.BigSlotYourBetOf(machine, aces with { JackpotWon = 5_000_000 });
        Assert.Null(askew.LineWins);
        Assert.Empty(askew.JackpotLines!);
        var pop = Spin(machine, JackpotsOnLine1, 1_000, AllLines, jackpotWon: 5_000_000);
        var moved = SimmsJsonRest.BigSlotYourBetOf(machine, pop with { PaidLines = [2] });
        Assert.Null(moved.LineWins);
        Assert.Empty(moved.JackpotLines!);

        // A kept pop, no lines: across every line. Its lines given, among them alone.
        Assert.Equal([2], SimmsJsonRest.PopLinesOf(machine, JackpotsOnLine2, 100, null, 5_000_000));
        Assert.Equal([0], SimmsJsonRest.PopLinesOf(machine, WildsOnLine0, 100, null, 2_000_000));
        Assert.Equal([2], SimmsJsonRest.PopLinesOf(machine, JackpotsOnLine2, 100, [0, 1, 2], 5_000_000));
        Assert.Empty(SimmsJsonRest.PopLinesOf(machine, JackpotsOnLine2, 100, [0, 1], 5_000_000));
    }

    /// <summary>A spin as the store would write it: its lines read with the machine against the pool's pay, its money apart.</summary>
    private static SlotBigPlayedSpin Spin(ISlotMachine machine, short[] symbols, long stake, int[] lines, long jackpotWon)
    {
        var outcome = machine.Evaluate(symbols, stake, lines).AgainstPool(jackpotWon);
        Assert.Equal(jackpotWon > 0, outcome.Jackpot);
        return new SlotBigPlayedSpin(
            1, stake, DateTimeOffset.UnixEpoch, symbols, stake * lines.Length, [.. lines.Select(line => (short)line)],
            [.. outcome.Lines.Select(line => (short)line.Line)], outcome.Won, 0, jackpotWon, false, 0);
    }

    /// <summary>
    /// A big slot's row against its spin as the store wrote it: when, what left the wallet, the net; its <c>game_your_bet</c> a JSON string
    /// with exactly the keys the spin calls for, its lines as stored, and each paid line's money adding up to what its lines paid.
    /// </summary>
    private static async Task AssertBigSlotRowAsync(ApiOverDatabase api, JsonElement row)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        var id = source.GetProperty("id").GetInt64();
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM created_at) * 1000)::bigint FROM game.slot_spin WHERE id = {id}"),
            source.GetProperty("created_time_ts").GetInt64());
        var freeSpin = await api.Db.ScalarAsync<bool>($"SELECT free_spin FROM game.slot_spin WHERE id = {id}");
        var stake = freeSpin ? 0 : await api.Db.ScalarAsync<long>($"SELECT total_bet FROM game.slot_spin WHERE id = {id}");
        Assert.Equal(stake, source.GetProperty("game_stake").GetInt64());
        var won = await api.Db.ScalarAsync<long>($"SELECT won FROM game.slot_spin WHERE id = {id}");
        var bonusWon = await api.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE id = {id}");
        var jackpotWon = await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {id}");
        var freeSpinsWon = await api.Db.ScalarAsync<short>($"SELECT free_spins_won FROM game.slot_spin WHERE id = {id}");
        var net = won + bonusWon + jackpotWon - stake;
        Assert.Equal(net, source.GetProperty("game_winlost").GetInt64());
        Assert.Equal(net > 0 ? "Win" : net < 0 ? "Lose" : "Draw", source.GetProperty("game_ticket_status").GetString());

        // A string the client parses unguarded, every time it reads a key (T073/TableCellLSC_Slot.ts:53-90).
        using var yourBet = JsonDocument.Parse(source.GetProperty("game_your_bet").GetString()!);
        var bet = yourBet.RootElement;
        var keys = new List<string> { "symbols", "betlines", "paylines", "wls" };
        if (jackpotWon > 0)
        {
            keys.Add("jpWL");
        }

        if (bonusWon > 0)
        {
            keys.Add("mnrws");
        }

        if (freeSpinsWon > 0)
        {
            keys.Add("hFS");
        }

        if (freeSpin)
        {
            keys.Add("iFS");
        }

        AssertKeys(bet, [.. keys]);
        Assert.Equal(await api.Db.ScalarAsync<short[]>($"SELECT symbols FROM game.slot_spin WHERE id = {id}"), Shorts(bet.GetProperty("symbols")));
        Assert.Equal(await api.Db.ScalarAsync<short[]>($"SELECT lines FROM game.slot_spin WHERE id = {id}"), Shorts(bet.GetProperty("betlines")));
        var paidLines = await api.Db.ScalarAsync<short[]>($"SELECT paid_lines FROM game.slot_spin WHERE id = {id}");
        Assert.Equal(paidLines, Shorts(bet.GetProperty("paylines")));

        // Read again with 2204's table, each line's money: as many as the lines that paid, adding up to what the lines paid, the pop's with it.
        var lineWins = bet.GetProperty("wls").EnumerateArray().Select(money => money.GetInt64()).ToList();
        Assert.Equal(paidLines.Length, lineWins.Count);
        Assert.Equal(won + jackpotWon, lineWins.Sum());
        if (jackpotWon > 0)
        {
            var popLine = Assert.Single(Ints(bet.GetProperty("jpWL")));
            Assert.Equal(jackpotWon, lineWins[Array.IndexOf(paidLines, (short)popLine)]);
        }

        if (bonusWon > 0)
        {
            Assert.Equal(bonusWon, bet.GetProperty("mnrws").GetInt64());
        }

        if (freeSpinsWon > 0)
        {
            Assert.True(bet.GetProperty("hFS").GetBoolean());
        }

        if (freeSpin)
        {
            Assert.True(bet.GetProperty("iFS").GetBoolean());
        }
    }

    /// <summary>A pop of a spin still there against it: the cells' keys, the number 204, the symbols; its pop's line, returned.</summary>
    private static async Task<int[]> AssertSpunPopAsync(ApiOverDatabase api, JsonElement row, long spin, string displayName, long stake, bool freeSpin)
    {
        AssertKeys(row, "timestamp", "content");
        Assert.Equal(
            await api.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM created_at) * 1000)::bigint FROM game.slot_spin WHERE id = {spin}"),
            row.GetProperty("timestamp").GetInt64());
        var content = row.GetProperty("content");
        if (freeSpin)
        {
            AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId", "symbols", "jpWL", "iFS");
            Assert.True(content.GetProperty("iFS").GetBoolean());
        }
        else
        {
            AssertKeys(content, "displayName", "betting", "jackpot", "gameId", "sessionId", "symbols", "jpWL");
        }

        Assert.Equal(displayName, content.GetProperty("displayName").GetString());
        Assert.Equal(stake, content.GetProperty("betting").GetInt64());
        Assert.Equal(await api.Db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {spin}"), content.GetProperty("jackpot").GetInt64());
        // Compared strictly by the client (T074/TableCellLSH.ts:52): a number, never "204".
        Assert.Equal(JsonValueKind.Number, content.GetProperty("gameId").ValueKind);
        Assert.Equal(204, content.GetProperty("gameId").GetInt32());
        Assert.Equal(await api.Db.ScalarAsync<short[]>($"SELECT symbols FROM game.slot_spin WHERE id = {spin}"), Shorts(content.GetProperty("symbols")));
        var lines = Ints(content.GetProperty("jpWL"));
        var paidLines = await api.Db.ScalarAsync<short[]>($"SELECT paid_lines FROM game.slot_spin WHERE id = {spin}");
        Assert.Contains((short)Assert.Single(lines), paidLines);
        return lines;
    }

    private static BigSlotYourBet YourBet(JsonElement row) =>
        JsonSerializer.Deserialize<BigSlotYourBet>(row.GetProperty("_source").GetProperty("game_your_bet").GetString()!)!;

    private static int IndexOf(IReadOnlyList<short> lines, short line) => lines.ToList().IndexOf(line);

    private static short[] Shorts(JsonElement array) => [.. array.EnumerateArray().Select(value => (short)value.GetInt32())];

    private static int[] Ints(JsonElement array) => [.. array.EnumerateArray().Select(value => value.GetInt32())];

    /// <summary>A reply with a page: <c>data</c> an array and <c>total</c>, besides the status every reply has.</summary>
    private static (List<JsonElement> Rows, long Total) AssertPage(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data", "total");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        return ([.. root.GetProperty("data").EnumerateArray()], root.GetProperty("total").GetInt64());
    }

    private static (List<JsonElement> Rows, long Total) AssertJackpotPage(JsonDocument reply) => AssertPage(reply);

    /// <summary>As SlotLSCView sends it: the URL, then "/?from=&amp;size=&amp;game_id=", the session in X-TOKEN.</summary>
    private static async Task<JsonDocument> HistoryAsync(HttpClient client, string session, int from, int size, string game)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/history/bets/?from={from}&size={size}&game_id={game}", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return (await ReadAsync(await client.SendAsync(request, Ct))).Reply;
    }

    /// <summary>As SlotLSHView sends it: no session.</summary>
    private static async Task<(JsonDocument Reply, string Raw)> JackpotsAsync(HttpClient client, string game, int offset, int limit) =>
        await ReadAsync(await client.GetAsync(new Uri($"/api/history/jackpots?game_id={game}&offset={offset}&limit={limit}", UriKind.Relative), Ct));

    private static async Task<(JsonDocument Reply, string Raw)> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            var raw = await response.Content.ReadAsStringAsync(Ct);
            return (JsonDocument.Parse(raw), raw);
        }
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    /// <summary>A row only the compaction writes (KeptJackpotPopTests lays its own so): the foreign keys' triggers off, no batch named.</summary>
    private static async Task AsCompactionAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));

    /// <summary>A player and its session: what login hands the client as <c>session_id</c>, the login's refresh token.</summary>
    private static async Task<(long PlayerId, string Session)> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        var signedIn = signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
        return (signedIn.PlayerId, signedIn.Tokens.RefreshToken);
    }

    /// <summary>A player's spins of 2204 through the real store, its switch open on this test database alone.</summary>
    private static async Task<SpinWorld> SpinWorldAsync(ApiOverDatabase api, long playerId)
    {
        await new GameSwitchStore(api.Db.App).SetAsync(ThanTai, open: true, "the tests", null, Ct);
        var login = await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {playerId}");
        return new SpinWorld(api.Db, playerId, login);
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }

    private sealed class SpinWorld(TestDatabase db, long player, long login)
    {
        private readonly SlotSpinStore _store = new(
            db.App,
            db.Ledger,
            TimeProvider.System,
            new CryptoRandomSource(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build());

        /// <summary>A spin of these symbols, or of a pop when none are given (an operator's order of a pop), laid as an operator orders it.</summary>
        public async Task<SlotSpinTaken> SpinAsync(long stake, int[] lines, short[]? symbols)
        {
            await using (var order = db.Admin.CreateCommand("INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES ($1, $2, $3, 'the tests')"))
            {
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = ThanTai });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
                order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = (object?)symbols ?? DBNull.Value });
                await order.ExecuteNonQueryAsync(Ct);
            }

            var spin = new SlotSpinOrder(await _store.NextSpinIdAsync(Ct), Guid.NewGuid(), ThanTai, player, login, stake, lines);
            return (await _store.SpinAsync(spin, Ct)).Taken!;
        }
    }
}

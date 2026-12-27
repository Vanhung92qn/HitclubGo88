using System.Text.Json.Nodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// What every version's history list reads of a row beyond its session, its time, its bet and its win (cc-common r006/SlotBetCellHistory.ts:73,
/// r006/DotsHistory.ts:50-53, r110/BetCellHistoryModule.ts:93-151, DotHistory9801.ts:22-27): the free spins it played and what they paid — the
/// "Free" dot — and the lines of a version paying fixed lines. Each row against its session's steps in the database, and the sessions the
/// test knows played a free game, or none, among them: a check that looked at no row would find nothing wrong.
/// </summary>
internal static class Cc30HistoryRows
{
    /// <param name="data">The <c>data</c> of a getHistoryUserSpins answer.</param>
    /// <param name="lines">
    /// The version's fixed lines (<c>bettingLines</c>) as that version spells them — a number for most, text for Linh Châu Ất Tỵ, whose
    /// own cell hands the row to a base that counts commas; null for a version paying ways, whose row carries none.
    /// </param>
    /// <param name="free">Sessions the test knows played free spins (<c>fg</c>).</param>
    /// <param name="plain">Sessions the test knows played none.</param>
    public static async Task AssertAsync(TestDatabase db, JsonNode data, JsonNode? lines, IReadOnlyList<string> free, IReadOnlyList<string> plain)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(data);
        var rows = data["resultList"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => row["sessionId"]!.GetValue<string>());
        Assert.NotEmpty(free);
        Assert.All(free.Concat(plain), id => Assert.Contains(id, rows.Keys));
        foreach (var (id, row) in rows)
        {
            var spins = await db.ScalarAsync<int>(
                $"SELECT count(*)::integer FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.public_id = '{id}' AND t.command = 3");
            var won = await db.ScalarAsync<long>(
                $"SELECT coalesce(sum(t.won), 0)::bigint FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id WHERE s.public_id = '{id}' AND t.command = 3");
            Assert.Equal((spins, won), (row["freeGameTotal"]!.GetValue<int>(), row["totalFreeWinAmount"]!.GetValue<long>()));

            // The coin the session was played at, as its own row keeps it: a cell with the node draws this number itself, with no
            // arithmetic (K/T244/BetCellHistory.js:51-52), so a row without it drew "NaN" on the real client (621, 27/12).
            var coin = await db.ScalarAsync<long>($"SELECT coin FROM game.cc30_slot_session WHERE public_id = '{id}'");
            Assert.Equal(coin, row["betDenom"]!.GetValue<long>());
            if (lines is { } count)
            {
                Assert.Equal(count.ToJsonString(), row["bettingLines"]!.ToJsonString());
            }
            else
            {
                Assert.Null(row["bettingLines"]);
            }
        }

        Assert.All(free, id => Assert.True(rows[id]["freeGameTotal"]!.GetValue<int>() > 0, $"{id} played free spins"));
        Assert.All(plain, id => Assert.Equal(0, rows[id]["freeGameTotal"]!.GetValue<int>()));
    }
}

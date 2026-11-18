using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;

namespace Games.Slots.Tests;

/// <summary>
/// The three sessions the old server played for Tứ Thần Thú's tutorial (TutorialData9948.json, the client's own file: 2, 20 and 1 frames;
/// the second frees the four guardians and pops the GRAND at a bar of 361; docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.15), read again by the
/// rules from the grids it recorded: every cluster and its cells in order, every amount, the bar, every tumble, every guardian, and what
/// each frame tells is left to play.
/// </summary>
public sealed class TuThanThuRecordedTests
{
    private const string Sha256 = "004afe6769bfa3e8e265f947a64560b2209633841a70dfdadbb46cde37e2285e";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9948.json"));

    private static readonly JsonObject[][] Sessions =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session => session!.AsArray().Select(frame => frame!["9966"]!["data"]!.AsObject()).ToArray())];

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([2, 20, 1], Sessions.Select(session => session.Length));
        Assert.All(Sessions, session =>
        {
            Assert.Equal(Enumerable.Range(1, session.Length), session.Select(frame => frame["v"]!.GetValue<int>()));
            Assert.Single(session.Select(frame => frame["id"]!.GetValue<string>()).Distinct());
        });
        Assert.Equal((500L, 10_000L), (BetOf(Sessions[0][0]).Coin, BetOf(Sessions[0][0]).TotalBet));
        Assert.Equal((1_000L, 20_000L), (BetOf(Sessions[1][0]).Coin, BetOf(Sessions[1][0]).TotalBet));
    }

    [Fact]
    public void Every_frame_pays_the_clusters_the_rules_read_from_its_grid_in_the_recorded_order()
    {
        var read = 0;
        foreach (var frame in Sessions.SelectMany(session => session))
        {
            var bet = BetOf(frame);
            var lines = TuThanThuClusters.Read(Grid(frame, "mx"));
            Assert.Equal(Strings(frame, "pl"), lines.Select(line => Pl(line, bet)));
            Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, bet.Pay(lines.Sum(line => (long)line.Coins)));
            read += lines.Count;
        }

        // 50 clusters over the 16 frames that pay: a reading that looked at nothing would pass with none.
        Assert.Equal(50, read);
    }

    [Fact]
    public void Every_tumble_keeps_what_is_left_in_order_at_the_bottom_and_fills_from_the_top()
    {
        var tumbles = 0;
        foreach (var session in Sessions)
        {
            for (var at = 1; at < session.Length; at++)
            {
                var before = Grid(session[at - 1], "mx");
                var lines = TuThanThuClusters.Read(before);
                if (lines.Count == 0)
                {
                    continue;
                }

                // The new cells are the reel's top ones; the rest is the old grid, fallen.
                var fallen = session[at]["mx0"] is null ? Grid(session[at], "mx") : Grid(session[at], "mx0");
                var dropped = Tumble.Drop(before, TuThanThuSymbols.Rows, TuThanThuGame.Taken(lines), (reel, row) => fallen[(reel * TuThanThuSymbols.Rows) + row]);
                Assert.Equal(fallen, dropped);
                tumbles++;
            }
        }

        Assert.Equal(16, tumbles);
    }

    [Fact]
    public void Each_guardian_acts_on_a_grid_with_no_cluster_as_its_rule_says()
    {
        var session = Sessions[1];
        var acted = new List<int>();
        var turns = 0;
        for (var at = 1; at < session.Length; at++)
        {
            var before = Grid(session[at - 1], "mx");
            var grid = Grid(session[at], "mx");
            var (feature, list) = Fr(session[at]);
            if (TuThanThuClusters.Read(before).Count > 0)
            {
                // A tumble: once Chu Tước has acted it turns the gems of what the tumble left.
                if (feature == 4)
                {
                    AssertTurned(Grid(session[at], "mx0"), grid);
                    turns++;
                }

                continue;
            }

            Assert.NotEqual(0, feature);
            acted.Add(feature);
            switch (feature)
            {
                case 1:
                    Assert.Equal("2, 3, 4, 5", list);
                    var gems = before.Select(TuThanThuSymbols.IsPlain).ToArray();
                    Assert.Equal(grid, Tumble.Drop(before, TuThanThuSymbols.Rows, gems, (reel, row) => grid[(reel * TuThanThuSymbols.Rows) + row]));
                    break;
                case 2:
                    Assert.Equal("6, 8, 16, 18", list);
                    var wilds = (short[])before.Clone();
                    foreach (var cell in TuThanThuGame.DragonCells)
                    {
                        wilds[cell] = TuThanThuSymbols.Wild;
                    }

                    Assert.Equal(wilds, grid);
                    break;
                case 3:
                    Assert.Equal(string.Join(", ", TuThanThuGame.TigerCells), list);
                    Assert.Single(TuThanThuGame.TigerCells.Select(cell => grid[cell]).Distinct());
                    Assert.Contains(grid[0], TuThanThuSymbols.Special);
                    Assert.All(Enumerable.Range(0, TuThanThuSymbols.Cells).Where(cell => cell % 2 == 1), cell => Assert.Equal(before[cell], grid[cell]));
                    break;
                default:
                    Assert.Equal("T, X, Y, Z, K", list);
                    Assert.Equal(grid, Grid(session[at], "mx0"));
                    AssertTurned(before, grid);
                    break;
            }
        }

        Assert.Equal([1, 2, 3, 4], acted);
        Assert.Equal(12, turns);
    }

    [Fact]
    public void The_rules_played_on_the_recorded_grids_tell_what_every_frame_tells()
    {
        foreach (var frames in Sessions)
        {
            var bet = BetOf(frames[0]);
            var session = TuThanThuGame.Starting(bet, null);
            long won = 0;
            for (var at = 0; at < frames.Length; at++)
            {
                var frame = frames[at];
                var grid = Grid(frame, "mx");
                IReadOnlyList<short>? before = frame["mx0"] is null ? null : Grid(frame, "mx0");
                Cc30SlotStep step;
                if (at == 0)
                {
                    step = TuThanThuGame.Played(bet, session, PlayCommand.NormalSpin, null, grid, 0, 0, OutcomeSource.Drawn);
                }
                else if (TuThanThuClusters.Read([.. session.Grid]).Count > 0)
                {
                    step = TuThanThuGame.Played(bet, session, PlayCommand.FreeSpin, before, grid, session.Ran, 0, OutcomeSource.Drawn);
                }
                else
                {
                    var guardian = Fr(frame).Feature;
                    step = TuThanThuGame.Played(bet, session, PlayCommand.FreeSpin, before, grid, guardian, guardian, OutcomeSource.Drawn);
                }

                var shown = TuThanThuGame.ReadShown(step.Shown);
                session = TuThanThuGame.Read(step.State);
                Assert.Equal(frame["wst"]?.GetValue<int>() ?? 0, session.Collected);
                Assert.Equal(frame["fRe"]?.GetValue<int>() ?? 0, shown.Remaining);
                Assert.Equal(frame["uf"]?.GetValue<int>() ?? 0, shown.Next);
                Assert.Equal(Fr(frame).Feature, shown.Feature);
                Assert.Equal(frame["isF"]!.GetValue<string>() == "T", step.Next is null);
                Assert.Equal(frame["jp"] is not null, step.Pop is not null);
                Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, step.Won);
                if (frame["wf"] is { } freed)
                {
                    Assert.Equal(freed.GetValue<int>(), shown.Freed);
                }

                if (frame["fa"] is { } free)
                {
                    Assert.Equal(free.GetValue<long>(), bet.Pay(session.FreeWonCoins));
                }

                // The whole session's win: every step's, and the pool its pop paid (the recording's trial pool of level 4).
                won += step.Won + (step.Pop is null ? 0 : (long)double.Parse(Strings(frame, "jp")[0].Split(';')[1], CultureInfo.InvariantCulture));
                Assert.Equal(frame["wat"]?.GetValue<long>() ?? 0, won);
            }
        }
    }

    /// <summary>Chu Tước turns each gem into one special symbol, the same for every cell of that gem, and leaves every other cell.</summary>
    private static void AssertTurned(short[] before, short[] after)
    {
        var into = new Dictionary<short, short>();
        for (var cell = 0; cell < before.Length; cell++)
        {
            if (TuThanThuSymbols.IsPlain(before[cell]))
            {
                Assert.Contains(after[cell], TuThanThuSymbols.Special);
                Assert.Equal(after[cell], into.TryAdd(before[cell], after[cell]) ? after[cell] : into[before[cell]]);
            }
            else
            {
                Assert.Equal(before[cell], after[cell]);
            }
        }

        Assert.DoesNotContain(after, TuThanThuSymbols.IsPlain);
    }

    private static CoinBet BetOf(JsonObject frame) => TuThanThuGame.Ladder.Of(frame["bId"]!.GetValue<string>())!.Value;

    private static short[] Grid(JsonObject frame, string key) => [.. frame[key]!.AsArray().Select(cell => TuThanThuSymbols.Parse(cell!.GetValue<string>()))];

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    private static (int Feature, string? List) Fr(JsonObject frame)
    {
        if (frame["fr"]?.GetValue<string>() is not { } fr)
        {
            return (0, null);
        }

        var at = fr.IndexOf(';', StringComparison.Ordinal);
        return (int.Parse(fr[..at], CultureInfo.InvariantCulture), fr[(at + 1)..]);
    }

    private static string Pl(TuThanThuCluster line, CoinBet bet) => string.Create(
        CultureInfo.InvariantCulture,
        $"{TuThanThuSymbols.Name(line.Symbol)};{string.Join(',', line.Cells)};{bet.Pay(line.Coins):0.00};{line.Size}");
}

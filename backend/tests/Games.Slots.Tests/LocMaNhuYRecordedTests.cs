using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;

namespace Games.Slots.Tests;

/// <summary>
/// The session the old server played for Lộc Mã Như Ý's tutorial (TutorialData9756VND.json = the client's
/// data/tutorial/9756_Data_Tutorial_VND.json: one session of 16 frames, bet "70", a paid spin of two Scatters, then free spins of walking
/// Horses up to the eighth that leaves and pops the GRAND; docs/HOP-DONG-LOC-MA-NHU-Y.md §4), played again by the rules from the grids and
/// bonus cells it recorded: every walk, drop, line, multiplier, hot prize, spin and point, and every amount, the same.
/// </summary>
public sealed class LocMaNhuYRecordedTests
{
    private const string Sha256 = "f30a9c9ae0d1657a6cb4d0c55ea6935fa755ae27ecf4d05e967330d23710926b";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9756VND.json"));

    private static readonly JsonObject[] Frames =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9756"]!["data"]!.AsObject())];

    // bId "70": a line bet of 5,000, 100,000 a spin.
    private static readonly CoinBet Bet = LocMaNhuYGame.Ladder.Of("70")!.Value;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(16, Frames.Length);
        Assert.Equal(Enumerable.Range(1, 16), Frames.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.Single(Frames.Select(frame => frame["id"]!.GetValue<string>()).Distinct());
        Assert.All(Frames, frame => Assert.Equal("70", frame["bId"]!.GetValue<string>()));
        Assert.Equal((5_000L, 100_000L), (Bet.Coin, Bet.TotalBet));
    }

    [Fact]
    public void Every_frame_is_what_the_rules_make_of_its_grid_and_bonus_cells()
    {
        var steps = Replay();
        long sessionWon = 0;
        for (var at = 0; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            var step = steps[at];
            var shown = LocMaNhuYGame.ReadShown(step.Shown);
            var play = shown.Play;
            var after = shown.After;
            sessionWon += step.Won + (step.Pop is null ? 0 : Seed + Contribution);

            Assert.Equal(Strings(frame["mx"]), (string[])[.. play.Matrix.Select(LocMaNhuYSymbols.Code)]);
            Assert.Equal(frame["mx0"] is { } before ? Strings(before) : null, play.Before?.Select(LocMaNhuYSymbols.Code).ToArray());
            Assert.Equal(Strings(frame["sSm"]), (string[])[LocMaNhuYSymbols.Code(play.Left), LocMaNhuYSymbols.Code(play.Right)]);
            Assert.Equal(frame["mWr"]!.AsArray().Select(node => node!.GetValue<int>()), LocMaNhuYSymbols.MultipliersOf(play.Matrix));
            Assert.Equal(frame["pl"] is { } pl ? Strings(pl).Order(StringComparer.Ordinal) : [], LinesOf(play).Order(StringComparer.Ordinal));
            Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, step.Won);
            Assert.Equal(frame["iCa"]?.GetValue<string>(), PrizeOf(play));
            Assert.Equal(frame["hpT"]?.GetValue<string>(), play.Drop is { } drop ? $"{LocMaNhuYSymbols.Code(drop.Symbol)}:{string.Join(',', drop.Cells)}" : null);
            Assert.Equal(frame["fg"]?.GetValue<int>() ?? 0, shown.FreeSpinsWon);
            Assert.Equal(frame["fRe"]?.GetValue<int>() ?? 0, after.Free!.Left);
            Assert.Equal(frame["fta"]!.GetValue<int>(), after.Free.Total);
            Assert.Equal(frame["jPr"]?.GetValue<int>() ?? 0, after.Free.Points);
            Assert.Equal(frame["wat"]?.GetValue<long>() ?? 0, sessionWon);
            Assert.Equal(frame["isF"]!.GetValue<string>() == "T", step.Next is null);
            Assert.Equal(frame["nm"]!.GetValue<int>(), step.Next is null ? 1 : 2);
            Assert.Equal(frame["jpAmt"] is not null, step.Pop is not null);
        }

        // The pop: the eighth Horse leaves at the last frame, which pays the level's GRAND alone (no line though three Js stand on lines 6,
        // 16 and 20) — 50,000,000 of its seed and the 1,000 the paid spin fed it — and ends the free game with its two new spins counted.
        var last = Frames[^1];
        Assert.Equal(Seed + Contribution, last["jpAmt"]!.GetValue<long>());
        Assert.Equal(["9756_7_GRAND;5.0001E7"], Strings(last["jp"]));
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), steps[^1].Pop);
        Assert.Equal(0, steps[^1].Won);
    }

    [Fact]
    public void The_paid_spin_carries_its_board_and_the_free_spins_carry_nothing()
    {
        var steps = Replay();
        var board = LocMaNhuYGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [Bet.BetLevel] = steps[0].Carry! }), Bet.BetLevel);
        Assert.Equal(Strings(Frames[0]["mx"]), (string[])[.. board.Matrix.Select(LocMaNhuYSymbols.Code)]);
        Assert.Equal((LocMaNhuYBonus.Scatter, LocMaNhuYBonus.Scatter), (board.Left, board.Right));
        Assert.All(steps.Skip(1), step => Assert.Null(step.Carry));
    }

    private static long Seed => LocMaNhuYGame.Pools.Seed(JackpotTier.Grand, Bet);

    private static long Contribution => LocMaNhuYGame.Pools.Contribution(JackpotTier.Grand, Bet);

    // The session as the rules settle each frame's recorded grid (mx0 when a Horse came, else mx), drop and bonus cells.
    private static List<Cc30SlotStep> Replay()
    {
        var steps = new List<Cc30SlotStep>();
        var first = Frames[0];
        var paid = LocMaNhuYGame.Settle(LocMaNhuYBoard.Starting, Grid(first), Drop(first), Left(first), Right(first), null);
        steps.Add(LocMaNhuYGame.PaidSpin(Bet, LocMaNhuYBoard.Starting, paid, OutcomeSource.Drawn, false));
        foreach (var frame in Frames.Skip(1))
        {
            var session = LocMaNhuYGame.Read(steps[^1].State);
            var free = session.Free!;
            var play = LocMaNhuYGame.Settle(free.Board, Grid(frame), Drop(frame), Left(frame), Right(frame), free.Points);
            steps.Add(LocMaNhuYGame.FreeSpun(Bet, session, play));
        }

        return steps;
    }

    private static LocMaNhuYSymbol[] Grid(JsonObject frame) => [.. Strings(frame["mx0"] ?? frame["mx"]).Select(LocMaNhuYSymbols.Of)];

    private static LocMaNhuYBonus Left(JsonObject frame) => LocMaNhuYSymbols.BonusOf(Strings(frame["sSm"])[0]);

    private static LocMaNhuYBonus Right(JsonObject frame) => LocMaNhuYSymbols.BonusOf(Strings(frame["sSm"])[1]);

    private static LocMaNhuYDrop? Drop(JsonObject frame)
    {
        if (frame["hpT"]?.GetValue<string>() is not { } drop)
        {
            return null;
        }

        var parts = drop.Split(':');
        return new LocMaNhuYDrop(LocMaNhuYSymbols.Of(parts[0]), [.. parts[1].Split(',').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))]);
    }

    // "<line>;<count>;<amount, four decimals>;<symbol>;<the paytable's rate>;<the multiplier>" (TD[4]: "9;5;750000.0000;6;30;5").
    private static IEnumerable<string> LinesOf(LocMaNhuYPlay play) =>
        LocMaNhuYSymbols.LinesOf(play.Matrix).Select(line => string.Create(
            CultureInfo.InvariantCulture,
            $"{line.Line};{line.Count};{Bet.Pay(line.Value):0.0000};{LocMaNhuYSymbols.Code((LocMaNhuYSymbol)line.Symbol)};{LocMaNhuYSymbols.PayOf((LocMaNhuYSymbol)line.Symbol, line.Count)};{LocMaNhuYSymbols.MultiplierOf(play.Matrix, line.Cells)}"))
            .Where(_ => play.LineCoins > 0);

    // "<Horses>;<their multipliers>;<amount, four decimals>" (TD[2]: "2;4,1;500000.0000").
    private static string? PrizeOf(LocMaNhuYPlay play) =>
        play.Prize.Count == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{play.Prize.Count};{string.Join(',', play.Prize)};{Bet.TotalBet * play.PrizeTimes:0.0000}");

    private static string[] Strings(JsonNode? node) => [.. node!.AsArray().Select(item => item!.GetValue<string>())];
}

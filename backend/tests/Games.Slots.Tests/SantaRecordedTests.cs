using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Santa;

namespace Games.Slots.Tests;

/// <summary>
/// The session the old server played for Santa's tutorial (TutorialData9780.json, the client's own file: one session of 13 frames, bet "40";
/// three Scatters open eight free spins, a win tumbles, Santas open gifts, two Elves make ×8, the sleigh's red-nosed reindeer pops the GRAND;
/// docs/HOP-DONG-SLOT-CC30-CASCADE.md §3.17), read again by the rules from the grids it recorded: every way win and its cells, every tumble,
/// every gift, every amount and count the frames tell.
/// </summary>
public sealed class SantaRecordedTests
{
    private const string Sha256 = "61951fa1d59719d968922d7d5e2545685111b5df13393b0d2a9958ad56427e15";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9780.json"));

    private static readonly JsonObject[] Frames =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9780"]!["data"]!.AsObject())];

    // bId "40": a coin of 500, 10,000 a spin.
    private static readonly CoinBet Bet = SantaGame.Ladder.Of("40")!.Value;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(13, Frames.Length);
        Assert.Equal(Enumerable.Range(1, 13), Frames.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.Single(Frames.Select(frame => frame["id"]!.GetValue<string>()).Distinct());
        Assert.Equal((500L, 10_000L), (Bet.Coin, Bet.TotalBet));
        Assert.Equal(100 * SantaGame.Ladder.Of("a0")!.Value.TotalBet, SantaGame.Ladder.Of("a1")!.Value.TotalBet);
    }

    [Fact]
    public void Every_frame_pays_the_ways_the_rules_read_from_its_grid_and_tells_their_cells()
    {
        var read = 0;
        foreach (var frame in Frames)
        {
            var lines = SantaLines.Read(Before(frame));
            Assert.Equal(Strings(frame, "pl").Order(StringComparer.Ordinal), lines.Select(Pl).Order(StringComparer.Ordinal));
            var cells = string.Join(',', lines.SelectMany(line => line.Cells).Distinct().Order());
            Assert.Equal(frame["tw"]?.GetValue<string>() ?? "", cells);
            Assert.Equal(frame["ctw"]?.GetValue<string>() ?? "", cells);
            read += lines.Count;
        }

        // Six way wins over the three frames that pay lines: a reading that looked at nothing would pass with none.
        Assert.Equal(6, read);
    }

    [Fact]
    public void Every_tumble_takes_the_wins_or_the_elves_away_and_fills_each_reel_from_the_top()
    {
        var tumbles = 0;
        for (var at = 1; at < Frames.Length; at++)
        {
            if (Frames[at - 1]["rRe"] is null)
            {
                continue;
            }

            var before = Grid(Frames[at - 1], "mx");
            var taken = SantaGame.TakenOf(before);
            var fallen = Before(Frames[at]);
            var dropped = Tumble.Drop<SantaCell>(before, SantaSymbols.Rows, taken, (reel, row) => fallen[(reel * SantaSymbols.Rows) + row]);
            Assert.Equal(fallen.Select(cell => cell.Symbol), dropped.Select(cell => cell.Symbol));
            Assert.Equal(8, Frames[at]["s"]!.GetValue<int>());
            tumbles++;
        }

        // v 4 after the first win, v 7 after the two Elves, v 11 and v 12 after two wins in a row.
        Assert.Equal(4, tumbles);
    }

    [Fact]
    public void Santa_opens_every_cell_of_his_reel_down_to_him_and_the_gifts_pay_their_coins_times_the_multiplying_reindeer()
    {
        var opened = 0;
        foreach (var frame in Frames.Where(frame => frame["iCF"] is not null))
        {
            var before = Before(frame);
            var after = Grid(frame, "mx");
            var cells = SantaGame.GiftCells(before);
            Assert.Equal(cells.Order(), Enumerable.Range(0, SantaSymbols.Cells).Where(cell => SantaSymbols.IsGift(after[cell].Symbol)));
            Assert.All(Enumerable.Range(0, SantaSymbols.Cells).Except(cells), cell => Assert.Equal(before[cell], after[cell]));
            Assert.Equal(frame["iFA"]!.GetValue<long>(), Bet.Pay(SantaGame.GiftCoinsOf(after)));
            opened++;
        }

        Assert.Equal(2, opened);
    }

    [Fact]
    public void The_rules_played_on_the_recorded_grids_tell_what_every_frame_tells()
    {
        var session = SantaGame.Starting(Bet, false);
        long won = 0;
        for (var at = 0; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            var command = at == 0 ? PlayCommand.NormalSpin : frame["s"]!.GetValue<int>() == 8 ? PlayCommand.Respin : PlayCommand.FreeSpin;
            var sleigh = Positions(frame, "sMP", ':');
            if (command == PlayCommand.FreeSpin)
            {
                session = SantaGame.Begun(session, sleigh.Count > 0);
            }

            var grid = Before(frame);
            IReadOnlyList<SantaCell>? gifts = frame["rRe"] is null ? [.. SantaGame.GiftCells(grid).Select(cell => Grid(frame, "mx")[cell])] : null;
            var step = SantaGame.Played(Bet, session, command, grid, sleigh, gifts, null);
            var shown = SantaGame.ReadShown(step.Shown);
            session = SantaGame.Read(step.State);
            var where = $"v {at + 1}";

            Assert.True(frame["rRe"] is not null == shown.Removes, where);
            Assert.True((frame["fRe"]?.GetValue<int>() ?? 0) == (session.Free?.Left ?? 0), where);
            Assert.True(frame["fta"]?.GetValue<int>() == session.Free?.Total, where);
            Assert.True((frame["fg"]?.GetValue<int>() ?? 0) == shown.FreeSpinsWon, where);
            Assert.True((frame["cfa"] ?? frame["cna"])?.GetValue<long>() is var spin && (spin ?? 0) == Bet.Pay(shown.SpinCoins), $"{where}: spin {Bet.Pay(shown.SpinCoins)}");
            Assert.True((frame["wa"]?.GetValue<long>() ?? 0) == step.Won, $"{where}: wa {step.Won}");
            Assert.True((frame["eMF"]?.GetValue<int>() ?? 0) == (session.Free?.Elf ?? 0), where);
            Assert.True((frame["rta"]?.GetValue<int>() ?? 0) == session.Removals, where);
            Assert.True(frame["jp"] is not null == step.Pop is not null, where);
            var big = !shown.Removes && Bet.Pay(shown.SpinCoins) >= 20 * Bet.TotalBet;
            Assert.True(frame["bwa"] is not null == big, where);
            Assert.True(frame["isF"]!.GetValue<string>() == "T" == step.Next is null, where);

            // The whole session's win: every step's, and the pool its pop paid (the recording's trial pool of level 4).
            won += step.Won + (step.Pop is null ? 0 : (long)double.Parse(Strings(frame, "jp")[0].Split(';')[1], CultureInfo.InvariantCulture));
            Assert.True((frame["wat"]?.GetValue<long>() ?? 0) == won, $"{where}: wat {won}");
        }
    }

    // The grid before the spin's gifts opened: mx0N / mx0F on a spin's last step, mx at the others.
    private static SantaCell[] Before(JsonObject frame) => Grid(frame, frame["mx0F"] is not null ? "mx0F" : frame["mx0N"] is not null ? "mx0N" : "mx");

    /// <summary>A recorded grid with what its cells carry: an Elf its multiplier (eMP), a gift its coins (iC) or its multiplier (mul).</summary>
    private static SantaCell[] Grid(JsonObject frame, string key)
    {
        var free = frame["s"]!.GetValue<int>() != 1;
        var elves = Pairs(frame, free ? "eMPF" : "eMPN");
        var coins = Pairs(frame, free ? "iCF" : "iCN");
        var times = Pairs(frame, free ? "mulF" : "mulN");
        return
        [
            .. frame[key]!.AsArray().Select((name, cell) => SantaSymbols.Parse(name!.GetValue<string>()) switch
            {
                SantaSymbols.Elf => new SantaCell(SantaSymbols.Elf, (int)elves[cell]),
                SantaSymbols.Coin => new SantaCell(SantaSymbols.Coin, (int)(coins[cell] / Bet.Coin)),
                SantaSymbols.Reindeer when times.TryGetValue(cell, out var by) => new SantaCell(SantaSymbols.Multiplier, (int)by),
                SantaSymbols.Reindeer when key == "mx" && coins.ContainsKey(cell) => new SantaCell(SantaSymbols.Reindeer, (int)(coins[cell] / Bet.Coin)),
                var symbol => new SantaCell(symbol),
            }),
        ];
    }

    // "cell:value,…" (eMPF "6:3,13:5"; iCF "4:100000.0000,…"; mulF "14:5").
    private static Dictionary<int, decimal> Pairs(JsonObject frame, string key) =>
        frame[key]?.GetValue<string>() is { Length: > 0 } text
            ? text.Split(',').ToDictionary(pair => int.Parse(pair.Split(':')[0], CultureInfo.InvariantCulture), pair => decimal.Parse(pair.Split(':')[1], CultureInfo.InvariantCulture))
            : [];

    private static List<int> Positions(JsonObject frame, string key, char by) =>
        frame[key]?.GetValue<string>() is { Length: > 0 } text ? [.. text.Split(by).Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))] : [];

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    // "<symbol>;<amount, four decimals>;<reels>;<ways>;<coins a way>;<multiplier>" (the recording's "2;10000.0000;3;1;20;1.0").
    private static string Pl(SantaLine line) => string.Create(
        CultureInfo.InvariantCulture,
        $"{SantaSymbols.Name(line.Symbol)};{Bet.Pay(line.Coins):0.0000};{line.Reels};{line.Ways};{line.Pay};1.0");
}

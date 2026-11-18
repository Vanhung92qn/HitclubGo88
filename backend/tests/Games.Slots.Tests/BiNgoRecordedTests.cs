using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The session the old server played for Bí Ngô's tutorial (TutorialData9801.json, the client's own file: one session of 14 frames,
/// bet "70", a paid spin whose two "A-1" push the moon from 2 to 4, then eight free spins that become sixteen and end in the GRAND;
/// docs/HOP-DONG-SLOT-CC30-RESPIN.md §2), read again by the rules from the grids it recorded: every line, every turn, every count
/// of the free game and every amount, the same.
/// </summary>
public sealed class BiNgoRecordedTests
{
    private const string Sha256 = "28f214ddebd40653d73f8f9a35bec2e460e9739d557c145c76495de053b07186";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9801.json"));

    private static readonly JsonObject[] Frames =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9801"]!["data"]!.AsObject())];

    // bId "70": a line bet of 10,000, 150,000 a spin.
    private static readonly CoinBet Bet = BiNgoGame.Ladder.Of("70")!.Value;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(14, Frames.Length);
        Assert.Equal(Enumerable.Range(1, 14), Frames.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.Single(Frames.Select(frame => frame["id"]!.GetValue<string>()).Distinct());
        Assert.All(Frames, frame => Assert.Equal("70", frame["bId"]!.GetValue<string>()));
        Assert.Equal((10_000L, 150_000L), (Bet.Coin, Bet.TotalBet));
    }

    [Fact]
    public void Every_frame_pays_the_lines_the_rules_read_from_its_grid()
    {
        var read = 0;
        foreach (var frame in Frames.Where(frame => frame["jpAmt"] is null))
        {
            var lines = BiNgoSpin.LinesOf(Grid(frame, "mx"));
            Assert.Equal(Strings(frame, "pl"), lines.Select(Pl));
            Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, Bet.Pay(lines.Sum(line => line.Coins)));
            read += lines.Count;
        }

        // 82 lines over the seven frames that pay: a reading that looked at nothing would pass with none.
        Assert.Equal(82, read);
    }

    /// <summary>
    /// The cells turned are the rules' to the cell. Which Wild is told as a turned cell's source (<c>sRw</c>, which the client only
    /// animates from) follows no order the recording shows: v 8 tells cell 4 turned by Wild 7, not Wild 1; v 11 cell 12 by 13, not 9;
    /// v 13 cell 5 by 4, not 2 or 8. The rules tell the lowest Wild beside it; each recorded source is one of the Wilds beside its cell.
    /// </summary>
    [Fact]
    public void A_wild_turns_the_high_symbols_beside_it_once_and_in_the_free_game_all_of_them()
    {
        var turned = 0;
        for (var at = 1; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            var before = frame["mx0"] is null ? Grid(frame, "mx") : Grid(frame, "mx0");
            var spin = BiNgoSpin.Read(before, Grid(frame, "mx"), WildsOf(at == 1 ? null : Grid(Frames[at - 1], "mx")), lines: frame["jpAmt"] is null);
            var recorded = Spreads(frame["sRw"]?.GetValue<string>());
            Assert.Equal(recorded.SelectMany(spread => spread.Cells).Order(), spin.Spreads.SelectMany(spread => spread.Cells).Order());
            Assert.All(recorded, spread => Assert.All(spread.Cells, cell => Assert.Contains(spread.Source, BiNgoSymbols.Beside(cell).Where(next => before[next].IsWild))));

            // The free game turns every high symbol beside a Wild of the grid as drawn — none is left, none turned twice.
            int[] beside = [.. Enumerable.Range(0, BiNgoSymbols.Cells).Where(cell => before[cell].IsHigh && BiNgoSymbols.Beside(cell).Any(next => before[next].IsWild))];
            Assert.Equal(beside, spin.Spreads.SelectMany(spread => spread.Cells).Order());
            turned += beside.Length;
        }

        // v 4: 1, 9, 11, 13 · v 7: 2 · v 8: 4 · v 11: 3, 12 · v 13: 5 · v 14: 6 — three of them with a multiplier (11, 2, 3).
        Assert.Equal(10, turned);
    }

    [Fact]
    public void The_paid_spin_pushes_the_moon_from_2_to_4_and_opens_eight_free_spins_its_level_back_at_0()
    {
        var paid = Frames[0];
        var spin = BiNgoSpin.Read(Grid(paid, "mx"), Grid(paid, "mx"), held: 0);
        var step = BiNgoGame.PaidGame(Bet, PlayCommand.NormalSpin, moon: 2, spin, OutcomeSource.Drawn, orderWaits: false, jackpot: false, new Xoshiro(429));
        var shown = BiNgoGame.ReadShown(step.Shown);

        Assert.Equal(2, spin.Pushes);                                                              // "A-1", "A-1"
        Assert.Equal(0, step.Won);                                                                 // no pl, no wa
        Assert.Equal(PlayCommand.FreeSpin, step.Next);                                             // isF "F", s 2 next
        Assert.Equal(paid["fg"]!.GetValue<int>(), shown.FreeSpinsWon);                            // fg 8
        Assert.Equal((paid["fRe"]!.GetValue<int>(), paid["fta"]!.GetValue<int>()), (shown.After.Free!.Left, shown.After.Free.Total));
        Assert.Equal(paid["tFp"]!.GetValue<int>(), shown.After.Moon);                              // tFp 4
        Assert.Equal(new BiNgoCarry(0), BiNgoGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [7] = step.Carry! }), 7));
        Assert.Null(step.Pop);
    }

    [Fact]
    public void The_free_game_plays_spin_for_spin_as_recorded_and_its_full_grid_pops_the_grand()
    {
        var paid = Frames[0];
        var opened = BiNgoGame.PaidGame(
            Bet, PlayCommand.NormalSpin, 2, BiNgoSpin.Read(Grid(paid, "mx"), Grid(paid, "mx"), 0), OutcomeSource.Drawn, false, false, new Xoshiro(429));
        var session = BiNgoGame.Read(opened.State);
        long paidOut = 0;
        for (var at = 1; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            var held = session.Free!.Matrix;

            // The Wilds of the spin before stay where they were, as they were.
            Assert.All(Enumerable.Range(0, BiNgoSymbols.Cells).Where(cell => held[cell].IsWild), cell => Assert.Equal(held[cell], Grid(frame, "mx")[cell]));

            var full = frame["jpAmt"] is not null;
            var spin = BiNgoSpin.Read(frame["mx0"] is null ? Grid(frame, "mx") : Grid(frame, "mx0"), Grid(frame, "mx"), WildsOf(held), lines: !full);
            var step = BiNgoGame.FreeSpun(Bet, session, spin);
            var shown = BiNgoGame.ReadShown(step.Shown);
            session = shown.After;

            Assert.Equal(frame["wa"]?.GetValue<long>() ?? 0, step.Won);
            Assert.Equal(frame["fg"]?.GetValue<int>() ?? 0, shown.FreeSpinsWon);
            Assert.Equal(frame["nFRi"]?.GetValue<string>() ?? string.Empty, string.Join(',', shown.FullReels));
            Assert.Equal(frame["fRe"]?.GetValue<int>() ?? 0, session.Free!.Left);
            Assert.Equal(frame["fta"]!.GetValue<int>(), session.Free.Total);
            Assert.Equal(frame["fa"]?.GetValue<long>() ?? 0, Bet.Pay(session.Free.WonCoins));
            Assert.Equal(full, shown.Jackpot);
            Assert.Equal(full ? new JackpotPop(JackpotTier.Grand, 0) : null, step.Pop);
            Assert.Equal(full ? null : PlayCommand.FreeSpin, step.Next);

            paidOut += step.Won + (full ? frame["jpAmt"]!.GetValue<long>() : 0);
            Assert.Equal(frame["wat"]?.GetValue<long>() ?? 0, paidOut);
        }

        // v 14: 15 Wilds, the GRAND of level 7 — its seed of 100,000,000 and the 1,500 the paid spin fed it — and the game is over.
        Assert.Equal(BiNgoPhase.Finished, session.Phase);
        Assert.Equal(13, session.Free!.Played);
        Assert.Equal(100_000_000, BiNgoGame.Pools.Seed(JackpotTier.Grand, Bet));
        Assert.Equal(1_500, BiNgoGame.Pools.Contribution(JackpotTier.Grand, Bet));
        Assert.Equal(207_161_500, paidOut);
    }

    private static BiNgoCell[] Grid(JsonObject frame, string key) => [.. Strings(frame, key).Select(BiNgoCell.Parse)];

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    private static int WildsOf(IReadOnlyList<BiNgoCell>? grid) => grid?.Count(cell => cell.IsWild) ?? 0;

    private static string Pl(BiNgoLine line) => string.Create(
        CultureInfo.InvariantCulture, $"{line.Line};{line.Count};{Bet.Pay(line.Coins):0.0000};{BiNgoSymbols.Code(line.Symbol)};{line.Multiplier}");

    private static BiNgoSpread[] Spreads(string? srw) => srw is null
        ? []
        : [.. srw.Split(';').Select(part => part.Split(':')).Select(part => new BiNgoSpread(int.Parse(part[0], CultureInfo.InvariantCulture), [.. part[1].Split(',').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))]))];
}

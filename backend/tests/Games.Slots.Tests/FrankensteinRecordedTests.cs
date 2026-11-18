using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;

namespace Games.Slots.Tests;

/// <summary>
/// The session the old server played for Frankenstein's tutorial (TutorialData9765.json, the client's own file: one session of 18
/// frames, bet "40", a paid spin of a whole Mega pin, then ten free spins with three chains of respins — one ending on 7 pins, one
/// filling the grid for the GRAND, one ending on 10; docs/HOP-DONG-SLOT-CC30-RESPIN.md §3.8), played again by the rules from the grids
/// it recorded: every line, every pin, every respin and every amount, the same.
/// </summary>
public sealed class FrankensteinRecordedTests
{
    private const string Sha256 = "537858f276d258b6d31a014a5dab50c2c8336718966d3a6d5e75909a90adbb7d";

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TutorialData9765.json"));

    private static readonly JsonObject[] Frames =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9765"]!["data"]!.AsObject())];

    // bId "40": a line bet of 500, 10,000 a spin.
    private static readonly CoinBet Bet = FrankensteinGame.Ladder.Of("40")!.Value;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(18, Frames.Length);
        Assert.Equal(Enumerable.Range(1, 18), Frames.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.Single(Frames.Select(frame => frame["id"]!.GetValue<string>()).Distinct());
        Assert.All(Frames, frame => Assert.Equal("40", frame["bId"]!.GetValue<string>()));
        Assert.Equal((500L, 10_000L), (Bet.Coin, Bet.TotalBet));
    }

    [Fact]
    public void Every_spin_pays_the_lines_the_rules_read_from_its_grid_and_a_respin_none()
    {
        var read = 0;
        foreach (var frame in Frames)
        {
            var lines = FrankensteinSymbols.LinesOf(Grid(frame));
            if (frame["s"]!.GetValue<int>() == 8)
            {
                // A respin pays no line (FK2): the recording's seven respins carry none — their first reel all pins, as it happens.
                Assert.Null(frame["pl"]);
                continue;
            }

            Assert.Equal(Strings(frame, "pl"), lines.Select(Pl));
            read += lines.Count;
        }

        // 28 lines over the five spins that pay: a reading that looked at nothing would pass with none.
        Assert.Equal(28, read);
    }

    [Fact]
    public void The_paid_spin_shows_its_mega_pin_as_the_recording_tells_it()
    {
        var first = Frames[0];
        var mega = Assert.Single(FrankensteinMega.WholePlaces, place => place.ToString() == Assert.Single(Strings(first, "fBi")));
        Assert.Equal(new FrankensteinMega(2, 1, true), mega);
        var grid = Grid(first);
        Assert.Equal(Enumerable.Range(0, 15).Where(cell => grid[cell] == FrankensteinSymbol.MegaPin), mega.Cells);
        Assert.Equal(5, FrankensteinSymbols.PinsOf(grid));
    }

    /// <summary>
    /// The session again, step by step, through the rules' own steps from each recorded grid: the command the frame before asked for,
    /// what it paid, the free spins, the respins given and the cells each draws again, the instant cash of its pins, the GRAND.
    /// </summary>
    [Fact]
    public void The_rules_play_the_recorded_session_again_to_the_last_coin()
    {
        var first = Frames[0];
        var step = FrankensteinGame.PaidSpin(Bet, Grid(first), Megas(first), OutcomeSource.Drawn, null);
        long sessionWon = 0;
        var pool = FrankensteinGame.Pools.Seed(JackpotTier.Grand, Bet) + FrankensteinGame.Pools.Contribution(JackpotTier.Grand, Bet);
        Assert.Equal(7_500_100, pool);
        for (var at = 0; at < Frames.Length; at++)
        {
            var frame = Frames[at];
            if (at > 0)
            {
                var session = FrankensteinGame.Read(step.State);
                step = Command(Frames[at - 1]) switch
                {
                    PlayCommand.FreeSpin => FrankensteinGame.FreeSpun(Bet, session, Grid(frame), jackpotChain: false),
                    PlayCommand.Respin => FrankensteinGame.Respun(Bet, session, Grid(frame)),
                    _ => throw new InvalidOperationException($"v {at + 1} follows a frame that asked for nothing."),
                };
            }

            var shown = FrankensteinGame.ReadShown(step.Shown);
            var after = shown.After;
            var label = $"v {at + 1}";
            Assert.True(Command(frame) == step.Next, label);
            Assert.True(Long(frame, "wa") == step.Won, label);
            Assert.True(Long(frame, "icAmt") == Bet.Pay(shown.CashCoins), label);
            Assert.True((frame["jp"] is not null) == (step.Pop is not null), label);
            sessionWon += step.Won + (step.Pop is null ? 0 : pool);
            Assert.True(Long(frame, "wat") == sessionWon, label);
            Assert.True(Long(frame, "jpAmt") == (step.Pop is null ? 0 : pool), label);
            if (step.Pop is not null)
            {
                Assert.Equal($"9765_4_GRAND;{pool}.0", Assert.Single(Strings(frame, "jp")));
            }

            var free = after.Free!;
            Assert.True(Long(frame, "fRe") == free.Left, label);
            Assert.True(Long(frame, "fta") == free.Total, label);
            Assert.True(Long(frame, "fa") == Bet.Pay(free.WonCoins), label);
            Assert.True(Long(frame, "cfa") == (at == 0 ? 0 : Bet.Pay(free.SpinCoins)), label);
            Assert.True(Long(frame, "rta") == after.Respins, label);
            Assert.True(Long(frame, "rRe") == (after.Phase == FrankensteinPhase.Respin ? 1 : 0), label);
            Assert.Equal(after.Phase == FrankensteinPhase.Respin ? FrankensteinSymbols.RespunOf(after.Matrix) : [], Numbers(frame, "rSi"));
            Assert.Equal(shown.Respun, Numbers(frame, "nIr"));
            Assert.True((frame["isF"]!.GetValue<string>() == "T") == (step.Next is null), label);
        }

        Assert.Equal(8_408_100, sessionWon);
        Assert.Equal(3, Frames.Count(frame => frame["icAmt"] is not null || frame["jp"] is not null));
    }

    [Fact]
    public void A_free_spin_respins_on_five_mini_pins_and_its_chain_ends_on_the_pins_it_brought()
    {
        // TD[3]: five pins hold the grid; TD[6]: four do not; TD[5]: seven pins and none new pay ×10; TD[16]: ten pay ×50.
        Assert.Equal(5, FrankensteinSymbols.MiniPinsOf(Grid(Frames[3])));
        Assert.Equal(4, FrankensteinSymbols.MiniPinsOf(Grid(Frames[6])));
        Assert.Equal(100_000, Bet.Pay(FrankensteinGame.CashCoins(FrankensteinSymbols.MiniPinsOf(Grid(Frames[5])))));
        Assert.Equal(500_000, Bet.Pay(FrankensteinGame.CashCoins(FrankensteinSymbols.MiniPinsOf(Grid(Frames[16])))));
        Assert.Equal(15, FrankensteinSymbols.MiniPinsOf(Grid(Frames[12])));
    }

    private static PlayCommand? Command(JsonObject frame) => frame["nm"]!.GetValue<int>() switch
    {
        1 => null,
        2 => PlayCommand.FreeSpin,
        8 => PlayCommand.Respin,
        var mode => throw new InvalidOperationException($"No next mode {mode}."),
    };

    private static FrankensteinSymbol[] Grid(JsonObject frame) => [.. Strings(frame, "mx").Select(FrankensteinSymbols.Of)];

    private static FrankensteinMega[] Megas(JsonObject frame) =>
        [.. Strings(frame, "fBi").Select(text => FrankensteinMega.WholePlaces.Single(place => place.ToString() == text))];

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    private static int[] Numbers(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<int>())] : [];

    private static long Long(JsonObject frame, string key) => frame[key]?.GetValue<long>() ?? 0;

    private static string Pl(LinePay line) => string.Create(
        CultureInfo.InvariantCulture, $"{line.Line};{line.Count};{Bet.Pay(line.Value)}.0000;{FrankensteinSymbols.Code((FrankensteinSymbol)line.Symbol)}");
}

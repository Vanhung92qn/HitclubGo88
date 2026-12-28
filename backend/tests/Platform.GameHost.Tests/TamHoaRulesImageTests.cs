using System.Globalization;
using System.Text.Json;
using Games.TamHoa;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa 602's remote FAQ page (docs/cong/go88/HOP-DONG-TAM-HOA.md §10): its text and numbers live in tools/faq-images/tamhoa.json,
/// tools/faq-images/render.mjs draws them. Here: every number in it is what the code does, the gates are named with the colours they have,
/// and what it says of a jackpot is so in every round. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class TamHoaRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("tamhoa");

    [Fact]
    public void Every_number_in_the_image_is_what_the_code_does()
    {
        var stake = Number("exampleStake");
        var mine = Number("stakeExample");
        var shares = JackpotShares.Split(
            Number("jackpotExample"), [new JackpotStake(1, "me", mine, Wallet: true), new JackpotStake(2, "others", Number("gateExample") - mine)]);
        var (seed, contribution) = PoolRow();

        var pinned = new Dictionary<string, long>
        {
            ["gates"] = Wheel.Gates,
            ["betSeconds"] = (long)RoundSchedule.Game.Closes.TotalSeconds,
            ["winHundredths"] = Paytable.WinPercent,
            ["exampleStake"] = stake,
            ["exampleReturn"] = RoundRules.ReturnOf(new PlacedBet(1, Wheel.First, stake), Wheel.First),
            ["leastStake"] = BetAdmission.LeastStake,
            ["mostPerGate"] = BetAdmission.MostPerGate,
            ["contributionBasisPoints"] = contribution,
            ["seed"] = seed,
            ["reels"] = JackpotReels.Count,
            ["jackpotExample"] = Number("jackpotExample"),
            ["gateExample"] = Number("gateExample"),
            ["stakeExample"] = mine,
            ["shareExample"] = shares.Single(share => share.Wallet).Won,
        };

        // Every number of the manifest, and only those: one added to the image without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    /// <summary>The three gates by the client's own names and colours, in its own order: 1 red Ngô, 2 green Thục, 3 blue Ngụy (<see cref="Wheel"/>).</summary>
    [Fact]
    public void The_gates_are_named_in_their_order_with_their_colours()
    {
        Assert.Equal([1, 2, 3], Wheel.All);
        Assert.Contains("__Ngô__ (đỏ), __Thục__ (xanh lá), __Ngụy__ (xanh dương)", Lines("play")[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The page says four reels on the winning gate's coin is a jackpot, and it is so both ways: a pop shows them, and a fair round never
    /// does (<see cref="JackpotReels.Draw"/> draws again while the four agree) — asked of every source that first offers four alike.
    /// </summary>
    [Fact]
    public void What_the_page_says_of_a_jackpot_is_so_in_every_round()
    {
        Assert.Equal("${reels} ô quay hũ cùng ra đồng xu của cửa thắng thì nổ hũ.", Lines("pool")[0]);
        Assert.All(Wheel.All, gate => Assert.Equal([gate, gate, gate, gate], JackpotReels.Jackpot(gate).Symbols));
        for (var symbol = 0; symbol < JackpotReels.SymbolCount; symbol++)
        {
            var source = new Scripted([symbol, symbol, symbol, symbol, 0, 1, 2, 3]);
            Assert.Equal([1, 2, 3, 4], JackpotReels.Draw(source).Symbols);
            Assert.Equal(0, source.Left);
        }
    }

    private static string[] Lines(string section) =>
        [.. Manifest.GetProperty("sections").GetProperty(section).GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("text").GetString()!)];

    /// <summary>The row V790 made of 602's pool: <c>VALUES (602, amount, seed, contribution_bps, ...)</c>.</summary>
    private static (long Seed, long Contribution) PoolRow()
    {
        var sql = File.ReadAllLines(Path.Combine(FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V790_tamhoa.sql"));
        const string Pool = "INSERT INTO game.jackpot_pool ";
        var line = sql.Single(l => l.StartsWith(Pool, StringComparison.Ordinal));
        var row = line[(line.IndexOf("VALUES (602,", StringComparison.Ordinal) + "VALUES (".Length)..].Split(',', StringSplitOptions.TrimEntries);
        return (long.Parse(row[2], CultureInfo.InvariantCulture), long.Parse(row[3], CultureInfo.InvariantCulture));
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);

    /// <summary>Hands out what it is given, in order.</summary>
    private sealed class Scripted(IEnumerable<int> values) : IRandomSource
    {
        private readonly Queue<int> _values = new(values);

        public int Left => _values.Count;

        public int NextBelow(int exclusiveMax) => _values.Dequeue();
    }
}

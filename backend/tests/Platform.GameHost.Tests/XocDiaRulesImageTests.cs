using System.Globalization;
using System.Text.Json;
using Games.XocDia;
using Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa 2009's remote FAQ pages (docs/cong/go88/HOP-DONG-XOC-DIA.md §20): their text and numbers live in tools/faq-images/xocdia.json,
/// tools/faq-images/render.mjs draws them. Here: every number in them is what the code does, each gate's card shows the coins it wins on
/// and what it pays, and the example is a true commitment. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class XocDiaRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("xocdia");

    /// <summary>The five gates of one figure each, by the name their button has.</summary>
    private static readonly Dictionary<string, Gate> Cards = new(StringComparer.Ordinal)
    {
        ["3 Đỏ"] = Gate.ThreeRed, ["3 Trắng"] = Gate.ThreeWhite, ["Sấp Đôi"] = Gate.DoublePair, ["4 Đỏ"] = Gate.FourRed, ["4 Trắng"] = Gate.FourWhite,
    };

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        var options = XocDiaSevenGatesOptions.For(XocDiaSevenGatesHosting.Version);
        var stake = Number("exampleStake");
        var even = RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.Even, stake)], new Coins(CoinFace.Red, CoinFace.Red, CoinFace.White, CoinFace.White));
        var mine = Number("stakeExample");
        var shares = JackpotShares.Split(
            Number("jackpotExample"), [new JackpotStake(1, "me", mine, Wallet: true), new JackpotStake(2, "others", Number("gateExample") - mine)]);
        // What the house keeps of 10,000 on Chẵn over the sixteen equal rolls of four coins, eight of them even.
        var fee = Paytable.BasisPointScale - (Paytable.WinningReturnBasisPoints(Gate.Even) * 8 / 16);

        var pinned = new Dictionary<string, long>
        {
            ["coins"] = Gates.MaxWhiteCount,
            ["gates"] = options.GateCount,
            ["evenOddBasisPoints"] = Paytable.WinningReturnBasisPoints(Gate.Even),
            ["threeBasisPoints"] = Paytable.WinningReturnBasisPoints(Gate.ThreeRed),
            ["doublePairBasisPoints"] = Paytable.WinningReturnBasisPoints(Gate.DoublePair),
            ["fourBasisPoints"] = Paytable.WinningReturnBasisPoints(Gate.FourRed),
            ["feeBasisPoints"] = fee,
            ["exampleStake"] = stake,
            ["exampleReturn"] = even.TotalReturned,
            ["houseStake"] = options.Tables.Where(t => t.IsHouseRoom).Select(t => t.MinimumStake).Distinct().Single(),
            ["keyLength"] = Commitment.KeyLength,
            ["md5Length"] = Commitment.Md5Of(new Coins(CoinFace.Red, CoinFace.Red, CoinFace.Red, CoinFace.Red), new string('0', Commitment.KeyLength)).Length,
            ["contributionBasisPoints"] = PoolRow().Contribution,
            ["seed"] = PoolRow().Seed,
            ["cells"] = XocDiaSevenGatesSlot.Cells,
            ["popsAt"] = XocDiaSevenGatesSlot.PopsAt,
            ["jackpotExample"] = Number("jackpotExample"),
            ["gateExample"] = Number("gateExample"),
            ["stakeExample"] = mine,
            ["shareExample"] = shares.Single(s => s.Wallet).Won,
        };

        // Every number of the manifest, and only those: one added to the images without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));

        // The three rooms the MD5 page names are those that show it.
        Assert.Equal(
            [XocDiaSevenGatesHouse.Tiger, XocDiaSevenGatesHouse.Lion, XocDiaSevenGatesHouse.Phoenix],
            Enum.GetValues<XocDiaSevenGatesHouse>().Where(house => options.Of(XocDiaSevenGatesWire.RoomOf(house)).Md5Shown));
    }

    [Fact]
    public void Each_card_shows_the_coins_its_gate_wins_on_and_what_it_pays()
    {
        var pays = CardsOf("gates");
        Assert.Equal(Cards.Keys.Order(StringComparer.Ordinal), pays.Select(card => card.Name).Order(StringComparer.Ordinal));
        Assert.All(pays, card =>
        {
            var gate = Cards[card.Name];
            Assert.True(Gates.Wins(gate, card.Whites), card.Name);
            var number = card.Lines[^1].TrimStart('*', 'x', '$', '{').Split('|')[0];
            Assert.Equal(Paytable.WinningReturnBasisPoints(gate), Number(number));
        });

        // The jackpot's gates: the bowl's own, one a figure.
        var pops = CardsOf("pops");
        Assert.Equal(Enumerable.Range(0, XocDiaSevenGatesSlot.Figures), pops.Select(card => card.Whites));
        Assert.All(pops, card => Assert.Equal(XocDiaSevenGatesSlot.GateOf(card.Whites), Cards[card.Name]));
    }

    [Fact]
    public void The_example_is_a_commitment_to_its_own_coins_and_key()
    {
        var example = Manifest.GetProperty("example");
        var faces = example.GetProperty("coins").EnumerateArray().Select(c => (CoinFace)c.GetInt32()).ToArray();
        var key = example.GetProperty("key").GetString()!;
        var coins = new Coins(faces[0], faces[1], faces[2], faces[3]);

        Assert.True(Commitment.IsKey(key));
        Assert.Equal(Commitment.RevealOf(coins, key), example.GetProperty("rs").GetString());
        Assert.Equal(Commitment.Md5Of(coins, key), example.GetProperty("md5").GetString());
        // "3 Đỏ 1 Trắng", as the line above it says.
        Assert.Equal(1, coins.WhiteCount);
    }

    private static List<(int Whites, string Name, string[] Lines)> CardsOf(string section)
    {
        var text = Manifest.GetProperty("sections").GetProperty(section).GetProperty("lines").EnumerateArray()
            .Single(line => line.TryGetProperty("kind", out var kind) && kind.GetString() == "cards").GetProperty("text").GetString()!;
        return [.. text.Split('\n').Select(card => card.Split(" | ")).Select(parts =>
        {
            Assert.Equal(Gates.MaxWhiteCount, parts[0].Length);
            return (parts[0].Count(coin => coin == 'T'), parts[1].Trim('_'), parts[2..]);
        })];
    }

    /// <summary>The row V803 made of 2009's pool: <c>VALUES (2009, amount, seed, contribution_bps, ...)</c>.</summary>
    private static (long Seed, long Contribution) PoolRow()
    {
        var sql = File.ReadAllLines(Path.Combine(
            FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V803_xocdia_seven_gates_jackpot.sql"));
        var row = sql.Single(line => line.StartsWith("VALUES (2009,", StringComparison.Ordinal))["VALUES (".Length..].Split(',', StringSplitOptions.TrimEntries);
        return (long.Parse(row[2], CultureInfo.InvariantCulture), long.Parse(row[3], CultureInfo.InvariantCulture));
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

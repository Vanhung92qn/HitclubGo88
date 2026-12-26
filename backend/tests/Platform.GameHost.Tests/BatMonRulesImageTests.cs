using System.Globalization;
using System.Text.Json;
using Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn 601's remote FAQ pages (docs/cong/go88/HOP-DONG-BAT-MON.md §1): their text and numbers live in tools/faq-images/batmon.json,
/// tools/faq-images/render.mjs draws them. Here: every number in them is what the code does, and each card shows as many wheels on the
/// gate as it says and what they pay. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class BatMonRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("batmon");

    /// <summary>No X2 cell on gate 0, the bettor's.</summary>
    private static readonly BonusCells Elsewhere = BonusCells.Of([7, 7, 7, 7]);

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        var stake = Number("exampleStake");
        var mine = Number("stakeExample");
        var shares = JackpotShares.Split(
            Number("jackpotExample"), [new JackpotStake(1, "me", mine, Wallet: true), new JackpotStake(2, "others", Number("gateExample") - mine)]);

        var pinned = new Dictionary<string, long>
        {
            ["wheels"] = Wheels.Count,
            ["gates"] = Wheels.Gates,
            ["betSeconds"] = (long)RoundSchedule.Game.Closes.TotalSeconds,
            ["oneWheel"] = Paytable.Multiplier(0, Stopped(1), Elsewhere),
            ["twoWheels"] = Paytable.Multiplier(0, Stopped(2), Elsewhere),
            ["threeWheels"] = Paytable.Multiplier(0, Stopped(3), Elsewhere),
            ["fourWheels"] = Paytable.Multiplier(0, Outcome.Jackpot(0), Elsewhere),
            ["exampleStake"] = stake,
            ["exampleReturn"] = RoundRules.ReturnOf(new PlacedBet(1, 0, stake), Stopped(2), Elsewhere),
            ["doubledPerWheel"] = BonusCells.PerWheel,
            ["doubledAdds"] = Paytable.PerDoubledWheel,
            ["doubledExample"] = Paytable.Multiplier(0, Stopped(3), BonusCells.Of([0, 7, 7, 7])),
            ["leastStake"] = BetAdmission.LeastStake,
            ["mostPerGate"] = BetAdmission.MostPerGate,
            ["contributionBasisPoints"] = PoolRow().Contribution,
            ["seed"] = PoolRow().Seed,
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
    }

    [Fact]
    public void Each_card_shows_the_wheels_on_the_gate_and_what_the_client_prints_for_them()
    {
        // The client's own picture (VN_infoBetContent.png): 1 TẦNG X2, 2 TẦNG X3, 3 TẦNG X5, 4 TẦNG NỔ HŨ!
        var cards = Manifest.GetProperty("sections").GetProperty("pays").GetProperty("lines").EnumerateArray()
            .Single(line => line.TryGetProperty("kind", out var kind) && kind.GetString() == "cards").GetProperty("text").GetString()!
            .Split('\n').Select(card => card.Split(" | ")).ToList();

        Assert.Equal(["DTTT", "DDTT", "DDDT", "DDDD"], cards.Select(card => card[0]));
        Assert.Equal(["__1 tầng__", "__2 tầng__", "__3 tầng__", "__4 tầng__"], cards.Select(card => card[1]));
        Assert.Equal(["**x${oneWheel}**", "**x${twoWheels}**", "**x${threeWheels}**", "**NỔ HŨ!**"], cards.Select(card => card[^1]));
        Assert.Equal((2, 3, 5), (Number("oneWheel"), Number("twoWheels"), Number("threeWheels")));
    }

    /// <summary>A fair outcome with <paramref name="wheels"/> wheels on gate 0, each of the others on a gate of its own.</summary>
    private static Outcome Stopped(int wheels) => Outcome.Of([.. Enumerable.Range(0, Wheels.Count).Select(wheel => wheel < wheels ? 0 : wheel)]);

    /// <summary>The row V750 made of 601's pool: <c>VALUES (601, amount, seed, contribution_bps, ...)</c>.</summary>
    private static (long Seed, long Contribution) PoolRow()
    {
        var sql = File.ReadAllLines(Path.Combine(FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V750_batmon.sql"));
        const string Pool = "INSERT INTO game.jackpot_pool ";
        var line = sql.Single(l => l.StartsWith(Pool, StringComparison.Ordinal));
        var row = line[(line.IndexOf("VALUES (601,", StringComparison.Ordinal) + "VALUES (".Length)..].Split(',', StringSplitOptions.TrimEntries);
        return (long.Parse(row[2], CultureInfo.InvariantCulture), long.Parse(row[3], CultureInfo.InvariantCulture));
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

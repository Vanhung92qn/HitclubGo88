using System.Text.Json;
using Games.BauCua;
using Games.BauCua.Bonus;
using Platform.GameHost.Games.BauCua.Bonus;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Bonus 3012's remote FAQ page (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §10): its text and numbers live in
/// tools/faq-images/baucuabonus.json, tools/faq-images/render.mjs draws it. Here: every number in it is what the code does — the
/// classic odds, the version's own table, its least stake and its gate limit — and the multipliers the page lists for a count of dice
/// are exactly the table's lines for that count. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class BauCuaBonusRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("baucuabonus");

    /// <summary>A roll showing <paramref name="shown"/> gourds, the rest deer.</summary>
    private static Dice Gourds(int shown) => new(
        shown >= 1 ? Animal.Gourd : Animal.Deer,
        shown >= 2 ? Animal.Gourd : Animal.Deer,
        shown >= 3 ? Animal.Gourd : Animal.Deer);

    [Fact]
    public void Every_number_in_the_image_is_what_the_code_does()
    {
        var table = BauCuaBonusGame.Table;
        var stake = Number("exampleStake");
        var two = RoundRules.Settle([new PlacedBet(1, 1, (int)Animal.Gourd, stake)], Gourds(2));
        // The example's cell: Gourd, two dice, the most a cell of two dice pays here.
        var cell = new BonusCell(Animal.Gourd, 2, table.Rows.Where(row => row.Dice == 2).Max(row => row.Payout));
        var lit = RoundRules.Settle([new PlacedBet(1, 1, (int)Animal.Gourd, stake)], Gourds(2), [cell]);

        var pinned = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["dice"] = Gourds(3).CountOf(Animal.Gourd),
            ["gates"] = Gates.Count,
            ["oneDie"] = Paytable.ReturnMultiple(Animal.Gourd, Gourds(1)),
            ["twoDice"] = Paytable.ReturnMultiple(Animal.Gourd, Gourds(2)),
            ["threeDice"] = Paytable.ReturnMultiple(Animal.Gourd, Gourds(3)),
            ["cells"] = table.CellsPerRound,
            ["leastStake"] = BauCuaBonusOptions.MinimumStake,
            ["mostPerGate"] = BauCuaBonusOptions.Production.Limits.Of((int)Animal.Gourd),
            ["onePays"] = PaysOf(1).Single(),
            ["twoPaysLeast"] = PaysOf(2)[0],
            ["twoPaysThen"] = PaysOf(2)[1],
            ["twoPaysNext"] = PaysOf(2)[2],
            ["twoPaysMost"] = PaysOf(2)[3],
            ["threePaysLeast"] = PaysOf(3)[0],
            ["threePaysThen"] = PaysOf(3)[1],
            ["threePaysNext"] = PaysOf(3)[2],
            ["threePaysMost"] = PaysOf(3)[3],
            ["exampleStake"] = stake,
            ["exampleReturn"] = two.TotalReturned,
            ["exampleCellPays"] = cell.Payout,
            ["exampleCellReturn"] = lit.TotalReturned,
        };

        // Every number of the image, and only those: one added to it without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));

        // Seen: the page's own words were measured against a table that lights cells (an empty one would pin nothing).
        Assert.Equal(2, table.CellsPerRound);
        Assert.Equal(9, table.Rows.Count);
    }

    [Fact]
    public void The_multipliers_the_page_lists_are_the_table_s_own_lines()
    {
        var lines = Manifest.GetProperty("sections").GetProperty("table").GetProperty("lines").EnumerateArray()
            .Select(line => line.GetProperty("text").GetString()!).ToList();

        foreach (var dice in new[] { 1, 2, 3 })
        {
            var line = Assert.Single(lines, text => text.StartsWith($"Ô **{dice} viên**", StringComparison.Ordinal));
            var listed = line.Split(':')[1].Split('·').Select(part => Number(part.Trim().TrimEnd('.').TrimStart('x', '$', '{').TrimEnd('}'))).ToList();
            Assert.Equal(PaysOf(dice), listed);
        }
    }

    /// <summary>What a cell of <paramref name="dice"/> dice pays, smallest first: the version's table's own lines.</summary>
    private static List<long> PaysOf(int dice) =>
        [.. BauCuaBonusGame.Table.Rows.Where(row => row.Dice == dice).Select(row => (long)row.Payout).Order()];

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

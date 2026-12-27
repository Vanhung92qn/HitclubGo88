using Games.DaoVang;
using Platform.Infrastructure.Games.DaoVang;

namespace Platform.GameHost.Tests;

/// <summary>
/// Đào Vàng 607's remote FAQ image (docs/cong/go88/HOP-DONG-DAO-VANG.md §16; the "?" of its back menu opens <c>daovang</c>): its text
/// and numbers live in tools/faq-images/daovang.json — our own words, the clients carry no rules image of this game and its paytable is
/// ours too. Here: every number in it is what the rules do. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class DaoVangRulesImageTests
{
    private static readonly System.Text.Json.JsonElement Manifest = FaqImageFiles.Manifest("daovang");

    [Fact]
    public void Every_number_in_the_image_is_what_the_rules_do()
    {
        var stake = FaqImageFiles.Number(Manifest, "exampleStake");
        var mines = (int)FaqImageFiles.Number(Manifest, "exampleMines");
        var gold = (int)FaqImageFiles.Number(Manifest, "exampleGold");
        var mostMines = (int)FaqImageFiles.Number(Manifest, "mostFactorMines");
        var mostGold = (int)FaqImageFiles.Number(Manifest, "mostFactorGold");

        var pinned = new Dictionary<string, long>
        {
            ["cells"] = Board.Cells,
            ["leastMines"] = Board.LeastMines,
            ["mostMines"] = Board.MostMines,
            ["leastStake"] = BetAdmission.LeastStake,
            ["mostStake"] = BetAdmission.MostStake,
            ["rtpBasisPoints"] = Paytable.RtpBasisPoints,
            ["exampleStake"] = stake,
            ["exampleMines"] = mines,
            ["exampleGold"] = gold,
            ["exampleFactor"] = Paytable.FactorOf(mines, gold),
            ["exampleWon"] = Paytable.Paid(stake, mines, gold),
            ["mostFactorMines"] = mostMines,
            ["mostFactorGold"] = mostGold,
            ["mostFactor"] = Paytable.FactorOf(mostMines, mostGold),
            ["holdMinutes"] = (long)new DaoVangOptions().Hold.TotalMinutes,
        };

        // Every number of the manifest, and only those: one added to the image without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void The_largest_factor_the_image_names_is_the_largest_any_board_pays()
    {
        var every = Enumerable.Range(Board.LeastMines, Board.MostMines - Board.LeastMines + 1)
            .SelectMany(mines => Paytable.RowOf(mines).Select(factor => (Mines: mines, Factor: factor)))
            .ToList();
        var largest = every.MaxBy(f => f.Factor);

        Assert.Equal(FaqImageFiles.Number(Manifest, "mostFactor"), largest.Factor);
        Assert.Equal(FaqImageFiles.Number(Manifest, "mostFactorMines"), largest.Mines);
        // Seen: every board of every bomb count was weighed (a row read wrongly would pass on nothing).
        Assert.Equal(Board.MostMines - Board.LeastMines + 1, every.Select(f => f.Mines).Distinct().Count());
    }
}

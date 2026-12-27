using System.Text.Json;
using Games.LongTu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Long Tu 612's remote FAQ image (docs/cong/go88/HOP-DONG-LONG-TU.md §10; its back menu's "Luật chơi" opens <c>vgmn_203</c>): its text and
/// numbers live in tools/faq-images/longtu.json — our own words, the clients carry no rules image of this game, only the popup that loads
/// one. Here: every number in it is what the rules do. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class LongTuRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("longtu");

    [Fact]
    public void Every_number_in_the_image_is_what_the_rules_do()
    {
        var stake = FaqImageFiles.Number(Manifest, "exampleStake");
        var odds = (int)FaqImageFiles.Number(Manifest, "exampleOdds");
        var schedule = RoundSchedule.Game;

        var pinned = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["cardsPerSide"] = Deck.PerSide,
            ["turns"] = RoundRules.Turns,
            ["turnSeconds"] = (long)schedule.Turn.TotalSeconds,
            ["deniedSeconds"] = (long)schedule.Denies.TotalSeconds,
            ["cells"] = Cells.Count,
            ["leastStake"] = BetAdmission.LeastStake,
            ["step"] = BetAdmission.Step,
            ["mostPerCell"] = BetAdmission.MostPerCell,
            ["leastOdds"] = Odds.LeastHundredths,
            ["maxOdds"] = Odds.MaxHundredths,
            ["exampleStake"] = stake,
            ["exampleOdds"] = odds,
            ["exampleWon"] = Paytable.ReturnOf(BetSide.Blue, stake, odds, RoundOutcome.Blue),
        };

        // Every number of the manifest, and only those: one added to the image without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));

        // The example is a stake the game would take at a quote it would offer, and the page's own words for both.
        Assert.Null(BetAdmission.Check(0, BetSide.Blue, stake, 0, new TurnOdds(odds, odds)));
        Assert.InRange(odds, Odds.LeastHundredths + 1, Odds.MaxHundredths);
    }
}

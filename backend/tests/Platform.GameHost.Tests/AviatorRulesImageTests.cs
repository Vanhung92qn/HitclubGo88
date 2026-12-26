using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Games.Aviator;
using Games.Aviator.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator Classic's remote FAQ image (docs/cong/go88/HOP-DONG-AVIATOR.md §1; its side menu opens <c>aviator</c>): its text and numbers live
/// in tools/faq-images/aviator.json — our own words, the clients carry no rules image of this game. Here: every number in it is what the
/// rules do. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed partial class AviatorRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("aviator");

    [Fact]
    public void Every_number_in_the_image_is_what_the_rules_do()
    {
        var stake = FaqImageFiles.Number(Manifest, "exampleStake");
        var rate = FaqImageFiles.Number(Manifest, "exampleRate");
        var pool = File.ReadAllText(Path.Combine(
            FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V670_aviator_classic_jackpot.sql"));

        var pinned = new Dictionary<string, long>
        {
            ["bettingSeconds"] = (long)ClassicRules.Schedule.Betting.TotalSeconds,
            ["panels"] = Enumerable.Range(0, 10).Count(panel => BetAdmission.IsPanel(panel)),
            ["leastStake"] = BetAdmission.LeastStake,
            ["mostStake"] = BetAdmission.MostStake,
            ["leastAuto"] = BetAdmission.LeastAutoRate,
            ["mostAuto"] = BetAdmission.MostAutoRate,
            ["exampleStake"] = stake,
            ["exampleRate"] = rate,
            ["exampleWon"] = Payout.Won(stake, (int)rate, ClassicRules.Version),
            // The pool's share of the stakes, as its migration made it (2506's row of game.jackpot_pool).
            ["contributionBasisPoints"] = long.Parse(PoolRow().Match(pool).Groups["bps"].Value, CultureInfo.InvariantCulture),
            ["jackpotMultiple"] = ClassicJackpotFlight.JackpotRate / RateCurve.Least,
        };

        // Every number of the manifest, and only those: one added to the image without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [GeneratedRegex(@"INSERT INTO game\.jackpot_pool .*VALUES \(2506, \d+, \d+, (?<bps>\d+),")]
    private static partial Regex PoolRow();
}

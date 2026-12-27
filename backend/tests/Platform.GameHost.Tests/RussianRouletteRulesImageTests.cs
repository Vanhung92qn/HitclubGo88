using System.Globalization;
using System.Text.Json;
using Games.RussianRoulette;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Cò Quay Nga 611's remote FAQ page (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10; its rules button opens the key
/// <c>RussianRoulette</c>): its text and numbers live in tools/faq-images/russianroulette.json — our own words, the clients carry no
/// rules page of this game, only the odds printed on the table. Here: every number in it is what the rules do, and what the page says a
/// gate pays is what the client's own table prints. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class RussianRouletteRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("russianroulette");

    [Fact]
    public void Every_number_in_the_image_is_what_the_rules_do()
    {
        var stake = Number("exampleStake");
        var mine = Number("stakeExample");
        var shares = JackpotShares.Split(
            Number("jackpotExample"), [new JackpotStake(1, "me", mine, Wallet: true), new JackpotStake(2, "others", Number("gateExample") - mine)]);
        // The example of the pays section: a chamber gate, the live chamber being that very chamber.
        const int Chamber = 3;

        var pinned = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["chambers"] = Entries.Chambers,
            ["gates"] = Entries.All.Count,
            ["betSeconds"] = (long)RoundSchedule.Game.Settles.TotalSeconds,
            ["lockSeconds"] = (long)RoundSchedule.Game.Denies.TotalSeconds,
            ["colourPays"] = Paytable.ColourPercent / 100,
            ["chamberPays"] = Paytable.ChamberPercent / 100,
            ["exampleStake"] = stake,
            ["exampleReturn"] = Paytable.ReturnOf(Chamber, stake, Outcome.Of(Entries.Green, Chamber)),
            ["leastStake"] = BetAdmission.LeastStake,
            ["step"] = BetAdmission.Step,
            ["mostPerGate"] = BetAdmission.MostPerGate,
            ["contributionBasisPoints"] = PoolRow().Contribution,
            ["seed"] = PoolRow().Seed,
            ["reels"] = JackpotReels.Count,
            ["symbols"] = JackpotReels.Symbols,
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

        // The two examples are bets the game would take, on a gate it has.
        Assert.Null(BetAdmission.Check([new BetStake(Chamber, stake)], Holding()));
        Assert.Null(BetAdmission.Check([new BetStake(Entries.Green, mine)], Holding()));
    }

    [Fact]
    public void What_the_page_says_a_gate_pays_is_what_the_clients_table_prints()
    {
        // The odds the table itself carries (_atlas/RussianRouletteBetTable.plist: odd_green, odd_red "1:2", odd_1..odd_6 "1:6";
        // docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §1), the stake included and no rake taken off (lead, 27/12, answer 1).
        Assert.Equal((2, 6), (Number("colourPays"), Number("chamberPays")));
        Assert.Equal(Number("colourPays") * 1000, Paytable.ReturnOf(Entries.Green, 1000, Outcome.Of(Entries.Green, 2)));
        Assert.Equal(Number("chamberPays") * 1000, Paytable.ReturnOf(4, 1000, Outcome.Of(Entries.Red, 4)));
        Assert.Equal(0, Paytable.ReturnOf(Entries.Red, 1000, Outcome.Of(Entries.Green, 2)));
    }

    /// <summary>Nothing held on any gate yet: the eight gates in <see cref="Entries.All"/>'s order.</summary>
    private static long[] Holding() => new long[Entries.All.Count];

    /// <summary>The row V930 made of 611's pool: <c>VALUES (611, amount, seed, contribution_bps, ...)</c>.</summary>
    private static (long Seed, long Contribution) PoolRow()
    {
        var sql = File.ReadAllLines(Path.Combine(FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V930_russianroulette.sql"));
        const string Pool = "INSERT INTO game.jackpot_pool ";
        var line = sql.Single(l => l.StartsWith(Pool, StringComparison.Ordinal));
        var row = line[(line.IndexOf("VALUES (611,", StringComparison.Ordinal) + "VALUES (".Length)..].Split(',', StringSplitOptions.TrimEntries);
        return (long.Parse(row[2], CultureInfo.InvariantCulture), long.Parse(row[3], CultureInfo.InvariantCulture));
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

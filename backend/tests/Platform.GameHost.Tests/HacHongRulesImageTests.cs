using System.Globalization;
using System.Text.Json;
using Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Hắc Hồng 610's remote FAQ pages (docs/cong/go88/HOP-DONG-HAC-HONG.md §10): their text and numbers live in
/// tools/faq-images/hachong.json, tools/faq-images/render.mjs draws them. Here: every number in them is what the code does, and the entries
/// are named in the client's own order with the rate each pays. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class HacHongRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("hachong");

    /// <summary>A♠ 2♣ 4♦: two black cards — the hand the "cược cửa Đen" example pays on.</summary>
    private static readonly Outcome Black = Outcome.Of([0, 5, 14]);

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        var stake = Number("exampleStake");
        var mine = Number("stakeExample");
        var shares = JackpotShares.Split(
            Number("jackpotExample"), [new JackpotStake(1, "me", mine, Wallet: true), new JackpotStake(2, "others", Number("entryExample") - mine)]);

        var pinned = new Dictionary<string, long>
        {
            ["deck"] = Deck.Cards,
            ["dealt"] = Deck.Dealt,
            ["entries"] = Entries.Count,
            ["betSeconds"] = (long)RoundSchedule.Game.Closes.TotalSeconds,
            ["redHundredths"] = Paytable.HundredthsOf(BetEntry.Red),
            ["blackHundredths"] = Paytable.HundredthsOf(BetEntry.Black),
            ["straightHundredths"] = Paytable.HundredthsOf(BetEntry.Straight),
            ["pairHundredths"] = Paytable.HundredthsOf(BetEntry.Pair),
            ["flushHundredths"] = Paytable.HundredthsOf(BetEntry.Flush),
            ["suitHundredths"] = Paytable.HundredthsOf(BetEntry.Spade),
            ["exampleStake"] = stake,
            ["exampleReturn"] = RoundRules.ReturnOf(new PlacedBet(1, BetEntry.Black, stake), Black),
            ["leastStake"] = BetAdmission.LeastStake,
            ["mostPerEntry"] = BetAdmission.MostPerEntry,
            ["contributionBasisPoints"] = PoolRow().Contribution,
            ["seed"] = PoolRow().Seed,
            ["jackpotExample"] = Number("jackpotExample"),
            ["entryExample"] = Number("entryExample"),
            ["stakeExample"] = mine,
            ["shareExample"] = shares.Single(share => share.Wallet).Won,
        };

        // Every number of the manifest, and only those: one added to the images without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    /// <summary>
    /// The four suits pay the one rate the images print once, and the rates line names the nine entries in the client's own order (the eid
    /// order of <see cref="BetEntry"/>, which the felt's buttons carry): a rate moved to another entry shows here.
    /// </summary>
    [Fact]
    public void The_rates_line_names_the_nine_entries_in_the_clients_order()
    {
        foreach (var suit in new[] { BetEntry.Spade, BetEntry.Club, BetEntry.Diamond, BetEntry.Heart })
        {
            Assert.Equal(Number("suitHundredths"), Paytable.HundredthsOf(suit));
        }

        var rates = Lines("pays")[0];
        Assert.Equal(
            "__Đỏ__ **x${redHundredths|percent}** · __Đen__ **x${blackHundredths|percent}** · __Sảnh__ **x${straightHundredths|percent}**"
            + " · __Đôi__ **x${pairHundredths|percent}** · __Thùng__ **x${flushHundredths|percent}**"
            + " · __Bích, Nhép, Rô, Cơ__ **x${suitHundredths|percent}**",
            rates);
        Assert.Equal(
            ["Đỏ", "Đen", "Sảnh", "Đôi", "Thùng", "Bích", "Nhép", "Rô", "Cơ"],
            Lines("play")[1].Split(": ")[1].Split('.')[0].Split(", "));
    }

    /// <summary>
    /// 🔴 The jackpot page says the pop one way only (contract §8.4): the round that pops shows a straight flush, never that a straight
    /// flush pops — a hand of one set by hand pays its four entries and pops nothing, which the admin page says beside the cards.
    /// </summary>
    [Fact]
    public void The_jackpot_page_says_a_pop_shows_a_straight_flush_and_never_the_other_way()
    {
        var pops = string.Join(' ', Lines("pops"));
        Assert.Contains("Ván nổ hũ là ván ba lá ra **sảnh đồng chất**", pops, StringComparison.Ordinal);
        Assert.DoesNotContain("thì nổ hũ", pops, StringComparison.Ordinal);
        Assert.DoesNotContain("là nổ hũ", pops, StringComparison.Ordinal);

        // What the page promises of a popped round, from the rules: a straight flush of hearts pays red, the straight, the flush and hearts.
        Assert.Equal([0, 2, 4, 8], Outcome.Of([19, 23, 27]).WinningEntries);
    }

    private static string[] Lines(string section) =>
        [.. Manifest.GetProperty("sections").GetProperty(section).GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("text").GetString()!)];

    /// <summary>The row V920 made of 610's pool: <c>VALUES (610, amount, seed, contribution_bps, ...)</c>.</summary>
    private static (long Seed, long Contribution) PoolRow()
    {
        var sql = File.ReadAllLines(Path.Combine(FaqImageFiles.Root, "backend", "src", "Platform.Infrastructure", "Persistence", "Sql", "V920_hachong.sql"));
        const string Pool = "INSERT INTO game.jackpot_pool ";
        var line = sql.Single(l => l.StartsWith(Pool, StringComparison.Ordinal));
        var row = line[(line.IndexOf("VALUES (610,", StringComparison.Ordinal) + "VALUES (".Length)..].Split(',', StringSplitOptions.TrimEntries);
        return (long.Parse(row[2], CultureInfo.InvariantCulture), long.Parse(row[3], CultureInfo.InvariantCulture));
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

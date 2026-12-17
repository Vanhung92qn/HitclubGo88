using System.Text.Json;
using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu 100's remote FAQ images (docs/cong/go88/HOP-DONG-TAI-XIU.md §6; the "?" of TXController opens <c>taixiuBalance</c>): their
/// text and numbers live in tools/faq-images/taixiu.json. Here: every number in them is what the code does — a host without settings,
/// as production runs (no <c>TaiXiu__</c> but the bots) —, and the balancing and payout examples are what <see cref="RoundRules"/> gives.
/// A number changed in the code fails. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class TaiXiuRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("taixiu");

    private static readonly RoundParameters Round = TaiXiuOptions.FromConfiguration(new ConfigurationBuilder().Build()).Round;

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        var everyDice = (
            from first in Enumerable.Range(1, 6)
            from second in Enumerable.Range(1, 6)
            from third in Enumerable.Range(1, 6)
            select new Dice(first, second, third)).ToList();
        var tai = everyDice.Where(d => d.Winner == Side.Tai).Select(d => d.Total).ToList();
        var xiu = everyDice.Where(d => d.Winner == Side.Xiu).Select(d => d.Total).ToList();
        var exampleTai = Number("exampleTai");
        var exampleXiu = Number("exampleXiu");
        var exampleMatched = Number("exampleMatched");

        // "Tài 300.000, Xỉu 200.000 thì cửa Tài được hoàn 100.000": Tài's one bet, whichever side wins.
        var balanced = Resolve(new Dice(1, 2, 3), (Side.Tai, exampleTai), (Side.Xiu, exampleXiu));
        // "khớp 10.000, thắng nhận 19.800": two equal sides, Tài wins.
        var paid = Resolve(new Dice(6, 6, 5), (Side.Tai, exampleMatched), (Side.Xiu, exampleMatched));

        var pinned = new Dictionary<string, long>
        {
            ["taiFrom"] = tai.Min(),
            ["taiTo"] = tai.Max(),
            ["xiuFrom"] = xiu.Min(),
            ["xiuTo"] = xiu.Max(),
            ["bettingSeconds"] = (long)Round.Betting.TotalSeconds,
            ["payingSeconds"] = (long)Round.Paying.TotalSeconds,
            ["rakeBasisPoints"] = Round.RakeBasisPoints,
            ["minimumStake"] = Round.MinimumStake,
            ["exampleTai"] = exampleTai,
            ["exampleXiu"] = exampleXiu,
            ["exampleRefund"] = balanced.Players.Single(p => p.Side == Side.Tai).Refund,
            ["exampleMatched"] = paid.Players.Single(p => p.Side == Side.Tai).Matched,
            ["examplePayout"] = paid.Players.Single(p => p.Side == Side.Tai).Payout,
        };

        // Every number of the manifest, and only those: one added to the images without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void The_balancing_lines_say_what_the_rules_do()
    {
        // "từ lệnh đặt sau cùng ngược lên": Tài is 130.000 over; its last bet is refunded whole, the one before it in part.
        var lastFirst = Resolve(new Dice(1, 2, 3), (Side.Tai, 150_000), (Side.Xiu, 100_000), (Side.Tai, 80_000));
        Assert.Equal(new[] { new BetRefund(1, 50_000), new BetRefund(3, 80_000) }, lastFirst.Refunds);

        // "Cửa không ai đặt: cửa kia được hoàn toàn bộ."
        var oneSided = Resolve(new Dice(6, 6, 5), (Side.Tai, 50_000));
        Assert.Equal(50_000, oneSided.Players.Single().Refund);
        Assert.Equal(0, oneSided.Matched);

        // "Tiền hoàn về ví lúc trả thưởng, dù cửa đó thắng hay thua": the refund is in what Tài gets back on either dice.
        foreach (var dice in new[] { new Dice(6, 6, 5), new Dice(1, 2, 3) })
        {
            var tai = Resolve(dice, (Side.Tai, Number("exampleTai")), (Side.Xiu, Number("exampleXiu"))).Players.Single(p => p.Side == Side.Tai);
            Assert.Equal(Number("exampleRefund"), tai.Refund);
            Assert.Equal(tai.Refund + tai.Payout, tai.Returned);
        }

        // "Cửa thua mất phần tiền khớp": Xỉu, losing, gets nothing back of its matched stake.
        var lost = Resolve(new Dice(6, 6, 5), (Side.Tai, 10_000), (Side.Xiu, 10_000)).Players.Single(p => p.Side == Side.Xiu);
        Assert.Equal((0L, 0L), (lost.Refund, lost.Payout));
    }

    /// <summary>
    /// The jackpot's lines say the rule the close pops by (docs/THIET-KE-HU.md §13.8, the lead 2026-12-17): 1-1-1 with the bets on Xỉu
    /// even, 6-6-6 with those on Tài even, one line each as the clients' image has one bullet each — each read against
    /// <see cref="TaiXiuClassicJackpotRule.GateByRule"/>, an odd count or the other side's count popping nothing —; no other line names
    /// either pattern (the old "Tài 6-6-6, Xỉu 1-1-1" line told it without the parity); the split by the matched stake; and no line left
    /// saying only the house opens it.
    /// </summary>
    [Fact]
    public void The_jackpot_lines_say_the_rule_it_pops_by()
    {
        var lines = Manifest.GetProperty("sections").GetProperty("jackpot").GetProperty("lines").EnumerateArray()
            .Select(line => line.GetProperty("text").GetString()!)
            .ToList();
        Assert.True(lines.Count >= 3, string.Join(" | ", lines));

        var xiu = Assert.Single(lines, line => line.Contains("1-1-1", StringComparison.Ordinal));
        Assert.Contains("ra **1-1-1** và số lần cược cửa Xỉu **chẵn**", xiu, StringComparison.Ordinal);
        var tai = Assert.Single(lines, line => line.Contains("6-6-6", StringComparison.Ordinal));
        Assert.Contains("ra **6-6-6** và số lần cược cửa Tài **chẵn**", tai, StringComparison.Ordinal);
        Assert.Equal((int)Side.Xiu, TaiXiuClassicJackpotRule.GateByRule(new Dice(1, 1, 1), taiBets: 1, xiuBets: 2));
        Assert.Null(TaiXiuClassicJackpotRule.GateByRule(new Dice(1, 1, 1), taiBets: 2, xiuBets: 3));
        Assert.Equal((int)Side.Tai, TaiXiuClassicJackpotRule.GateByRule(new Dice(6, 6, 6), taiBets: 4, xiuBets: 1));
        Assert.Null(TaiXiuClassicJackpotRule.GateByRule(new Dice(6, 6, 6), taiBets: 1, xiuBets: 2));
        Assert.Null(TaiXiuClassicJackpotRule.GateByRule(new Dice(2, 2, 2), taiBets: 2, xiuBets: 2));

        Assert.Single(lines, line => line.Contains("Tiền hũ chia cho người chơi cửa thắng theo tỷ lệ tiền cược được khớp", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("nhà cái mở hũ", StringComparison.Ordinal));
    }

    /// <summary>One bet per player, in the order given, under the host's own rake.</summary>
    private static RoundOutcome Resolve(Dice dice, params (Side Side, long Amount)[] bets) =>
        RoundRules.Resolve([.. bets.Select((b, i) => new PlacedBet(i + 1, i + 1, b.Side, b.Amount))], dice, Round.RakeBasisPoints);

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

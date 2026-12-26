using System.Text.Json;
using Games.LoDe;
using Games.LoDe.Md5;
using Platform.GameHost.Games.LoDe.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Lô Đề Siêu Tốc MD5's remote FAQ images (docs/cong/go88/HOP-DONG-LO-DE.md §7.2; the "?" of its back menu opens <c>lodeST</c>): their
/// text and numbers live in tools/faq-images/lodest.json. Here: every number in them is what the code sells and pays by, and the payout
/// example is what <see cref="Settlement"/> gives. A price changed in the code fails. Every line's source and the lock:
/// <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class LoDeMd5RulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("lodest");

    private static readonly SheetLayout Layout = SheetLayout.Of(LoDeMd5Options.SheetRegion);

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        // "Đề 68 cược 10.000, giải Đặc Biệt về 12368 thì nhận 980.000".
        var stake = Number("exampleStake");
        var price = Paytable.Approved(BetKind.Special2, Layout);
        var ticket = new Ticket(1, 1, BetKind.Special2, ["68"], stake, price, stake * price.PayCount);
        var paid = Settlement.SettleOne(SheetWithSpecial("12368"), ticket);
        Assert.True(paid.Won);

        var pinned = new Dictionary<string, long>
        {
            ["shortStream"] = LoDeMd5Options.Production.Streams[0].Id,
            ["middleStream"] = LoDeMd5Options.Production.Streams[1].Id,
            ["longStream"] = LoDeMd5Options.Production.Streams[2].Id,
            ["sheetNumbers"] = SheetWithSpecial("12368").Positions.Count,
            ["lo2Units"] = Paytable.Approved(BetKind.AnyPrize2, Layout).PayCount,
            ["lo2Rate"] = Rate(BetKind.AnyPrize2),
            ["lo3Units"] = Paytable.Approved(BetKind.AnyPrize3, Layout).PayCount,
            ["lo3Rate"] = Rate(BetKind.AnyPrize3),
            ["xien2Rate"] = Rate(BetKind.AllOf2),
            ["xien3Rate"] = Rate(BetKind.AllOf3),
            ["xien4Rate"] = Rate(BetKind.AllOf4),
            ["truot4Rate"] = Rate(BetKind.NoneOf4),
            ["truot8Rate"] = Rate(BetKind.NoneOf8),
            ["truot10Rate"] = Rate(BetKind.NoneOf10),
            ["dauDuoiRate"] = Rate(BetKind.SpecialTens),
            ["deRate"] = Rate(BetKind.Special2),
            ["baCangRate"] = Rate(BetKind.Special3),
            ["minimumStake"] = TicketAdmission.LeastUnitStake,
            ["mostTicket"] = TicketAdmission.MostTicketTotal,
            ["mostAhead"] = LoDeMd5Options.MostSessionsAhead,
            ["exampleStake"] = stake,
            ["examplePaid"] = paid.Returned,
        };

        // Every number of the manifest, and only those: one added to the images without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));

        // One rate written for two bets: "Đầu, Đuôi" and "Đề Đặc Biệt. Đề Đầu"; and three streams, no fourth left out.
        Assert.Equal(Rate(BetKind.SpecialTens), Rate(BetKind.SpecialUnits));
        Assert.Equal(Rate(BetKind.Special2), Rate(BetKind.Head2));
        Assert.Equal(3, LoDeMd5Game.StreamMinutes.Count);
    }

    /// <summary>
    /// What the lines say of a win: "mỗi lần về" pays Lô once per prize it came in, "đã gồm tiền cược" is all a ticket gets back, a Xiên
    /// needs every number among the last two digits and a Trượt none.
    /// </summary>
    [Fact]
    public void The_lines_say_what_a_ticket_is_paid_for()
    {
        // The special prize and the first prize both end in 68; every other number ends in 00.
        var sheet = SheetWithSpecial("12368", first: "45668");

        Assert.Equal(2 * 980_000, Returned(sheet, BetKind.AnyPrize2, "68"));
        Assert.Equal(980_000, Returned(sheet, BetKind.Head2, "68"));
        Assert.Equal(98_000, Returned(sheet, BetKind.SpecialTens, "6"));
        Assert.Equal(98_000, Returned(sheet, BetKind.SpecialUnits, "8"));
        Assert.Equal(9_500_000, Returned(sheet, BetKind.Special3, "368"));
        Assert.Equal(170_000, Returned(sheet, BetKind.AllOf2, "00", "68"));
        Assert.Equal(0, Returned(sheet, BetKind.AllOf2, "01", "68"));
        Assert.Equal(29_000, Returned(sheet, BetKind.NoneOf4, "01", "02", "03", "04"));
        Assert.Equal(0, Returned(sheet, BetKind.NoneOf4, "01", "02", "03", "68"));
    }

    private static long Returned(PrizeSheet sheet, BetKind kind, params string[] numbers)
    {
        const long Stake = 10_000;
        var price = Paytable.Approved(kind, Layout);
        var cost = (long)TicketAdmission.CostOf(kind, numbers.Length, Stake, price);
        return Settlement.SettleOne(sheet, new Ticket(1, 1, kind, numbers, Stake, price, cost)).Returned;
    }

    /// <summary>A sheet of zeros but its special prize, and its first prize when given.</summary>
    private static PrizeSheet SheetWithSpecial(string special, string? first = null)
    {
        var numbers = Layout.Tiers.SelectMany(tier => Enumerable.Repeat(new string('0', tier.Digits), tier.Count)).ToArray();
        numbers[0] = special;
        numbers[1] = first ?? numbers[1];
        return new PrizeSheet(Layout, numbers);
    }

    private static long Rate(BetKind kind) => Paytable.Approved(kind, Layout).RateBp;

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}

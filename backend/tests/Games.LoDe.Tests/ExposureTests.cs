using System.Globalization;

namespace Games.LoDe.Tests;

/// <summary>
/// A draw's tickets number by number (Exposure): a worked example on the North's layout, computed by hand; which kinds the
/// special alone decides; then random tickets on random sheets of both layouts, whose settlement must pay exactly what the map
/// said for the special the sheet drew.
/// </summary>
public sealed class ExposureTests
{
    private static readonly SheetLayout North = SheetLayout.North;

    [Fact]
    public void Tells_each_number_what_the_special_alone_pays_on_it_and_what_lo_stakes_on_it()
    {
        Ticket[] tickets =
        [
            Sold(1, BetKind.Special2, ["45", "07"], 1_000, North),
            Sold(2, BetKind.SpecialUnits, ["5"], 2_000, North),
            Sold(3, BetKind.SpecialTens, ["4"], 1_000, North),
            Sold(4, BetKind.AnyPrize2, ["45"], 1_000, North),
            Sold(5, BetKind.Special3, ["345", "999"], 1_000, North),
            Sold(6, BetKind.Head2, ["45"], 1_000, North),
            Sold(7, BetKind.AllOf2, ["45", "07"], 1_000, North),
        ];

        var exposure = Exposure.Of(North, tickets);

        // 45: its đề (98 × 1,000), the đuôi 5 (9.8 × 2,000) and the đầu 4 (9.8 × 1,000); lô 45 at 27 units, 98 per match.
        Assert.Equal(new NumberExposure("45", 1_000, 127_400, 27_000, 98_000), Number(exposure, "45"));
        Assert.Equal(new NumberExposure("07", 1_000, 98_000, 0, 0), Number(exposure, "07"));
        Assert.Equal(new NumberExposure("15", 0, 19_600, 0, 0), Number(exposure, "15"));
        Assert.Equal(new NumberExposure("44", 0, 9_800, 0, 0), Number(exposure, "44"));
        Assert.Equal(new NumberExposure("00", 0, 0, 0, 0), Number(exposure, "00"));
        // 07; the ten x5; the 40s but 45 — and nothing for the head (đề đầu) nor the xiên, which the special does not decide.
        Assert.Equal(20, exposure.Numbers.Count);
        Assert.Equal(exposure.Numbers.OrderBy(n => n.Number, StringComparer.Ordinal), exposure.Numbers);

        Assert.Equal([new TripleExposure("345", 1_000, 950_000), new TripleExposure("999", 1_000, 950_000)], exposure.Triples);
        Assert.Equal(
            [
                new KindExposure(BetKind.AnyPrize2, 1, 27_000), new KindExposure(BetKind.AllOf2, 1, 1_000),
                new KindExposure(BetKind.SpecialTens, 1, 1_000), new KindExposure(BetKind.SpecialUnits, 1, 2_000),
                new KindExposure(BetKind.Special2, 1, 2_000), new KindExposure(BetKind.Head2, 1, 1_000),
                new KindExposure(BetKind.Special3, 1, 2_000),
            ],
            exposure.Kinds);
        Assert.Equal((7, 36_000L, 5_000L, 2_000L), (exposure.Tickets, exposure.Cost, exposure.SpecialCost, exposure.TripleCost));
    }

    [Fact]
    public void A_draw_without_tickets_is_all_zero()
    {
        var exposure = Exposure.Of(North, []);

        Assert.Empty(exposure.Numbers);
        Assert.Empty(exposure.Triples);
        Assert.Empty(exposure.Kinds);
        Assert.Equal((0, 0L, 0L, 0L), (exposure.Tickets, exposure.Cost, exposure.SpecialCost, exposure.TripleCost));
    }

    [Theory]
    [InlineData(BetKind.SpecialTens, true)]
    [InlineData(BetKind.SpecialUnits, true)]
    [InlineData(BetKind.Special2, true)]
    [InlineData(BetKind.Special3, true)]
    [InlineData(BetKind.AnyPrize2, false)]
    [InlineData(BetKind.AnyPrize3, false)]
    [InlineData(BetKind.AllOf2, false)]
    [InlineData(BetKind.NoneOf8, false)]
    [InlineData(BetKind.Head2, false)]
    [InlineData(BetKind.HeadAndSpecial2, false)]
    public void Only_the_dau_duoi_de_and_3_cang_kinds_are_decided_by_the_special_alone(BetKind kind, bool alone)
    {
        Assert.Equal(alone, Exposure.OnlyTheSpecial(kind, North));
        Assert.Equal(alone, Exposure.OnlyTheSpecial(kind, SheetLayout.CentralAndSouth));
    }

    [Fact]
    public void The_three_cang_head_kinds_of_the_central_and_south_look_at_the_seventh_prize_too()
    {
        Assert.False(Exposure.OnlyTheSpecial(BetKind.Head3, SheetLayout.CentralAndSouth));
        Assert.False(Exposure.OnlyTheSpecial(BetKind.HeadAndSpecial3, SheetLayout.CentralAndSouth));
        Assert.False(Exposure.OnlyTheSpecial(BetKind.Head3, North));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Settling_a_drawn_sheet_pays_the_special_s_kinds_what_the_map_told_for_its_special(int region)
    {
        var layout = region == 1 ? North : SheetLayout.CentralAndSouth;
        var source = new SeededSource(20261030 + region);
        BetKind[] kinds = [BetKind.SpecialTens, BetKind.SpecialUnits, BetKind.Special2, BetKind.Special3, BetKind.AnyPrize2, BetKind.Head2, BetKind.HeadAndSpecial2];
        var checkedSheets = 0;
        for (var draw = 0; draw < 300; draw++)
        {
            var tickets = new List<Ticket>();
            var count = 1 + source.NextBelow(25);
            for (var id = 1; id <= count; id++)
            {
                var kind = kinds[source.NextBelow(kinds.Length)];
                var digits = BetKinds.DigitsOf(kind);
                var numbers = Enumerable.Range(0, 1 + source.NextBelow(5))
                    .Select(_ => source.NextBelow((int)Math.Pow(10, digits)).ToString($"D{digits}", CultureInfo.InvariantCulture))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                tickets.Add(Sold(id, kind, numbers, 1_000 * (1 + source.NextBelow(50)), layout));
            }

            var exposure = Exposure.Of(layout, tickets);
            var sheet = PrizeSheet.Draw(layout, source);
            var outcome = Settlement.Settle(sheet, tickets);
            long ReturnedOf(Func<Ticket, bool> which) =>
                outcome.Tickets.Zip(tickets).Where(pair => which(pair.Second)).Sum(pair => pair.First.Returned);

            var two = sheet.Special[^2..];
            var three = sheet.Special[^3..];
            Assert.Equal(
                exposure.Numbers.SingleOrDefault(n => n.Number == two).PaysIfSpecial,
                ReturnedOf(t => Exposure.OnlyTheSpecial(t.Kind, layout) && BetKinds.DigitsOf(t.Kind) <= 2));
            Assert.Equal(
                exposure.Triples.SingleOrDefault(t => t.Number == three).PaysIfSpecial,
                ReturnedOf(t => t.Kind == BetKind.Special3));
            // Every lô of the sheet is a match; the approved lô rate is whole units, so per match adds up exactly.
            var lo = sheet.Numbers.Select(number => number[^2..]).ToList();
            Assert.Equal(
                exposure.Numbers.Sum(n => n.LoPaysPerMatch * lo.Count(face => face == n.Number)),
                ReturnedOf(t => t.Kind == BetKind.AnyPrize2));
            checkedSheets++;
        }

        Assert.Equal(300, checkedSheets);
    }

    private static NumberExposure Number(DrawExposure exposure, string number) =>
        exposure.Numbers.SingleOrDefault(n => n.Number == number) is { Number: not null } found ? found : new NumberExposure(number, 0, 0, 0, 0);

    private static Ticket Sold(long id, BetKind kind, string[] numbers, long unit, SheetLayout layout)
    {
        var price = Paytable.Approved(kind, layout);
        return new Ticket(id, 1, kind, numbers, unit, price, (long)TicketAdmission.CostOf(kind, numbers.Length, unit, price));
    }
}

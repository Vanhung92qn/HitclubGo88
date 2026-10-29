namespace Games.LoDe.Tests;

/// <summary>
/// The admin's levers over a drawn sheet (AutoLose; docs/THIET-KE-LO-DE.md §11): the lever strikes by its percent, the sheet it
/// lays is the one of the candidates the house keeps most on — the candidates replayed here from the same seeded source, not
/// from the code under test —, and a set special prize keeps every other number drawn.
/// </summary>
public sealed class AutoLoseTests
{
    private static readonly SheetLayout North = SheetLayout.North;

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    [InlineData(1, 0, true)]
    public void Strikes_leans_by_the_percentage(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void The_sheet_laid_is_the_one_of_its_candidates_the_house_keeps_most_on()
    {
        // Đề on twenty numbers (two tickets of ten, a ticket's most) at 10,000 each, a lô on two and a xiên: the candidates
        // differ in what they pay.
        IReadOnlyList<Ticket> tickets =
        [
            Sold(1, BetKind.Special2, [.. Enumerable.Range(0, 10).Select(Two)], 10_000),
            Sold(2, BetKind.Special2, [.. Enumerable.Range(10, 10).Select(Two)], 10_000),
            Sold(3, BetKind.AnyPrize2, ["27", "68"], 5_000),
            Sold(4, BetKind.AllOf2, ["11", "45"], 20_000),
        ];
        const int candidates = 50;

        var laid = AutoLose.Worst(North, tickets, candidates, new SeededSource(303));

        var replay = new SeededSource(303);
        var nets = Enumerable.Range(0, candidates).Select(_ => Settlement.Settle(PrizeSheet.Draw(North, replay), tickets).HouseNet).ToList();
        Assert.Equal(nets.Max(), Settlement.Settle(laid, tickets).HouseNet);
        Assert.True(nets.Distinct().Count() > 1, "every candidate paid the same: the test proves nothing");
        Assert.True(nets.Max() > nets.Min());
    }

    [Fact]
    public void A_set_special_prize_keeps_every_other_number_drawn()
    {
        var sheet = AutoLose.WithSpecial(North, "12345", new SeededSource(7));
        var drawn = PrizeSheet.Draw(North, new SeededSource(7));

        Assert.Equal("12345", sheet.Special);
        Assert.Equal(drawn.Numbers.Skip(1), sheet.Numbers.Skip(1));
        Assert.Throws<ArgumentException>(() => AutoLose.WithSpecial(North, "1234", new SeededSource(7)));
    }

    private static string Two(int number) => number.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);

    private static Ticket Sold(long id, BetKind kind, string[] numbers, long unit)
    {
        var price = Paytable.Approved(kind, North);
        return new Ticket(id, 1, kind, numbers, unit, price, (long)TicketAdmission.CostOf(kind, numbers.Length, unit, price));
    }
}

namespace Games.LoDe.Tests;

/// <summary>What may be sold: the clients' own checks again, plus what only the server can check.</summary>
public sealed class TicketAdmissionTests
{
    private static readonly SheetLayout North = SheetLayout.North;

    private static TicketVerdict Decide(BetKind kind, string[] numbers, long unit, long total, SheetLayout? layout = null) =>
        TicketAdmission.Decide(kind, layout ?? North, numbers, unit, Paytable.Approved(kind, layout ?? North), total);

    [Fact]
    public void A_lo_ticket_costs_its_stake_times_27_for_each_number_in_the_north()
    {
        var verdict = Decide(BetKind.AnyPrize2, ["75", "41", "12"], 1_000, 81_000);

        Assert.True(verdict.IsTaken);
        Assert.Equal(81_000, verdict.Cost);
    }

    [Theory]
    [InlineData(BetKind.AllOf2, new[] { "75", "90" }, 1_000)]                                         // Xiên 2: one unit, whatever the count
    [InlineData(BetKind.NoneOf10, new[] { "00", "01", "02", "03", "04", "05", "06", "07", "08", "09" }, 1_000)]
    [InlineData(BetKind.SpecialTens, new[] { "1", "2", "3" }, 3_000)]                                 // Đầu: one unit a digit
    [InlineData(BetKind.HeadAndSpecial2, new[] { "59", "55" }, 4_000)]                                // two numbers of the sheet, two numbers
    [InlineData(BetKind.AnyPrize3, new[] { "455" }, 17_000)]                                          // 17 numbers of three digits or more
    public void A_ticket_costs_the_clients_own_sum(BetKind kind, string[] numbers, long cost)
    {
        var verdict = Decide(kind, numbers, 1_000, cost, SheetLayout.CentralAndSouth);

        Assert.True(verdict.IsTaken, verdict.Refusal?.ToString());
        Assert.Equal(cost, verdict.Cost);
    }

    [Fact]
    public void A_stated_total_one_coin_off_is_refused_not_corrected()
    {
        Assert.Equal(TicketRefusal.TotalMismatch, Decide(BetKind.AnyPrize2, ["75"], 1_000, 27_001).Refusal);
        Assert.Equal(TicketRefusal.TotalMismatch, Decide(BetKind.AnyPrize2, ["75"], 1_000, 26_999).Refusal);
    }

    [Fact]
    public void The_least_stake_is_1000_a_number()
    {
        Assert.True(Decide(BetKind.Special2, ["75"], 1_000, 1_000).IsTaken);
        Assert.Equal(TicketRefusal.UnitBelowMinimum, Decide(BetKind.Special2, ["75"], 999, 999).Refusal);
        Assert.Equal(TicketRefusal.UnitBelowMinimum, Decide(BetKind.Special2, ["75"], 0, 0).Refusal);
        Assert.Equal(TicketRefusal.UnitBelowMinimum, Decide(BetKind.Special2, ["75"], -5_000, -5_000).Refusal);
    }

    [Fact]
    public void A_ticket_costs_at_most_900_million()
    {
        Assert.True(Decide(BetKind.Special2, ["75"], 900_000_000, 900_000_000).IsTaken);
        Assert.Equal(TicketRefusal.TotalAboveMaximum, Decide(BetKind.Special2, ["75"], 900_000_001, 900_000_001).Refusal);
        // 33,333,334 × 27 = 900,000,018: the cap is on the ticket's cost, not on its stake.
        Assert.Equal(TicketRefusal.TotalAboveMaximum, Decide(BetKind.AnyPrize2, ["75"], 33_333_334, 900_000_018).Refusal);
        Assert.Equal(TicketRefusal.TotalAboveMaximum, Decide(BetKind.AnyPrize2, ["75"], long.MaxValue, 0).Refusal);
    }

    [Fact]
    public void Xien_and_truot_tickets_need_exactly_their_count()
    {
        var two = Decide(BetKind.AllOf3, ["75", "90"], 1_000, 1_000);
        var five = Decide(BetKind.NoneOf4, ["10", "11", "12", "13", "14"], 1_000, 1_000);

        Assert.Equal(TicketRefusal.WrongCount, two.Refusal);
        Assert.Equal(3, two.Count);
        Assert.Equal(TicketRefusal.WrongCount, five.Refusal);
        Assert.Equal(4, five.Count);
    }

    [Fact]
    public void At_most_ten_numbers_and_at_least_one()
    {
        var eleven = Enumerable.Range(10, 11).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        var tooMany = Decide(BetKind.AnyPrize2, eleven, 1_000, 297_000);

        Assert.Equal(TicketRefusal.TooManyNumbers, tooMany.Refusal);
        Assert.Equal(10, tooMany.Count);
        Assert.Equal(TicketRefusal.NoNumbers, Decide(BetKind.AnyPrize2, [], 1_000, 0).Refusal);
    }

    [Theory]
    [InlineData(BetKind.Special2, "5")]      // two digits needed: "05", not "5"
    [InlineData(BetKind.Special2, "005")]
    [InlineData(BetKind.Special3, "75")]
    [InlineData(BetKind.SpecialTens, "75")]
    [InlineData(BetKind.Special2, "7a")]
    [InlineData(BetKind.Special2, "-5")]
    [InlineData(BetKind.Special2, " 5")]
    [InlineData(BetKind.Special2, "٧٥")]
    public void A_number_is_exactly_its_kinds_digits(BetKind kind, string number) =>
        Assert.Equal(TicketRefusal.MalformedNumber, Decide(kind, [number], 1_000, 1_000).Refusal);

    [Fact]
    public void A_number_twice_is_refused_even_where_it_would_be_paid()
    {
        // As a Xiên 2, ["12", "12"] would need only one number to come out.
        Assert.Equal(TicketRefusal.RepeatedNumber, Decide(BetKind.AllOf2, ["12", "12"], 1_000, 1_000).Refusal);
        Assert.Equal(TicketRefusal.RepeatedNumber, Decide(BetKind.AnyPrize2, ["12", "34", "12"], 1_000, 81_000).Refusal);
    }

    [Fact]
    public void A_three_digit_head_prize_is_not_offered_in_the_north()
    {
        var price = Paytable.Approved(BetKind.Head3, SheetLayout.CentralAndSouth);

        Assert.Equal(TicketRefusal.NotOffered, TicketAdmission.Decide(BetKind.Head3, North, ["043"], 1_000, price, 1_000).Refusal);
        Assert.Equal(TicketRefusal.NotOffered, TicketAdmission.Decide(BetKind.HeadAndSpecial3, North, ["043"], 1_000, price, 2_000).Refusal);
    }

    [Fact]
    public void A_price_that_could_pay_beyond_what_javascript_shows_is_refused()
    {
        // A catalog row gone wrong: 1 ăn 10¹² on Lô 2 số. 1,000 × 10¹² × 27 > 2⁵³ − 1.
        var absurd = new Price(27, 1_000_000_000_000 * Price.RateScale);

        Assert.Equal(TicketRefusal.ReturnOutOfRange, TicketAdmission.Decide(BetKind.AnyPrize2, North, ["75"], 1_000, absurd, 27_000).Refusal);
    }

    [Fact]
    public void A_price_must_charge_and_pay_something()
    {
        Assert.Throws<ArgumentException>(() => TicketAdmission.Decide(BetKind.Special2, North, ["75"], 1_000, new Price(0, 980_000), 0));
        Assert.Throws<ArgumentException>(() => TicketAdmission.Decide(BetKind.Special2, North, ["75"], 1_000, new Price(1, 0), 1_000));
    }

    [Fact]
    public void The_largest_ticket_can_win_no_more_than_javascript_can_show()
    {
        // 3 càng at the cap: 900 million × 950 = 855 billion (docs/THIET-KE-LO-DE.md §4.3).
        Assert.Equal(855_000_000_000, (long)TicketAdmission.MostReturned(BetKind.Special3, North, 900_000_000, Paytable.Approved(BetKind.Special3, North)));
    }
}

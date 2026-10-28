namespace Games.LoDe.Tests;

/// <summary>
/// Settling tickets: worked examples on two published draws, computed by hand (their lô are listed in
/// <see cref="TestSheets"/>), then 3,000 random draws checked against an oracle that reads the sheet its own way.
/// </summary>
public sealed class SettlementTests
{
    private const long PlayerA = 11;
    private const long PlayerB = 22;

    private static readonly PrizeSheet North = TestSheets.North28Oct2026;
    private static readonly PrizeSheet South = TestSheets.CanTho28Oct2026;

    private static Ticket Sold(long id, BetKind kind, string[] numbers, SheetLayout layout, long unit = 1_000, long player = PlayerA)
    {
        var price = Paytable.Approved(kind, layout);
        return new Ticket(id, player, kind, numbers, unit, price, (long)TicketAdmission.CostOf(kind, numbers.Length, unit, price));
    }

    private static TicketResult One(PrizeSheet sheet, BetKind kind, params string[] numbers) =>
        Settlement.SettleOne(sheet, Sold(1, kind, numbers, sheet.Layout));

    [Fact]
    public void Lo_pays_every_match_of_every_number()
    {
        // 75 twice (ĐB, G5 3575), 41 twice (G3 11741, G7 41), 12 never: 4 matches × 1,000 × 98.
        var result = One(North, BetKind.AnyPrize2, "75", "41", "12");

        Assert.Equal(81_000, result.Cost);
        Assert.Equal(4, result.Hits);
        Assert.True(result.Won);
        Assert.Equal(392_000, result.Returned);
        Assert.Equal(["75", "41"], result.NumbersOut);
        Assert.Equal(["74175", "11741", "3575", "41"], result.Matched.Select(p => p.Number));
        Assert.Equal([Prize.Special, Prize.Third, Prize.Fifth, Prize.Seventh], result.Matched.Select(p => p.Prize));
    }

    [Fact]
    public void Lo_in_the_south_matches_three_times_where_the_number_came_out_three_times()
    {
        // 04: G4 59504, G4 54504, G6 1504.
        var result = One(South, BetKind.AnyPrize2, "04");

        Assert.Equal(18_000, result.Cost);
        Assert.Equal(3, result.Hits);
        Assert.Equal(294_000, result.Returned);
    }

    [Fact]
    public void Lo_3_so_reads_three_digits_and_never_the_two_digit_prizes()
    {
        // 175 (ĐB 74175) and 001 (G6) match; 058 is not G7's 58 — G7 has two digits.
        var result = One(North, BetKind.AnyPrize3, "175", "001", "058");

        Assert.Equal(69_000, result.Cost);
        Assert.Equal(2, result.Hits);
        Assert.Equal(1_900_000, result.Returned);
    }

    [Fact]
    public void A_xien_pays_once_when_every_number_came_out()
    {
        var won = One(North, BetKind.AllOf2, "75", "90");
        var lost = One(North, BetKind.AllOf3, "75", "90", "12");

        Assert.Equal((true, 1, 17_000L), (won.Won, won.Hits, won.Returned));
        Assert.Equal((false, 0, 0L), (lost.Won, lost.Hits, lost.Returned));
        Assert.Equal(["75", "90"], lost.NumbersOut);
        Assert.Equal(1_000, lost.Cost);
    }

    [Fact]
    public void A_xien_whose_numbers_came_out_several_times_still_pays_once()
    {
        // 75 and 41 both came out twice: a Xiên is paid once, not per match.
        var result = One(North, BetKind.AllOf2, "75", "41");

        Assert.Equal((1, 17_000L), (result.Hits, result.Returned));
        Assert.Equal(4, result.Matched.Count);
    }

    [Fact]
    public void A_truot_pays_when_none_of_its_numbers_came_out()
    {
        var won = One(North, BetKind.NoneOf4, "12", "13", "14", "15");
        var lost = One(North, BetKind.NoneOf4, "12", "13", "14", "75");

        Assert.Equal((true, 2_900L), (won.Won, won.Returned));
        Assert.Empty(won.NumbersOut);
        Assert.Empty(won.Matched);
        Assert.Equal((false, 0L), (lost.Won, lost.Returned));
        Assert.Equal(["75"], lost.NumbersOut);
    }

    [Fact]
    public void Dau_and_duoi_read_one_digit_of_the_specials_last_two()
    {
        // ĐB 74175: last two 75 — đầu 7, đuôi 5. The 4 of "74" is not the đầu.
        var dau = One(North, BetKind.SpecialTens, "7", "4", "1");
        var duoi = One(North, BetKind.SpecialUnits, "5");

        Assert.Equal((3_000L, 1, 9_800L), (dau.Cost, dau.Hits, dau.Returned));
        Assert.Equal(["7"], dau.NumbersOut);
        Assert.Equal(9_800, duoi.Returned);
    }

    [Fact]
    public void De_reads_the_specials_last_two_digits_only()
    {
        Assert.Equal(98_000, One(North, BetKind.Special2, "75").Returned);
        Assert.Equal(0, One(North, BetKind.Special2, "74").Returned);   // its first two
        Assert.Equal(0, One(North, BetKind.Special2, "41").Returned);   // a lô, not the đề
    }

    [Fact]
    public void De_dau_reads_the_first_prize_in_the_north_and_the_eighth_in_the_south()
    {
        Assert.Equal(98_000, One(North, BetKind.Head2, "90").Returned);   // G1 18190
        Assert.Equal(0, One(North, BetKind.Head2, "58").Returned);        // G7, not the head prize in the North
        Assert.Equal(98_000, One(South, BetKind.Head2, "59").Returned);   // G8 59
        Assert.Equal(0, One(South, BetKind.Head2, "98").Returned);        // G1 71298, not the head prize in the South
    }

    [Fact]
    public void Dau_duoi_pays_the_head_and_the_special_each_once()
    {
        // G8 59 and ĐB …55: two matches; costs 2 units a number.
        var result = One(South, BetKind.HeadAndSpecial2, "59", "55");

        Assert.Equal((4_000L, 2, 196_000L), (result.Cost, result.Hits, result.Returned));
        Assert.Equal([Prize.Special, Prize.Eighth], result.Matched.Select(p => p.Prize));
    }

    [Fact]
    public void Ba_cang_and_xiu_chu_read_three_digits()
    {
        Assert.Equal(950_000, One(North, BetKind.Special3, "175").Returned);
        Assert.Equal(0, One(North, BetKind.Special3, "741").Returned);
        Assert.Equal(950_000, One(South, BetKind.Head3, "043").Returned);           // xỉu chủ đầu: G7
        Assert.Equal(950_000, One(South, BetKind.Special3, "455").Returned);        // xỉu chủ đuôi: ĐB 155455
        var both = One(South, BetKind.HeadAndSpecial3, "043", "455");
        Assert.Equal((4_000L, 2, 1_900_000L), (both.Cost, both.Hits, both.Returned));
    }

    [Fact]
    public void Da_in_the_south_is_paid_at_its_own_rate()
    {
        // 04 and 59 both came out at Cần Thơ: Đá 2 pays 1 ăn 36.
        Assert.Equal(36_000, One(South, BetKind.AllOf2, "04", "59").Returned);
    }

    [Fact]
    public void A_decimal_rate_rounds_down_and_the_house_keeps_the_fraction()
    {
        // 1,001 × 9.8 = 9,809.8 ⇒ 9,809; the draw still balances to the coin.
        var ticket = Sold(1, BetKind.SpecialTens, ["7"], SheetLayout.North, unit: 1_001);

        var outcome = Settlement.Settle(North, [ticket]);

        Assert.Equal(9_809, outcome.Tickets[0].Returned);
        Assert.Equal(1_001 - 9_809, outcome.HouseNet);
        Assert.Equal(outcome.TotalCost, outcome.TotalReturned + outcome.HouseNet);
    }

    [Fact]
    public void A_draw_adds_up_by_player_and_for_the_house()
    {
        Ticket[] tickets =
        [
            Sold(1, BetKind.AnyPrize2, ["75", "41", "12"], SheetLayout.North),            // cost 81,000 → 392,000
            Sold(2, BetKind.Special2, ["12"], SheetLayout.North, player: PlayerB),         // cost 1,000 → 0
            Sold(3, BetKind.AllOf2, ["75", "90"], SheetLayout.North, player: PlayerB),     // cost 1,000 → 17,000
            Sold(4, BetKind.NoneOf4, ["12", "13", "14", "75"], SheetLayout.North),         // cost 1,000 → 0
        ];

        var outcome = Settlement.Settle(North, tickets);

        Assert.Equal([392_000L, 0L, 17_000L, 0L], outcome.Tickets.Select(t => t.Returned));
        Assert.Equal([new PlayerOutcome(PlayerA, 82_000, 392_000), new PlayerOutcome(PlayerB, 2_000, 17_000)], outcome.Players);
        Assert.Equal(84_000, outcome.TotalCost);
        Assert.Equal(409_000, outcome.TotalReturned);
        Assert.Equal(-325_000, outcome.HouseNet);
    }

    [Fact]
    public void A_corrupt_stored_ticket_throws_instead_of_settling()
    {
        var good = Sold(1, BetKind.AnyPrize2, ["75"], SheetLayout.North);

        Assert.Throws<ArgumentException>(() => Settlement.SettleOne(North, good with { Cost = good.Cost - 1 }));
        Assert.Throws<ArgumentException>(() => Settlement.SettleOne(North, good with { Numbers = ["75", "75"], Cost = 54_000 }));
        Assert.Throws<ArgumentException>(() => Settlement.SettleOne(North, good with { Numbers = ["5"] }));
        Assert.Throws<ArgumentException>(() => Settlement.SettleOne(North, Sold(1, BetKind.Head3, ["043"], SheetLayout.CentralAndSouth)));
    }

    [Fact]
    public void Tickets_settle_in_sale_order_each_once()
    {
        var first = Sold(2, BetKind.Special2, ["75"], SheetLayout.North);
        var earlier = Sold(1, BetKind.Special2, ["75"], SheetLayout.North);

        Assert.Throws<ArgumentException>(() => Settlement.Settle(North, [first, earlier]));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(North, [first, first]));
    }

    [Fact]
    public void Random_draws_settle_as_an_independent_reading_of_the_sheet_says()
    {
        var random = new SeededSource(28_10_2026);
        var checkedTickets = 0;
        for (var draw = 0; draw < 3_000; draw++)
        {
            var layout = draw % 2 == 0 ? SheetLayout.North : SheetLayout.CentralAndSouth;
            var sheet = PrizeSheet.Draw(layout, random);
            var tickets = new List<Ticket>();
            foreach (var kind in BetKinds.All.Where(kind => BetKinds.IsOffered(kind, layout)))
            {
                tickets.Add(Sold(tickets.Count + 1, kind, RandomNumbers(kind, random), layout, unit: 1_000 + random.NextBelow(5_000)));
            }

            var outcome = Settlement.Settle(sheet, tickets);

            foreach (var (ticket, result) in tickets.Zip(outcome.Tickets))
            {
                var (hits, numbersOut) = Oracle.Read(sheet, ticket);
                Assert.Equal(hits, result.Hits);
                Assert.Equal(numbersOut, result.NumbersOut);
                Assert.Equal(ticket.UnitStake * ticket.Price.RateBp * hits / Price.RateScale, result.Returned);
                checkedTickets++;
            }

            Assert.Equal(outcome.TotalCost, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(outcome.TotalCost, outcome.Players.Sum(p => p.Cost));
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(p => p.Returned));
        }

        // The check looked at something: every offered kind of both layouts, 3,000 times.
        Assert.Equal(1_500 * 14 + 1_500 * 16, checkedTickets);
    }

    private static string[] RandomNumbers(BetKind kind, SeededSource random)
    {
        var (least, most) = BetKinds.NumbersOf(kind);
        var count = least + random.NextBelow(most - least + 1);
        var digits = BetKinds.DigitsOf(kind);
        var space = digits switch { 1 => 10, 2 => 100, _ => 1_000 };
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        while (numbers.Count < count)
        {
            numbers.Add(random.NextBelow(space).ToString($"D{digits}", System.Globalization.CultureInfo.InvariantCulture));
        }

        return [.. numbers];
    }

    /// <summary>
    /// The meaning of each kind written again from docs/THIET-KE-LO-DE.md §4.2, as plain string work over the sheet's
    /// prizes — sharing nothing with <see cref="BetKinds"/> but the sheet itself.
    /// </summary>
    private static class Oracle
    {
        public static (int Hits, List<string> NumbersOut) Read(PrizeSheet sheet, Ticket ticket)
        {
            var north = sheet.Layout == SheetLayout.North;
            var all = sheet.Positions.Select(p => p.Number).ToList();
            var special = sheet.Special;
            var head = north ? sheet.NumbersOf(Prize.First)[0] : sheet.NumbersOf(Prize.Eighth)[0];
            List<string> faces = ticket.Kind switch
            {
                BetKind.AnyPrize2 or BetKind.AllOf2 or BetKind.AllOf3 or BetKind.AllOf4
                    or BetKind.NoneOf4 or BetKind.NoneOf8 or BetKind.NoneOf10 => [.. all.Select(n => n.Substring(n.Length - 2))],
                BetKind.AnyPrize3 => [.. all.Where(n => n.Length >= 3).Select(n => n.Substring(n.Length - 3))],
                BetKind.SpecialTens => [special.Substring(special.Length - 2, 1)],
                BetKind.SpecialUnits => [special.Substring(special.Length - 1)],
                BetKind.Special2 => [special.Substring(special.Length - 2)],
                BetKind.Head2 => [head.Substring(head.Length - 2)],
                BetKind.HeadAndSpecial2 => [head.Substring(head.Length - 2), special.Substring(special.Length - 2)],
                BetKind.Special3 => [special.Substring(special.Length - 3)],
                BetKind.Head3 => [sheet.NumbersOf(Prize.Seventh)[0]],
                BetKind.HeadAndSpecial3 => [sheet.NumbersOf(Prize.Seventh)[0], special.Substring(special.Length - 3)],
                _ => throw new ArgumentOutOfRangeException(nameof(ticket)),
            };

            var matches = faces.Count(face => ticket.Numbers.Contains(face));
            var numbersOut = ticket.Numbers.Where(faces.Contains).ToList();
            var hits = ticket.Kind switch
            {
                BetKind.AllOf2 or BetKind.AllOf3 or BetKind.AllOf4 => numbersOut.Count == ticket.Numbers.Count ? 1 : 0,
                BetKind.NoneOf4 or BetKind.NoneOf8 or BetKind.NoneOf10 => numbersOut.Count == 0 ? 1 : 0,
                _ => matches,
            };
            return (hits, numbersOut);
        }
    }
}

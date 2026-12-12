using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Games.TienLen.Tests;

/// <summary>
/// Chop money (owner decision 2026-10-10) adds lines to a settlement; it must change NOTHING for a round without a chop.
/// Pinned to the byte: ten thousand seeded outcomes without chops — two to four seats, any cards left, the winner out on
/// the 3♠ or not, instant wins, stakes from 1 to 10^11, any rake — are settled, every number of each settlement is written
/// out, and the text is hashed. The digest below was computed by the code as it was BEFORE chop money existed (P6.1,
/// commit 14ee8de); the same test, untouched, must keep giving it.
/// </summary>
public sealed class SettlementWithoutChopsTests
{
    private const string DigestBeforeChopMoney = "9acdb9f46d273b2a2054474e3548ad79bc0bc6ac7e603e098a6a6e90f1cca280";

    [Fact]
    public void A_round_without_chops_is_settled_to_the_byte_as_it_was_before_chop_money()
    {
        var random = new Random(20261010);
        var text = new StringBuilder();
        for (var round = 0; round < 10_000; round++)
        {
            var outcome = RandomHands.Outcome(random);
            var stake = random.Next(3) switch { 0 => random.Next(1, 100), 1 => random.Next(1, 100) * 1_000L, _ => random.NextInt64(1, 100_000_000_000) };
            var rake = random.Next(4) switch { 0 => 0, 1 => LightBombsRules.DefaultRakeBasisPoints, 2 => CardCountSettlement.WholeInBasisPoints, _ => random.Next(0, CardCountSettlement.WholeInBasisPoints + 1) };

            var settlement = CardCountSettlement.Settle(outcome, stake, rake);

            text.Append(CultureInfo.InvariantCulture, $"{settlement.WinnerSeat}|{settlement.Stake}|{settlement.RakeBasisPoints}|{settlement.Collected}|{settlement.Rake}|{settlement.WinnerNet}");
            foreach (var bill in settlement.Losers)
            {
                text.Append(CultureInfo.InvariantCulture, $"|{bill.Seat}:{bill.Cards}:{bill.Amount}");
                foreach (var line in bill.Lines)
                {
                    text.Append(CultureInfo.InvariantCulture, $"[{(int)line.Reason},{line.Count},{line.Cards},{line.Amount}]");
                }
            }

            text.Append('\n');
        }

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));

        Assert.True(digest == DigestBeforeChopMoney, $"The settlements of rounds without chops now hash to {digest}.");
    }

    /// <summary>
    /// And the shape a settlement has since chop money says nothing more of such a round than the bills pinned above, on
    /// the same ten thousand outcomes: every loser owes exactly the lines of its bill, receives nothing and bears no rake;
    /// the winner owes nothing, collects the bills in one line and bears the rake; there is no chop line of either kind,
    /// not even an empty one; and the nets are the old numbers with their sign.
    /// </summary>
    [Fact]
    public void A_round_without_chops_has_no_chop_line_and_its_seats_say_what_its_bills_said()
    {
        var random = new Random(20261010);
        for (var round = 0; round < 10_000; round++)
        {
            var outcome = RandomHands.Outcome(random);
            var stake = random.Next(3) switch { 0 => random.Next(1, 100), 1 => random.Next(1, 100) * 1_000L, _ => random.NextInt64(1, 100_000_000_000) };
            var rake = random.Next(4) switch { 0 => 0, 1 => LightBombsRules.DefaultRakeBasisPoints, 2 => CardCountSettlement.WholeInBasisPoints, _ => random.Next(0, CardCountSettlement.WholeInBasisPoints + 1) };
            var context = $"round {round}";

            var settlement = CardCountSettlement.Settle(outcome, stake, rake);

            Assert.True(settlement.Chops.IsEmpty && settlement.Seats.Length == outcome.Hands.Length, context);
            Assert.True(settlement.Seats.Select(seat => seat.Seat).SequenceEqual(outcome.Hands.Select(hand => hand.Seat)), context);
            foreach (var bill in settlement.Losers)
            {
                var loser = settlement.Seats.Single(seat => seat.Seat == bill.Seat);
                Assert.True(loser.Owes.SequenceEqual(bill.Lines) && loser.Receives.IsEmpty && loser.RakePaid == 0, $"{context}: seat {bill.Seat}");
                Assert.True(loser.Net == -bill.Amount && loser.OwedInCards == bill.Cards, $"{context}: seat {bill.Seat} nets {loser.Net}");
            }

            var winner = settlement.Seats.Single(seat => seat.Seat == settlement.WinnerSeat);
            var collected = new SettlementLine(SettlementReason.Collected, settlement.Losers.Length, settlement.Losers.Sum(bill => bill.Cards), settlement.Collected);
            Assert.True(winner.Owes.IsEmpty && winner.Receives.SequenceEqual([collected]) && winner.RakePaid == settlement.Rake, $"{context}: the winner");
            Assert.True(winner.Net == settlement.WinnerNet && winner.Net == settlement.Collected - settlement.Rake, $"{context}: the winner nets {winner.Net}");
        }
    }
}

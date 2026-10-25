using System.Collections.Immutable;

namespace Games.TienLen.Tests;

/// <summary>What one loser pays the winner at the end of the round, and why — the shape a settlement had before chop money.</summary>
/// <param name="Cards">The sum of the lines, in cards.</param>
/// <param name="Amount">The sum of the lines: <paramref name="Cards"/> times the stake.</param>
internal sealed record LoserBill(int Seat, ImmutableArray<SettlementLine> Lines, int Cards, long Amount);

/// <summary>
/// A settlement as it was before chop money (P6.1): "every loser pays the winner what it still holds". Chop money replaced
/// that shape by a net for every seat; the tests written before it keep their expectations, to the coin, by reading the
/// new settlement through this view — its seats' results with the chop lines taken out. For a round without chops the
/// view IS the whole settlement, which is what those tests pin (<see cref="SettlementWithoutChopsTests"/>).
/// </summary>
internal static class EndOfRoundView
{
    extension(RoundSettlement settlement)
    {
        /// <summary>The losers' end-of-round bills, by ascending seat.</summary>
        public ImmutableArray<LoserBill> Losers
        {
            get
            {
                var bills = ImmutableArray.CreateBuilder<LoserBill>(settlement.Seats.Length - 1);
                foreach (var seat in settlement.Seats)
                {
                    if (seat.Seat == settlement.WinnerSeat)
                    {
                        continue;
                    }

                    var lines = seat.Owes.RemoveAll(line => line.Reason == SettlementReason.ChopPaid);
                    var cards = 0;
                    long amount = 0;
                    foreach (var line in lines)
                    {
                        cards += line.Cards;
                        amount += line.Amount;
                    }

                    bills.Add(new LoserBill(seat.Seat, lines, cards, amount));
                }

                return bills.ToImmutable();
            }
        }

        /// <summary>What the winner keeps of what it collects at the end of the round.</summary>
        public long WinnerNet
        {
            get
            {
                var winner = settlement.Seats.Single(seat => seat.Seat == settlement.WinnerSeat);
                return winner.Receives.Single(line => line.Reason == SettlementReason.Collected).Amount - winner.RakePaid;
            }
        }
    }
}

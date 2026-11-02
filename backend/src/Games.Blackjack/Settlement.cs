using System.Collections.Immutable;

namespace Games.Blackjack;

/// <summary>A hand against the dealer's final cards.</summary>
public enum HandResult
{
    Lost = 1,
    Pushed = 2,
    Won = 3,

    /// <summary>A blackjack over anything but the dealer's: paid 3:2.</summary>
    Blackjack = 4,
}

/// <summary>What one hand gets back: <see cref="Returned"/> includes its bet.</summary>
public sealed record HandSettlement(HandResult Result, long Bet, long Returned);

/// <summary>
/// What one seat gets back at the end of the round: its hands, and its insurance when the dealer has a blackjack. A seat that left
/// the round (surrender, even money) is not here: its money was done when it left.
/// </summary>
public sealed record SeatSettlement(long PlayerId, ImmutableArray<HandSettlement> Hands, long Insurance, long InsuranceReturned)
{
    public long HandsBet => Hands.Sum(hand => hand.Bet);

    public long HandsReturned => Hands.Sum(hand => hand.Returned);

    /// <summary>Everything back: <c>mX</c> on the wire.</summary>
    public long Returned => HandsReturned + InsuranceReturned;

    /// <summary>Everything that stood in the round: what the escrow holds for this seat.</summary>
    public long Staked => HandsBet + Insurance;
}

/// <summary>A finished round's money: what each seat gets back, and what the house keeps or adds. Whole numbers; a division rounds down and its remainder is the house's.</summary>
public sealed record RoundSettlement(ImmutableArray<SeatSettlement> Seats)
{
    public long Staked => Seats.Sum(seat => seat.Staked);

    public long Returned => Seats.Sum(seat => seat.Returned);

    /// <summary>The house's share: negative when the round pays more than it took.</summary>
    public long HouseNet => Staked - Returned;
}

/// <summary>Pays a finished round: 1:1 a win, 3:2 a blackjack, the bet back a push, 2:1 an insurance against the dealer's blackjack (the rules image).</summary>
public static class Settlement
{
    public static RoundSettlement Of(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (round.Phase != RoundPhase.Finished)
        {
            throw new InvalidOperationException($"A round is settled once finished, not in {round.Phase}.");
        }

        var dealerBlackjack = round.DealerHasBlackjack;
        var dealerPoints = Hand.Points(round.Dealer);
        return new RoundSettlement(round.Seats
            .Where(seat => seat.Exit == SeatExit.None)
            .Select(seat => new SeatSettlement(
                seat.PlayerId,
                seat.Hands.Select(hand => HandOf(hand, seat.IsSplit, dealerPoints, dealerBlackjack)).ToImmutableArray(),
                seat.Insurance,
                dealerBlackjack ? checked(seat.Insurance * 3) : 0))
            .ToImmutableArray());
    }

    private static HandSettlement HandOf(PlayedHand hand, bool split, int dealerPoints, bool dealerBlackjack)
    {
        var points = Hand.Points(hand.Cards);
        var blackjack = Hand.IsBlackjack(hand.Cards, split);
        var result =
            points > Hand.Best ? HandResult.Lost
            : blackjack && dealerBlackjack ? HandResult.Pushed
            : blackjack ? HandResult.Blackjack
            : dealerBlackjack ? HandResult.Lost
            : dealerPoints > Hand.Best || points > dealerPoints ? HandResult.Won
            : points == dealerPoints ? HandResult.Pushed
            : HandResult.Lost;

        var returned = result switch
        {
            HandResult.Lost => 0,
            HandResult.Pushed => hand.Bet,
            HandResult.Won => checked(hand.Bet * 2),
            _ => checked(hand.Bet + (hand.Bet * 3 / 2)),
        };
        return new HandSettlement(result, hand.Bet, returned);
    }
}

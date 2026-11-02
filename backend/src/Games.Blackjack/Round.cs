using System.Collections.Immutable;

namespace Games.Blackjack;

/// <summary>Where a dealt round stands. Betting comes before it: bets are money and rows, and a round begins once they are closed.</summary>
public enum RoundPhase
{
    /// <summary>Insurance, even money and surrender, under the client's 7 s bar.</summary>
    Checking = 1,

    /// <summary>Seat by seat, hand by hand.</summary>
    Playing = 2,

    /// <summary>Every seat is through; the dealer has yet to play.</summary>
    DealerTurn = 3,

    /// <summary>The cards are final: <see cref="Settlement.Of"/> may be asked.</summary>
    Finished = 4,
}

/// <summary>How a seat left the round before its end, its money done there and then.</summary>
public enum SeatExit
{
    None = 0,

    /// <summary>Half the bet back (<c>1007</c>).</summary>
    Surrendered = 1,

    /// <summary>A blackjack against an up ace, paid 1:1 at once (<c>1005</c>).</summary>
    EvenMoney = 2,
}

/// <summary>What a player asks of a dealt round.</summary>
public enum MoveKind
{
    Hit = 1,
    Stand = 2,
    DoubleDown = 3,
    Split = 4,
    Insurance = 5,
    Surrender = 6,
    EvenMoney = 7,
}

/// <summary>Why a move is refused: the round is as it was, and no money moves.</summary>
public enum MoveRefusal
{
    /// <summary>The move belongs to another phase.</summary>
    WrongPhase = 1,

    /// <summary>The player has no seat in the round.</summary>
    NotInRound = 2,

    /// <summary>It is another seat's turn.</summary>
    NotYourTurn = 3,

    /// <summary>The move's own rule refuses: three cards doubled, a second split, an insurance bought twice…</summary>
    NotAllowed = 4,
}

/// <summary>A bet of the closed betting: what gets a seat dealt.</summary>
public sealed record SeatBet(int Seat, long PlayerId, long Bet);

/// <summary>A pair bet of the closed betting: on the two first cards of <paramref name="TargetId"/>'s seat.</summary>
public sealed record PairBet(long BettorId, long TargetId, long Amount);

/// <summary>A pair bet's end, at the deal: paid 11:1, so 12 × its amount back when it hits, nothing otherwise.</summary>
public sealed record PairResult(long BettorId, long TargetId, long Amount, bool Won, long Returned);

/// <param name="Cards">In the order dealt.</param>
/// <param name="Bet">What stands on the hand: doubled by a double down.</param>
/// <param name="Done">Nothing more happens to it (<c>iSt</c> on the wire).</param>
public sealed record PlayedHand(ImmutableArray<Card> Cards, long Bet, bool Doubled, bool Done);

/// <param name="Hands">
/// One, or two after a split — 🔴 in the client's order (docs/HOP-DONG-BLACKJACK.md §6): <c>Hands[0]</c> is <c>hand</c>, played first, holding the SECOND
/// card of the pair; <c>Hands[1]</c> is <c>2hand</c>, holding the first. The other way round and a ten and a king change places on screen.
/// </param>
public sealed record SeatState(int Seat, long PlayerId, long Insurance, SeatExit Exit, ImmutableArray<PlayedHand> Hands)
{
    public bool IsSplit => Hands.Length == 2;

    /// <summary>What of the seat's money still stands in the round: all of it back in the escrow, none once it has left.</summary>
    public long OpenStake => Exit == SeatExit.None ? Hands.Sum(hand => hand.Bet) + Insurance : 0;
}

/// <summary>Whose turn it is: the index of a seat in <see cref="Round.Seats"/> and of a hand in its <see cref="SeatState.Hands"/>.</summary>
public sealed record TurnAt(int SeatIndex, int HandIndex);

/// <summary>A deal's result: the round, and the pair bets it ended.</summary>
public sealed record DealOutcome(Round Round, ImmutableArray<PairResult> Pairs);

/// <summary>
/// A move's result: the round after it, or the round as it was with <see cref="Refusal"/>. The money it asks, all of one
/// transaction — <see cref="Charged"/> out of the player's wallet into the escrow; <see cref="Released"/> out of the escrow,
/// <see cref="Paid"/> of it and whatever more into the wallet, the difference the house's.
/// </summary>
public sealed record MoveResult(Round Round, MoveRefusal? Refusal, long Charged, long Released, long Paid)
{
    public static MoveResult Refused(Round round, MoveRefusal refusal) => new(round, refusal, 0, 0, 0);
}

/// <summary>
/// One dealt round of Blackjack: an immutable value, read from the store and written back, so a round survives its host. Nothing
/// here knows a table, a socket, a clock or money's accounts. Rules: docs/THIET-KE-BLACKJACK.md §3.
/// </summary>
/// <param name="Dealer">The up card, then the hole card, then what it draws. 🔴 Only the settled round's goes on the wire.</param>
/// <param name="Seats">By seat number: the order of the turns.</param>
/// <param name="Turn">Null out of <see cref="RoundPhase.Playing"/>.</param>
public sealed record Round(RoundPhase Phase, ImmutableArray<Card> Dealer, ImmutableArray<SeatState> Seats, TurnAt? Turn)
{
    public Card DealerUp => Dealer[0];

    public bool DealerHasBlackjack => Hand.IsBlackjack(Dealer);

    /// <summary>Whose turn it is, or null.</summary>
    public long? TurnPlayer => Turn is { } turn ? Seats[turn.SeatIndex].PlayerId : null;

    /// <summary>Checking has nothing left to wait for: every seat has left the round.</summary>
    public bool CheckingIsOver => Phase == RoundPhase.Checking && Seats.All(seat => seat.Exit != SeatExit.None);

    /// <summary>What of the seats' money still stands in the round: what its escrow holds.</summary>
    public long OpenStake => Seats.Sum(seat => seat.OpenStake);

    /// <summary>
    /// Deals two cards to every seat and two to the dealer, and ends the pair bets. A dealer's blackjack under an up ten-valued card
    /// ends the round there (Q6, the client's own path, …FullScreenGameView.ts:338-352); under an up ace it waits for the insurance.
    /// </summary>
    public static DealOutcome Deal(IEnumerable<SeatBet> bets, IEnumerable<PairBet> pairBets, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(pairBets);
        ArgumentNullException.ThrowIfNull(random);

        var seats = bets.OrderBy(bet => bet.Seat).ToArray();
        if (seats.Length == 0)
        {
            throw new ArgumentException("A round is dealt to one seat or more.", nameof(bets));
        }

        if (seats.Select(bet => bet.Seat).Distinct().Count() != seats.Length || seats.Select(bet => bet.PlayerId).Distinct().Count() != seats.Length)
        {
            throw new ArgumentException("A seat, and a player, once a round.", nameof(bets));
        }

        if (seats.Any(bet => bet.Bet <= 0))
        {
            throw new ArgumentException("A dealt seat has a bet.", nameof(bets));
        }

        var used = new List<Card>((seats.Length + 1) * 2);
        Card Next()
        {
            var card = Shoe.Draw(used, random);
            used.Add(card);
            return card;
        }

        var holding = seats.Select(_ => new List<Card>(2)).ToArray();
        var dealer = new List<Card>(2);
        for (var round = 0; round < 2; round++)
        {
            foreach (var hand in holding)
            {
                hand.Add(Next());
            }

            dealer.Add(Next());
        }

        var states = seats
            .Select((bet, index) => new SeatState(bet.Seat, bet.PlayerId, 0, SeatExit.None, [new PlayedHand([.. holding[index]], bet.Bet, false, Hand.IsBlackjack(holding[index]))]))
            .ToImmutableArray();

        var pairs = pairBets.Select(bet =>
        {
            var target = states.FirstOrDefault(seat => seat.PlayerId == bet.TargetId)
                ?? throw new ArgumentException($"A pair bet on player {bet.TargetId}, who has no seat.", nameof(pairBets));
            if (bet.Amount <= 0 || !states.Any(seat => seat.PlayerId == bet.BettorId))
            {
                throw new ArgumentException($"A pair bet of {bet.Amount} from player {bet.BettorId}, who has no seat.", nameof(pairBets));
            }

            var won = Hand.IsPair(target.Hands[0].Cards);
            return new PairResult(bet.BettorId, bet.TargetId, bet.Amount, won, won ? checked(bet.Amount * 12) : 0);
        }).ToImmutableArray();

        var finished = dealer[0].IsTenValued && Hand.IsBlackjack(dealer);
        return new DealOutcome(new Round(finished ? RoundPhase.Finished : RoundPhase.Checking, [.. dealer], states, null), pairs);
    }

    /// <summary>The move of <paramref name="playerId"/>, by the rules of the phase it comes in. Refused, it changes nothing and draws nothing.</summary>
    public MoveResult Apply(long playerId, MoveKind move, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var seatIndex = -1;
        for (var index = 0; index < Seats.Length && seatIndex < 0; index++)
        {
            seatIndex = Seats[index].PlayerId == playerId ? index : -1;
        }

        if (seatIndex < 0)
        {
            return MoveResult.Refused(this, MoveRefusal.NotInRound);
        }

        return move switch
        {
            MoveKind.Insurance or MoveKind.Surrender or MoveKind.EvenMoney => Phase != RoundPhase.Checking
                ? MoveResult.Refused(this, MoveRefusal.WrongPhase)
                : CheckingMove(seatIndex, move),
            MoveKind.Hit or MoveKind.Stand or MoveKind.DoubleDown or MoveKind.Split => Phase != RoundPhase.Playing
                ? MoveResult.Refused(this, MoveRefusal.WrongPhase)
                : Turn is not { } turn || turn.SeatIndex != seatIndex
                    ? MoveResult.Refused(this, MoveRefusal.NotYourTurn)
                    : TurnMove(turn, move, random),
            _ => throw new ArgumentOutOfRangeException(nameof(move), move, "Unknown move."),
        };
    }

    /// <summary>The seat on its turn stands: what a turn's clock does when it runs out, whoever is at the seat (Q7).</summary>
    public MoveResult StandForTurn()
    {
        if (Phase != RoundPhase.Playing || Turn is not { } turn)
        {
            return MoveResult.Refused(this, MoveRefusal.WrongPhase);
        }

        return new MoveResult(WithHand(turn, Seats[turn.SeatIndex].Hands[turn.HandIndex] with { Done = true }).NextTurn(turn), null, 0, 0, 0);
    }

    /// <summary>The checking bar is over: the dealer's blackjack under an up ace ends the round, otherwise the first hand with something to do plays.</summary>
    public Round EndChecking()
    {
        if (Phase != RoundPhase.Checking)
        {
            throw new InvalidOperationException($"Checking ends in the checking phase, not in {Phase}.");
        }

        return DealerHasBlackjack ? this with { Phase = RoundPhase.Finished } : (this with { Phase = RoundPhase.Playing }).NextTurn(null);
    }

    /// <summary>
    /// The dealer's turn: it draws while under 17 — its best count, so it stands on a soft 17 (the rules image) — and not at all when no
    /// hand is left that its cards could change (Q7): everyone bust, gone, or holding a blackjack.
    /// </summary>
    public Round PlayDealer(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (Phase != RoundPhase.DealerTurn)
        {
            throw new InvalidOperationException($"The dealer plays on its turn, not in {Phase}.");
        }

        var dealer = Dealer.ToBuilder();
        var contest = Seats.Any(seat => seat.Exit == SeatExit.None
            && seat.Hands.Any(hand => !Hand.IsBust(hand.Cards) && !Hand.IsBlackjack(hand.Cards, seat.IsSplit)));
        if (contest)
        {
            var used = CardsOut().ToList();
            while (Hand.Points(dealer) < 17)
            {
                var card = Shoe.Draw(used, random);
                used.Add(card);
                dealer.Add(card);
            }
        }

        return this with { Phase = RoundPhase.Finished, Dealer = dealer.ToImmutable(), Turn = null };
    }

    /// <summary>Every card out of the shoe in this round, the hole card among them.</summary>
    public IEnumerable<Card> CardsOut() => Dealer.Concat(Seats.SelectMany(seat => seat.Hands).SelectMany(hand => hand.Cards));

    private MoveResult CheckingMove(int seatIndex, MoveKind move)
    {
        var seat = Seats[seatIndex];
        var hand = seat.Hands[0];
        if (seat.Exit != SeatExit.None)
        {
            return MoveResult.Refused(this, MoveRefusal.NotAllowed);
        }

        var blackjack = Hand.IsBlackjack(hand.Cards);
        switch (move)
        {
            case MoveKind.Insurance:
                var price = hand.Bet / 2;
                if (!DealerUp.IsAce || blackjack || seat.Insurance > 0 || price == 0)
                {
                    return MoveResult.Refused(this, MoveRefusal.NotAllowed);
                }

                return new MoveResult(WithSeat(seatIndex, seat with { Insurance = price }), null, price, 0, 0);

            case MoveKind.Surrender:
                if (DealerUp.IsAce || Hand.Points(hand.Cards) == Hand.Best)
                {
                    return MoveResult.Refused(this, MoveRefusal.NotAllowed);
                }

                // Half back, rounded down; the escrow gives up the whole bet and the rest is the house's (CLAUDE.md rule 8).
                return new MoveResult(WithExit(seatIndex, SeatExit.Surrendered), null, 0, hand.Bet, hand.Bet / 2);

            case MoveKind.EvenMoney:
                if (!DealerUp.IsAce || !blackjack)
                {
                    return MoveResult.Refused(this, MoveRefusal.NotAllowed);
                }

                return new MoveResult(WithExit(seatIndex, SeatExit.EvenMoney), null, 0, hand.Bet, checked(hand.Bet * 2));

            default:
                throw new ArgumentOutOfRangeException(nameof(move), move, "Not a move of the checking phase.");
        }
    }

    private MoveResult TurnMove(TurnAt turn, MoveKind move, IRandomSource random)
    {
        var seat = Seats[turn.SeatIndex];
        var hand = seat.Hands[turn.HandIndex];
        switch (move)
        {
            case MoveKind.Stand:
                return new MoveResult(WithHand(turn, hand with { Done = true }).NextTurn(turn), null, 0, 0, 0);

            case MoveKind.Hit:
                var drawn = hand.Cards.Add(Shoe.Draw(CardsOut(), random));
                return new MoveResult(WithHand(turn, hand with { Cards = drawn, Done = Hand.Points(drawn) >= Hand.Best }).NextTurn(turn), null, 0, 0, 0);

            case MoveKind.DoubleDown:
                if (hand.Cards.Length != 2)
                {
                    return MoveResult.Refused(this, MoveRefusal.NotAllowed);
                }

                var doubled = hand with { Cards = hand.Cards.Add(Shoe.Draw(CardsOut(), random)), Bet = checked(hand.Bet * 2), Doubled = true, Done = true };
                return new MoveResult(WithHand(turn, doubled).NextTurn(turn), null, hand.Bet, 0, 0);

            case MoveKind.Split:
                if (seat.IsSplit || !Hand.CanSplit(hand.Cards))
                {
                    return MoveResult.Refused(this, MoveRefusal.NotAllowed);
                }

                // The client's order (Hands' remark): the first hand holds the second card. Each draws one at once; a 21 is done.
                var used = CardsOut().ToList();
                var forSecond = Shoe.Draw(used, random);
                used.Add(forSecond);
                var forFirst = Shoe.Draw(used, random);
                ImmutableArray<Card> first = [hand.Cards[1], forFirst];
                ImmutableArray<Card> second = [hand.Cards[0], forSecond];
                var split = seat with
                {
                    Hands =
                    [
                        new PlayedHand(first, hand.Bet, false, Hand.Points(first) == Hand.Best),
                        new PlayedHand(second, hand.Bet, false, Hand.Points(second) == Hand.Best),
                    ],
                };
                return new MoveResult(WithSeat(turn.SeatIndex, split).AtHandOrNext(turn.SeatIndex), null, hand.Bet, 0, 0);

            default:
                throw new ArgumentOutOfRangeException(nameof(move), move, "Not a move of a turn.");
        }
    }

    private Round WithExit(int seatIndex, SeatExit exit)
    {
        var seat = Seats[seatIndex];
        return WithSeat(seatIndex, seat with { Exit = exit, Hands = seat.Hands.Select(hand => hand with { Done = true }).ToImmutableArray() });
    }

    private Round WithSeat(int seatIndex, SeatState seat) => this with { Seats = Seats.SetItem(seatIndex, seat) };

    private Round WithHand(TurnAt turn, PlayedHand hand)
    {
        var seat = Seats[turn.SeatIndex];
        return WithSeat(turn.SeatIndex, seat with { Hands = seat.Hands.SetItem(turn.HandIndex, hand) });
    }

    /// <summary>The first hand after <paramref name="from"/> with something to do; none left, the dealer's turn. A hand not done keeps the turn.</summary>
    private Round NextTurn(TurnAt? from)
    {
        for (var seatIndex = from?.SeatIndex ?? 0; seatIndex < Seats.Length; seatIndex++)
        {
            var seat = Seats[seatIndex];
            if (seat.Exit != SeatExit.None)
            {
                continue;
            }

            var firstHand = from is { } at && at.SeatIndex == seatIndex ? at.HandIndex : 0;
            for (var handIndex = firstHand; handIndex < seat.Hands.Length; handIndex++)
            {
                if (!seat.Hands[handIndex].Done)
                {
                    return this with { Turn = new TurnAt(seatIndex, handIndex) };
                }
            }
        }

        return this with { Phase = RoundPhase.DealerTurn, Turn = null };
    }

    private Round AtHandOrNext(int seatIndex) => NextTurn(new TurnAt(seatIndex, 0));
}

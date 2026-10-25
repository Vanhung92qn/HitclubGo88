using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>Why a seat's command changed nothing.</summary>
public enum RoundRefusal
{
    /// <summary>The seat was not dealt into this round.</summary>
    NotDealt,

    /// <summary>The cards sent are not exactly the thirteen dealt to the seat.</summary>
    WrongCards,

    /// <summary>The seat already said "Xếp xong" (or declared): it must "Xếp lại" first.</summary>
    AlreadySubmitted,

    /// <summary>"Xếp lại" from a seat that is still arranging.</summary>
    NotSubmitted,

    /// <summary>"Xếp lại" after a Mậu Binh was accepted: a declaration is final.</summary>
    Declared,

    /// <summary>"Báo Binh" for a hand that is no Mậu Binh as laid out — the client says "Báo Binh không thành công!".</summary>
    NotANatural,

    /// <summary>The round is over.</summary>
    Closed,
}

/// <summary>A command's answer: accepted, or why not; for an accepted declaration, the Mậu Binh.</summary>
public readonly record struct RoundAnswer(RoundRefusal? Refusal, NaturalKind? Natural = null)
{
    public bool Accepted => Refusal is null;

    internal static RoundAnswer Yes { get; } = new(null);

    internal static RoundAnswer No(RoundRefusal refusal) => new(refusal);
}

/// <summary>
/// One round of Mậu Binh between the deal and the result: every seat arranges at once, no turns. A seat moves cards
/// (<c>606</c>), says "Xếp xong" (<c>603</c>), takes it back with "Xếp lại" (<c>604</c>) or declares a Mậu Binh with
/// "Báo Binh" (<c>605</c>, final). The round closes when every seat has said it is done, or when the clock says so; a seat
/// still arranging then is laid out by <see cref="AutoArrange"/> (owner, L6), and a Mậu Binh nobody declared plays as rows
/// (owner, L5).
/// </summary>
public sealed class Round
{
    private readonly ImmutableDictionary<int, SeatState> _seats;

    private Round(Deal deal)
    {
        Deal = deal;
        _seats = deal.Hands.ToImmutableDictionary(h => h.Seat, h => new SeatState(h.Cards));
        Seats = [.. deal.Hands.Select(h => h.Seat)];
    }

    public Deal Deal { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<int> Seats { get; }

    public bool IsClosed => Plays is not null;

    /// <summary>Every seat has said "Xếp xong" or declared: the round can close now.</summary>
    public bool AllSubmitted => _seats.Values.All(s => s.Submitted);

    /// <summary>What each seat plays, once the round is closed; by ascending seat.</summary>
    public ImmutableArray<SeatPlay>? Plays { get; private set; }

    /// <summary>The seats the server laid out at the close because they had not said "Xếp xong".</summary>
    public ImmutableArray<int> Arranged { get; private set; } = [];

    public static Round Start(Deal deal) => new(deal ?? throw new ArgumentNullException(nameof(deal)));

    /// <summary>The seat's cards as dealt.</summary>
    public ImmutableArray<Card> HandOf(int seat) => State(seat).Hand;

    /// <summary>The seat's rows as last laid out — dealt order until it moves a card.</summary>
    public Arrangement ArrangementOf(int seat) => State(seat).Current;

    public bool IsSubmitted(int seat) => State(seat).Submitted;

    public NaturalKind? DeclaredOf(int seat) => State(seat).Natural;

    /// <summary><c>606</c>: the seat moved cards. Accepted only while it is arranging.</summary>
    public RoundAnswer Update(int seat, IReadOnlyList<int>? codes) => Arranging(seat, codes, (state, arrangement) =>
    {
        state.Current = arrangement;
        return RoundAnswer.Yes;
    });

    /// <summary><c>603</c>: "Xếp xong" with the rows as sent.</summary>
    public RoundAnswer Submit(int seat, IReadOnlyList<int>? codes) => Arranging(seat, codes, (state, arrangement) =>
    {
        state.Current = arrangement;
        state.Submitted = true;
        return RoundAnswer.Yes;
    });

    /// <summary><c>605</c>: "Báo Binh" with the rows as sent. Accepted only when they are a Mậu Binh; then final.</summary>
    public RoundAnswer Declare(int seat, IReadOnlyList<int>? codes) => Arranging(seat, codes, (state, arrangement) =>
    {
        if (Naturals.Of(arrangement) is not { } natural)
        {
            return RoundAnswer.No(RoundRefusal.NotANatural);
        }

        state.Current = arrangement;
        state.Submitted = true;
        state.Natural = natural;
        return new RoundAnswer(null, natural);
    });

    /// <summary><c>604</c>: "Xếp lại" — back to arranging, rows kept as they were.</summary>
    public RoundAnswer Rearrange(int seat)
    {
        if (IsClosed)
        {
            return RoundAnswer.No(RoundRefusal.Closed);
        }

        if (!_seats.TryGetValue(seat, out var state))
        {
            return RoundAnswer.No(RoundRefusal.NotDealt);
        }

        if (state.Natural is not null)
        {
            return RoundAnswer.No(RoundRefusal.Declared);
        }

        if (!state.Submitted)
        {
            return RoundAnswer.No(RoundRefusal.NotSubmitted);
        }

        state.Submitted = false;
        return RoundAnswer.Yes;
    }

    /// <summary>
    /// Ends the arranging: every seat still arranging is laid out by <see cref="AutoArrange"/>, then the round is settled.
    /// Once only.
    /// </summary>
    public Settlement Close(long stake, int rakeBasisPoints = Settlement.DefaultRakeBasisPoints)
    {
        if (IsClosed)
        {
            throw new InvalidOperationException("The round is already closed.");
        }

        var arranged = ImmutableArray.CreateBuilder<int>();
        var plays = ImmutableArray.CreateBuilder<SeatPlay>(Seats.Length);
        foreach (var seat in Seats)
        {
            var state = _seats[seat];
            if (!state.Submitted)
            {
                state.Current = AutoArrange.Best(state.Hand);
                state.Submitted = true;
                arranged.Add(seat);
            }

            plays.Add(new SeatPlay(seat, state.Current, state.Natural));
        }

        var played = plays.MoveToImmutable();
        var settlement = Settlement.Settle(played, stake, rakeBasisPoints);
        Plays = played;
        Arranged = arranged.ToImmutable();
        return settlement;
    }

    private RoundAnswer Arranging(int seat, IReadOnlyList<int>? codes, Func<SeatState, Arrangement, RoundAnswer> accept)
    {
        if (IsClosed)
        {
            return RoundAnswer.No(RoundRefusal.Closed);
        }

        if (!_seats.TryGetValue(seat, out var state))
        {
            return RoundAnswer.No(RoundRefusal.NotDealt);
        }

        if (state.Submitted)
        {
            return RoundAnswer.No(RoundRefusal.AlreadySubmitted);
        }

        return Arrangement.Parse(codes, state.Hand) is { } arrangement ? accept(state, arrangement) : RoundAnswer.No(RoundRefusal.WrongCards);
    }

    private SeatState State(int seat) =>
        _seats.TryGetValue(seat, out var state) ? state : throw new ArgumentOutOfRangeException(nameof(seat), seat, "The seat is not in the round.");

    private sealed class SeatState(ImmutableArray<Card> hand)
    {
        public ImmutableArray<Card> Hand { get; } = hand;

        public Arrangement Current { get; set; } = Arrangement.Of(hand);

        public bool Submitted { get; set; }

        public NaturalKind? Natural { get; set; }
    }
}

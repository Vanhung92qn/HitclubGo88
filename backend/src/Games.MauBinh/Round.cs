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
}

/// <summary>
/// A command's answer: the round after it — the same round when refused — and why not; for an accepted declaration, the
/// Mậu Binh.
/// </summary>
public sealed record RoundMove(Round Next, RoundRefusal? Refusal, NaturalKind? Natural = null)
{
    public bool Accepted => Refusal is null;
}

/// <summary>A round closed: what each seat played (by ascending seat), the seats the server laid out, and the settlement.</summary>
public sealed record RoundClosed(ImmutableArray<SeatPlay> Plays, ImmutableArray<int> Arranged, Settlement Settlement);

/// <summary>Where one seat stands while the round is arranged.</summary>
/// <param name="Hand">Its thirteen cards as dealt.</param>
/// <param name="Current">Its rows as last laid out — dealt order until it moves a card.</param>
/// <param name="Submitted">It said "Xếp xong" or declared.</param>
/// <param name="Natural">The Mậu Binh accepted at its declaration: final.</param>
public sealed record SeatArranging(ImmutableArray<Card> Hand, Arrangement Current, bool Submitted, NaturalKind? Natural);

/// <summary>
/// One round of Mậu Binh between the deal and the result, as a VALUE: every command answers the round after it and never
/// changes this one. Every seat arranges at once, no turns. A seat moves cards (<c>606</c>), says "Xếp xong" (<c>603</c>),
/// takes it back with "Xếp lại" (<c>604</c>) or declares a Mậu Binh with "Báo Binh" (<c>605</c>, final). The round closes
/// when every seat has said it is done, or when the clock says so; a seat still arranging then is laid out by
/// <see cref="AutoArrange"/> (owner, L6), and a Mậu Binh nobody declared plays as rows (owner, L5). It is played under one
/// version's rules (<see cref="Rules"/>), from its start to its settlement.
/// </summary>
public sealed class Round
{
    private readonly ImmutableSortedDictionary<int, SeatArranging> _seats;

    private Round(Deal deal, IMauBinhRules rules, ImmutableSortedDictionary<int, SeatArranging> seats)
    {
        Deal = deal;
        Rules = rules;
        _seats = seats;
    }

    public Deal Deal { get; }

    /// <summary>The version's rules: the server's layout of a seat that ran out of time and the settlement are theirs.</summary>
    public IMauBinhRules Rules { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<int> Seats => [.. _seats.Keys];

    /// <summary>Every seat has said "Xếp xong" or declared: the round can close now.</summary>
    public bool AllSubmitted => _seats.Values.All(s => s.Submitted);

    public static Round Start(Deal deal, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(rules);
        return new Round(deal, rules, deal.Hands.ToImmutableSortedDictionary(h => h.Seat, h => new SeatArranging(h.Cards, Arrangement.Of(h.Cards), false, null)));
    }

    /// <summary>Where a seat of the round stands.</summary>
    public SeatArranging SeatOf(int seat) =>
        _seats.TryGetValue(seat, out var state) ? state : throw new ArgumentOutOfRangeException(nameof(seat), seat, "The seat is not in the round.");

    public bool IsDealt(int seat) => _seats.ContainsKey(seat);

    /// <summary><c>606</c>: the seat moved cards. Accepted only while it is arranging.</summary>
    public RoundMove Update(int seat, IReadOnlyList<int>? codes) =>
        Arranging(seat, codes, (state, arrangement) => Accept(seat, state with { Current = arrangement }));

    /// <summary><c>603</c>: "Xếp xong" with the rows as sent.</summary>
    public RoundMove Submit(int seat, IReadOnlyList<int>? codes) =>
        Arranging(seat, codes, (state, arrangement) => Accept(seat, state with { Current = arrangement, Submitted = true }));

    /// <summary><c>605</c>: "Báo Binh" with the rows as sent. Accepted only when they are a Mậu Binh; then final.</summary>
    public RoundMove Declare(int seat, IReadOnlyList<int>? codes) =>
        Arranging(seat, codes, (state, arrangement) => Naturals.Of(arrangement) is { } natural
            ? Accept(seat, state with { Current = arrangement, Submitted = true, Natural = natural }) with { Natural = natural }
            : new RoundMove(this, RoundRefusal.NotANatural));

    /// <summary><c>604</c>: "Xếp lại" — back to arranging, rows kept as they were.</summary>
    public RoundMove Rearrange(int seat)
    {
        if (!_seats.TryGetValue(seat, out var state))
        {
            return new RoundMove(this, RoundRefusal.NotDealt);
        }

        if (state.Natural is not null)
        {
            return new RoundMove(this, RoundRefusal.Declared);
        }

        return state.Submitted ? Accept(seat, state with { Submitted = false }) : new RoundMove(this, RoundRefusal.NotSubmitted);
    }

    /// <summary>
    /// Ends the arranging: every seat still arranging is laid out by <see cref="AutoArrange"/>, then the round is settled.
    /// This round is left as it was.
    /// </summary>
    public RoundClosed Close(long stake, int rakeBasisPoints = Settlement.DefaultRakeBasisPoints)
    {
        var arranged = ImmutableArray.CreateBuilder<int>();
        var plays = ImmutableArray.CreateBuilder<SeatPlay>(_seats.Count);
        foreach (var (seat, state) in _seats)
        {
            var rows = state.Current;
            if (!state.Submitted)
            {
                rows = AutoArrange.Best(state.Hand, Rules);
                arranged.Add(seat);
            }

            plays.Add(new SeatPlay(seat, rows, state.Natural));
        }

        var played = plays.MoveToImmutable();
        return new RoundClosed(played, arranged.ToImmutable(), Settlement.Settle(played, Rules, stake, rakeBasisPoints));
    }

    private RoundMove Accept(int seat, SeatArranging state) => new(new Round(Deal, Rules, _seats.SetItem(seat, state)), null);

    private RoundMove Arranging(int seat, IReadOnlyList<int>? codes, Func<SeatArranging, Arrangement, RoundMove> accept)
    {
        if (!_seats.TryGetValue(seat, out var state))
        {
            return new RoundMove(this, RoundRefusal.NotDealt);
        }

        if (state.Submitted)
        {
            return new RoundMove(this, RoundRefusal.AlreadySubmitted);
        }

        return Arrangement.Parse(codes, state.Hand) is { } arrangement ? accept(state, arrangement) : new RoundMove(this, RoundRefusal.WrongCards);
    }
}

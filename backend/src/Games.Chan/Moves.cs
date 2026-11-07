namespace Games.Chan;

/// <summary>What a seat (or the machine for it) does. One per client command (docs/HOP-DONG-CHAN.md §4).</summary>
public abstract record Move
{
    /// <summary><c>cbc {nocIndex}</c>: the dealer drawer drops the five spare cards on a group, which becomes the stock (1–5).</summary>
    public sealed record ChooseStock(int Group) : Move;

    /// <summary><c>cbc {index, nocIndex}</c>: the dealer drawer turns the top card of another group (1–5); its rank finds the dealer.</summary>
    public sealed record ChooseFlip(int Group) : Move;

    /// <summary><c>cdc</c>: draw from the stock instead of eating the card lying in front.</summary>
    public sealed record Draw : Move;

    /// <summary><c>cec {selectCard}</c>: eat the card in question with <paramref name="HandCard"/> from the hand (a same pair or a rank pair).</summary>
    public sealed record Eat(Card HandCard) : Move;

    /// <summary><c>cst</c>, "Dưới": leave the card just drawn to the next seat.</summary>
    public sealed record Pass : Move;

    /// <summary><c>cpc {cardId}</c>: discard after eating (or the dealer's first card).</summary>
    public sealed record Discard(Card Card) : Move;

    /// <summary><c>cc</c>: claim (chíu) the fourth card of a face held three of.</summary>
    public sealed record Claim : Move;

    /// <summary><c>kcr</c>: let a claim go.</summary>
    public sealed record SkipClaim : Move;

    /// <summary><c>ctc {cardId}</c>: after a claim, put a card in the place of the one claimed.</summary>
    public sealed record ReturnCard(Card Card) : Move;

    /// <summary><c>cbu</c>: declare a win on a drawn card (or, for the dealer, on the dealt hand).</summary>
    public sealed record DeclareWin : Move;

    /// <summary><c>kur</c>: let a win go (a later win is then penalised under some rules).</summary>
    public sealed record SkipWin : Move;

    /// <summary><c>cuc</c>: claim the fourth card of a face held three of and win on it.</summary>
    public sealed record ClaimWin : Move;

    /// <summary><c>kcur</c>: let a claim win go.</summary>
    public sealed record SkipClaimWin : Move;

    /// <summary><c>cx {type}</c>: the winner calls his patterns.</summary>
    public sealed record CallOut(PatternTally Called) : Move;
}

/// <summary>Why a move was refused; each maps to the client's error code (Config7992.ts:35-71, 274-288).</summary>
public enum Refusal
{
    /// <summary>Not this seat's move now (<c>0047</c>).</summary>
    NotYourTurn = 1,

    /// <summary>The card is not in the hand, or makes no pair (<c>0121</c>).</summary>
    BadCard = 2,

    /// <summary>No claim to make (<c>0118</c>).</summary>
    CannotClaim = 3,

    /// <summary>No win to declare (<c>0119</c>).</summary>
    CannotWin = 4,

    /// <summary>The seat is flagged and plays no more (<c>0120</c>).</summary>
    Flagged = 5,

    /// <summary>No drawing now (<c>0123</c>).</summary>
    CannotDraw = 6,

    /// <summary>This seat declared its win already (<c>0127</c>).</summary>
    AlreadyDeclared = 7,

    /// <summary>Not this seat's call (<c>0128</c>).</summary>
    CannotCall = 8,

    /// <summary>Called already (<c>0129</c>).</summary>
    AlreadyCalled = 9,
}

/// <summary>What a seat may do now — one bit per client button (<c>ac</c>, Config7992.ts:257-273).</summary>
[Flags]
public enum SeatOptions
{
    None = 0,
    Discard = 1 << 0,
    Eat = 1 << 1,
    Pass = 1 << 2,
    DeclareWin = 1 << 3,
    Claim = 1 << 4,
    Draw = 1 << 5,
    ReturnCard = 1 << 6,
    ChooseDealer = 1 << 7,
    SkipClaim = 1 << 8,
    ClaimWin = 1 << 9,
    SkipClaimWin = 1 << 10,
    SkipWin = 1 << 11,
    Call = 1 << 12,
}

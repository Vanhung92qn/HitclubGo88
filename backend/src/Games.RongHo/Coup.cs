namespace Games.RongHo;

/// <summary>
/// Who won a coup. The value is the client's result code (<c>gr</c> of 907/202): 1 Dragon, 2 Tiger, 3 Tie — the only codes
/// that light the right bet area on FINISH_GAME (RHViewController.ts:1284-1290; docs/HOP-DONG-RONG-HO.md §5.5).
/// </summary>
public enum Winner
{
    Dragon = 1,
    Tiger = 2,
    Tie = 3,
}

/// <summary>
/// The five ways a coup can end as far as money is concerned: who won and, when a side won, the colour of that side's card.
/// Every gate pays the same within a kind — what auto-lose and the admin's set result choose between.
/// </summary>
public enum CoupKind
{
    DragonBlack = 0,
    DragonRed = 1,
    TigerBlack = 2,
    TigerRed = 3,
    Tie = 4,
}

/// <summary>
/// One round's deal: the Dragon's card and the Tiger's card. The higher rank wins — ace lowest, king highest — and equal
/// ranks are a tie whatever the suits (docs/THIET-KE-RONG-HO.md §3.1).
/// </summary>
public readonly record struct Coup(Card DragonCard, Card TigerCard)
{
    public Winner Winner =>
        DragonCard.Rank > TigerCard.Rank ? Winner.Dragon
        : DragonCard.Rank < TigerCard.Rank ? Winner.Tiger
        : Winner.Tie;

    /// <summary>The client's result code (<c>gr</c>): 1, 2 or 3.</summary>
    public int ResultCode => (int)Winner;

    public CoupKind Kind => Winner switch
    {
        Winner.Dragon => DragonCard.IsBlack ? CoupKind.DragonBlack : CoupKind.DragonRed,
        Winner.Tiger => TigerCard.IsBlack ? CoupKind.TigerBlack : CoupKind.TigerRed,
        _ => CoupKind.Tie,
    };

    /// <summary>The coup kind a pair of cards falls in, without building the coup.</summary>
    public static CoupKind KindOf(Card dragonCard, Card tigerCard) => new Coup(dragonCard, tigerCard).Kind;
}

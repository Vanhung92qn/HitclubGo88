namespace Games.Blackjack;

/// <summary>Why a bet is refused before any money moves.</summary>
public enum BetRefusal
{
    /// <summary>Not a positive whole number of stakes: the chips are 1, 2, 4 and 10 stakes (…FullScreenGameView.ts:554-557).</summary>
    NotAMultiple = 1,

    /// <summary>Above what one player may place on the round (<c>MB</c>), or on one seat's pair.</summary>
    OverLimit = 2,

    /// <summary>A pair bet from a player with no main bet: its entry of 1003 would be dealt two cards it does not hold (docs/HOP-DONG-BLACKJACK.md §6).</summary>
    NoMainBet = 3,

    /// <summary>A pair bet on a seat that has placed no bet: it will not be dealt.</summary>
    TargetHasNoBet = 4,
}

/// <summary>
/// What a table of one stake allows (owner 2026-11-01, docs/THIET-KE-BLACKJACK.md Q3): to sit, 10 stakes (<c>mM</c>); on one round,
/// 100 stakes of main bet (<c>MB</c>), and 100 stakes on each seat's pair; every bet a whole number of stakes.
/// </summary>
public readonly record struct TableLimits(long Stake)
{
    /// <summary>The twelve stakes of the client's table popup (CreateTablePopup.ts:88): one table each (Q2).</summary>
    public static readonly IReadOnlyList<long> Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];

    public long MinimumMoney => Stake * 10;

    public long MaximumBet => Stake * 100;

    /// <summary>A main bet of <paramref name="amount"/> on top of the player's <paramref name="placed"/>.</summary>
    public BetRefusal? CheckBet(long placed, long amount) =>
        amount <= 0 || amount % Stake != 0 ? BetRefusal.NotAMultiple
        : amount > MaximumBet - placed ? BetRefusal.OverLimit
        : null;

    /// <summary>A pair bet of <paramref name="amount"/> on one seat, on top of what the player already placed on that seat's pair.</summary>
    public BetRefusal? CheckPair(bool hasMainBet, bool targetHasBet, long placedOnTarget, long amount) =>
        amount <= 0 || amount % Stake != 0 ? BetRefusal.NotAMultiple
        : !hasMainBet ? BetRefusal.NoMainBet
        : !targetHasBet ? BetRefusal.TargetHasNoBet
        : amount > MaximumBet - placedOnTarget ? BetRefusal.OverLimit
        : null;
}

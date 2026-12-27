namespace Games.HacHong;

/// <summary>
/// The nine things a player may back, by the client's own <c>eid</c>: the scene's bet buttons carry these numbers
/// (assets/subgames/hachong/HacHong/HacHong.fire, the <c>betId</c> of EntriesBet/RED…HEART — RED keeps the default 0), and the bet
/// history reads them back with the same switch (assets/scripts/T118/HHBetHistoryDetailPanel.ts:130-175). Not to be renumbered.
/// </summary>
public enum BetEntry
{
    /// <summary>Hồng: fewer than two black cards.</summary>
    Red = 0,

    /// <summary>Hắc: two or three black cards.</summary>
    Black = 1,

    /// <summary>Sảnh: three different ranks in a row, A-Q-K among them.</summary>
    Straight = 2,

    /// <summary>Đôi: two cards of the same rank, three too.</summary>
    Pair = 3,

    /// <summary>Thùng: all three of one suit.</summary>
    Flush = 4,

    /// <summary>Bích: at least one spade.</summary>
    Spade = 5,

    /// <summary>Nhép: at least one club.</summary>
    Club = 6,

    /// <summary>Rô: at least one diamond.</summary>
    Diamond = 7,

    /// <summary>Cơ: at least one heart.</summary>
    Heart = 8,
}

/// <summary>The nine entries as a set: their count, their order, and the suit ones.</summary>
public static class Entries
{
    /// <summary>How many entries a round pays out over.</summary>
    public const int Count = 9;

    /// <summary>Every entry, by its number.</summary>
    public static IReadOnlyList<BetEntry> All { get; } =
    [
        BetEntry.Red, BetEntry.Black, BetEntry.Straight, BetEntry.Pair, BetEntry.Flush,
        BetEntry.Spade, BetEntry.Club, BetEntry.Diamond, BetEntry.Heart,
    ];

    public static bool IsEntry(int entry) => entry is >= 0 and < Count;

    /// <summary>The entry a suit's bettors hold: spades 5, clubs 6, diamonds 7, hearts 8.</summary>
    public static BetEntry Of(Suit suit) => Deck.IsSuit((int)suit)
        ? (BetEntry)((int)BetEntry.Spade + (int)suit)
        : throw new ArgumentOutOfRangeException(nameof(suit), suit, "Not a suit.");

    /// <summary>The suit of a suit entry, or null for the other five.</summary>
    public static Suit? SuitOf(BetEntry entry) => entry is >= BetEntry.Spade and <= BetEntry.Heart
        ? (Suit)(entry - BetEntry.Spade)
        : null;
}

using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>The four win rules of a table (<c>GAME_RULES</c> by <c>type</c> 1–4, Config7992.ts:401; docs/HOP-DONG-CHAN.md §12.3).</summary>
public enum WinRule
{
    /// <summary>Ù Tự do: call freely, right or wrong.</summary>
    Free = 1,

    /// <summary>Ù 4-11: a win under 4 points costs 11.</summary>
    FourEleven = 2,

    /// <summary>Ù Suông: the system calls Suông for every win.</summary>
    Plain = 3,

    /// <summary>Ù 4-7: a win under 4 points costs 7.</summary>
    FourSeven = 4,
}

/// <summary>The durations a round waits (docs/THIET-KE-CHAN.md §4.3, owner decision Q7, 2026-11-07), in milliseconds.</summary>
public static class ChanClock
{
    /// <summary>The round's opening (client phase 3, INIT_GAME): the "start match" countdown before the dealer is drawn.</summary>
    public const long Init = 3_000;

    public const long DealerDraw = 10_000;

    /// <summary>The deal's animation: groups drawn, the dealer card turned, the hands fanned (DealState7992.ts).</summary>
    public const long DealAnimation = 5_000;

    /// <summary>To eat or draw, to eat or pass after drawing, to discard.</summary>
    public const long Turn = 10_000;

    public const long Claim = 5_000;

    public const long Win = 12_000;

    public const long Return = 10_000;

    public const long Call = 20_000;

    /// <summary>The client's result phases once play ended (phases 10–13, docs/HOP-DONG-CHAN.md §7.1): checking, the calls shown, the board, the end.</summary>
    public const long Verify = 1_000;

    public const long Show = 4_000;

    public const long Finish = 6_000;

    public const long EndGame = 1_000;

    /// <summary>From the end of play to the table waiting again: no next round starts before.</summary>
    public const long Results = Verify + Show + Finish + EndGame;
}

/// <summary>A group a seat laid on the table, by card: an eaten pair (one hand card, the taken card) or a claimed four (three hand cards).</summary>
public sealed record LaidSet(LaidKind Kind, ImmutableArray<Card> HandCards, Card Taken, int FromSeat)
{
    public IEnumerable<Card> Cards => HandCards.Append(Taken);

    public LaidGroup Group => new(Kind, HandCards[0].Face, Taken.Face);
}

/// <summary>A card a seat could have eaten and did not (it drew instead, or passed its drawn card).</summary>
/// <param name="Face">The card's face.</param>
/// <param name="CouldSamePair">The hand held its face.</param>
/// <param name="CouldRankPair">The hand held another face of its rank.</param>
public readonly record struct Skip(Face Face, bool CouldSamePair, bool CouldRankPair);

/// <summary>A pair a seat ate: its own card and the taken one.</summary>
public readonly record struct EatenPair(Face Hand, Face Taken)
{
    public bool IsSamePair => Hand == Taken;
}

/// <summary>A card a seat discarded (or returned after a claim), and whether its face was a same pair in hand at the time.</summary>
public readonly record struct DiscardedCard(Face Face, bool FromSamePair);

/// <summary>One seat in a round. Index = place in the playing order (the next seat is index + 1, wrapping).</summary>
public sealed record SeatState
{
    public required ImmutableArray<Card> Hand { get; init; }

    public ImmutableArray<LaidSet> Laid { get; init; } = [];

    /// <summary>The seat's own spot (cửa trì): cards it discarded, passed, or had returned into it — newest last.</summary>
    public ImmutableArray<Card> Spot { get; init; } = [];

    /// <summary>The cards the seat drew and passed ("dưới") into its spot: the client tells them from discards by colour (CardManager7992.ts renderDrawCards).</summary>
    public ImmutableArray<Card> Passed { get; init; } = [];

    /// <summary>Bị báo: a fault of the third kind; the seat plays no more (the machine draws and passes for it) and cannot win.</summary>
    public bool Flagged { get; init; }

    /// <summary>Treo tranh: a fault of the first kind; a right call wins nothing.</summary>
    public bool Hanging { get; init; }

    /// <summary>Every fault the seat committed, in order.</summary>
    public ImmutableArray<Fault> Faults { get; init; } = [];

    public ImmutableArray<Skip> Skips { get; init; } = [];

    public ImmutableArray<EatenPair> Eats { get; init; } = [];

    public ImmutableArray<DiscardedCard> Discards { get; init; } = [];

    /// <summary>Claims made in the round.</summary>
    public int Claims { get; init; }

    /// <summary>Let a win go in the round (bỏ ù).</summary>
    public bool SkippedWin { get; init; }

    /// <summary>The faces the seat was dealt four of (Thiên Khai).</summary>
    public ImmutableArray<Face> FoursAtDeal { get; init; } = [];

    /// <summary>The dealt hand held no same pair (Phá Thiên).</summary>
    public bool NoPairAtDeal { get; init; }

    /// <summary>The seat may call Thông (table memory).</summary>
    public bool Streak { get; init; }

    /// <summary>For fault 0106: the faces the hand waited on when it last ate a rank pair; empty when it was not waiting.</summary>
    public ImmutableArray<Face> WaitsWhenAteRankPair { get; init; } = [];

    public LaidPairs LaidPairs => new(Laid.Sum(set => set.Group.SamePairs), Laid.Sum(set => set.Group.RankPairs));

    public int CardCount => Hand.Length + Laid.Sum(set => set.HandCards.Length + 1);

    public int Count(Face face) => Hand.Count(card => card.Face == face);
}

public enum ExposureKind
{
    /// <summary>Discarded by the spot's seat.</summary>
    Discarded = 1,

    /// <summary>Drawn from the stock by the spot's seat.</summary>
    Drawn = 2,

    /// <summary>Returned into the spot after a claim took the card that lay there.</summary>
    Returned = 3,
}

/// <summary>The card in question: just discarded, drawn, or returned into <paramref name="SpotSeat"/>'s spot.</summary>
/// <param name="FirstStockCard">It is the round's first card drawn from the stock (Địa Ù).</param>
public sealed record Exposure(Card Card, ExposureKind Kind, int SpotSeat, bool FirstStockCard);

/// <summary>A seat the round waits for: what it may do and until when (ms, the caller's clock).</summary>
public sealed record Awaited(int Seat, SeatOptions Options, long Deadline);

/// <summary>A win declared in the window of an exposure.</summary>
public sealed record Declaration(int Seat, bool ByClaim);

public enum Stage
{
    /// <summary>Bốc cái: the drawer picks the stock group, then the group whose top card finds the dealer (client phase 4).</summary>
    DealerDraw = 1,

    /// <summary>The deal's animation (client phase 5).</summary>
    Dealt = 2,

    /// <summary>The dealer may declare a heaven win on his twenty cards.</summary>
    Opening = 3,

    /// <summary><see cref="Round.Actor"/> must discard.</summary>
    Discard = 4,

    /// <summary><see cref="Round.Actor"/> eats the card his upper seat left (<see cref="Round.Offered"/>) or draws.</summary>
    Turn = 5,

    /// <summary><see cref="Round.Actor"/> eats the card he drew or passes it.</summary>
    Drawn = 6,

    /// <summary>Seats may win on or claim the exposed card; play waits.</summary>
    Window = 7,

    /// <summary><see cref="Round.Actor"/> claimed and must return a card.</summary>
    Return = 8,

    /// <summary>A win was declared; other seats able to win on the same card still decide (ù đè, client phase 7).</summary>
    OverWin = 9,

    /// <summary>The winner calls his patterns (client phase 9).</summary>
    Calling = 10,

    Ended = 11,
}

public enum DrawReason
{
    /// <summary>The stock is down to its last card and nobody won (EQUAL_OUT_OF_CARD).</summary>
    StockOut = 1,

    /// <summary>Every seat is flagged.</summary>
    AllFlagged = 2,
}

/// <summary>What a round needs to start.</summary>
/// <param name="Deck">The shuffled deck, all 100 cards: groups 1–5 are cards 0–18, 19–37, …, 76–94; the spare five are 95–99.</param>
/// <param name="Drawer">The seat that draws the dealer (bốc cái).</param>
/// <param name="Streak">Per seat: may call Thông (table memory).</param>
public sealed record RoundSetup(int Seats, ImmutableArray<Card> Deck, int Drawer, ImmutableArray<bool> Streak, WinRule Rule)
{
    public const int Groups = 5;

    public const int GroupSize = 19;

    public const int Spares = Card.DeckSize - (Groups * GroupSize);

    /// <summary>Whom the stock feeds or starves (a steered round, docs/THIET-KE-CHAN.md §15.2); none by default.</summary>
    public StockPolicy Policy { get; init; } = StockPolicy.None;
}

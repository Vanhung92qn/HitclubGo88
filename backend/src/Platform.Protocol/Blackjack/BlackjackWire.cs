using Platform.Protocol.House;

namespace Platform.Protocol.Blackjack;

/// <summary>
/// Blackjack (gid 13, client bundle <c>blackjack</c>) on zone "Simms", its tables house rooms (docs/HOP-DONG-BLACKJACK.md,
/// docs/HOP-DONG-PHONG-NHA.md): its tables, their rids, and the numbers of its own frames — the room and lobby numbers it shares
/// with the card tables are <see cref="Tables.TableWire"/>'s. No frame carries a gid: the page at a table reads every frame of its
/// socket as the table's. Client sources under Client/assets/: BMC = blackjack/_restored_scripts/r000/AloneBlackjackMessageCode.ts,
/// BFS = …/AloneBlackjackFullScreenGameView.ts, BPV = …/AloneBlackjackPlayerView.ts, DEF = base/_restored_scripts/r000/Define.ts.
/// </summary>
public static class BlackjackWire
{
    /// <summary><c>GameID.BLACK_JACK</c> (DEF:361).</summary>
    public const short GameId = 13;

    /// <summary>Seats of every table (<c>Mu</c>): the popup offers 3 or 5; every table has 5 (owner 2026-11-01, Q2).</summary>
    public const int Seats = 5;

    // BlackjackCode (BMC:15-29).
    public const long PreparingToDeal = 1000;
    public const long Bet = 1001;
    public const long BetPair = 1002;
    public const long DealCards = 1003;
    public const long ChangeTurn = 1004;
    public const long TakeEvenMoney = 1005;
    public const long Insurance = 1006;
    public const long Surrender = 1007;
    public const long Hit = 1008;
    public const long Stand = 1009;
    public const long Split = 1010;
    public const long DoubleDown = 1011;
    public const long FinishGame = 1012;

    /// <summary><c>MESSAGE_INGAME</c> (DEF:1162): with <c>t</c> 3 the client shows the words and leaves when it can (BMM:67-70).</summary>
    public const long MessageInGame = 7;

    /// <summary>
    /// The uid of the dealer's entry: no player's — no player has id 0 — so the client's <c>getPlayerByUID</c> finds nobody and reads the
    /// entry as the dealer's (BFS:1007-1015).
    /// </summary>
    public const string DealerUid = "0";

    /// <summary>The rid of table <paramref name="table"/> (docs/HOP-DONG-PHONG-NHA.md §2): 2,100,130,000 + its index.</summary>
    public static long RoomOf(int table) => HouseRoomId.Of(GameId, table);
}

/// <summary><c>gS</c> of a 202 (<c>BlackJack_GameState</c>, BFS:37-42).</summary>
public enum BlackjackPhase
{
    Waiting = 1,
    Preparing = 3,
    Betting = 4,
    Checking = 5,
    Playing = 6,
    Finished = 7,
}

/// <summary><c>pS</c> of a seat (<c>BlackJack_PlayerState</c>, BPV:22-32).</summary>
public enum BlackjackPlayerState
{
    None = 0,
    InTurn = 1,
    Hit = 2,
    Stand = 3,
    DoubleDown = 4,
    Split = 5,
    TakeEvenMoney = 6,
    Insurance = 7,
    Surrender = 8,
}

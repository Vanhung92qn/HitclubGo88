using System.Globalization;

namespace Platform.Protocol.Poker.Aof;

/// <summary>
/// The names Poker AOF's client (bundle <c>cc30-poker-aof-7985</c>) reads and sends, copied character for character
/// (docs/HOP-DONG-POKER-AOF.md). GD = cc30-poker-aof-7985/_restored_scripts/r000/GameDefine7985.ts, GS = …/GameState7985.ts.
/// </summary>
public static class PokerAofWire
{
    /// <summary>The client's service id (Config7985.ts:48-51, 457-459): every request names it, every message carries it.</summary>
    public const string ServiceId = "7985";

    // The lobby and the table (GS:108-122 over BTKeyMapping.ts; docs/HOP-DONG-POKER-AOF.md §3-5).
    public const string JoinGameResult = "jg";
    public const string JoinTableByGroup = "client-join-table-request";
    public const string JoinTableWithId = "client-join-table-with-id-request";
    public const string QuickJoin = "client-quick-join-table-request";
    public const string JoinTableResult = "jt";
    public const string QuickJoinResult = "qjt";
    public const string LeaveTableResult = "lt";
    public const string MultiState = "msp";
    public const string TableUpdate = "tsu";
    public const string RoomUpdate = "lu";

    // A seat's commands and their answers (GD:138-163).
    public const string SitDown = "player-sitdown";
    public const string SitDownResult = "psd";
    public const string StandUp = "player-standup";
    public const string StandUpResult = "psu";
    public const string SitOut = "player-sitout";
    public const string SitOutResult = "pso";
    public const string ReturnSeat = "player-return-seat";
    public const string ReturnSeatResult = "prs";
    public const string AllIn = "player-allin";
    public const string AllInResult = "pai";
    public const string Fold = "player-fold";
    public const string FoldResult = "pf";
    public const string CashOut = "player-cash-out";
    public const string CashOutResult = "co";
    public const string RegisterAutoCashOut = "register-auto-cash-out";
    public const string RegisterAutoCashOutResult = "rco";
    public const string UnregisterAutoCashOut = "unregister-auto-cash-out";
    public const string UnregisterAutoCashOutResult = "uco";
    public const string PlayerInfo = "get-player-info";
    public const string PlayerInfoResult = "pi";

    /// <summary>A new turn: the client re-arms its watch on it (GS:401-404).</summary>
    public const string Turn = "ptu";

    // The phases: each is told as an event named after it, on the private channel (GD:119-137; GS:214-217).
    public const int Waiting = 0;
    public const int Init = 1;
    public const int Dealing = 3;
    public const int PreFlop = 4;
    public const int ShowDown = 5;
    public const int ShowResult = 6;
    public const int Finish = 7;
    public const int Confirm = 8;

    /// <summary>The event that tells phase <paramref name="phase"/> (GD:129-137).</summary>
    public static string PhaseEvent(int phase) => phase switch
    {
        Waiting => "wse",
        Init => "ise",
        Dealing => "dpse",
        PreFlop => "pse",
        ShowDown => "sse",
        ShowResult => "sre",
        Finish => "fsr",
        Confirm => "cse",
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "No such phase."),
    };

    // A seat's status (GD:109-118).
    public const int StatusWaiting = 0;
    public const int StatusPlaying = 1;
    public const int StatusAllIn = 2;
    public const int StatusFold = 3;

    // Available commands, by their number in "ac" (GD:97-108).
    public const int LeaveTable = 0;
    public const int OrderAllIn = 1;
    public const int OrderFold = 2;
    public const int AllInNow = 5;
    public const int FoldNow = 6;
    public const int StandUpNow = 7;
    public const int SitDownNow = 8;
    public const int ReturnSeatNow = 10;
    public const int AutoCashOutNow = 11;
    public const int CashOutNow = 12;

    // The marks under a seat (Config7985.ts:238-242).
    public const int SlotSmallBlind = 1;
    public const int SlotBigBlind = 2;
    public const int SlotDealer = 8;

    // Card strengths (GD:163-175).
    public const int StrengthNormal = 0;
    public const int StrengthHighCard = 2;
    public const int StrengthPair = 3;

    /// <summary>The chances shown: −1 hidden, 0 normal, 1 high (Config7985.ts:348-352).</summary>
    public const int RateNormal = 0;
    public const int RateHigh = 1;

    /// <summary>"-2" in a finish's highlighted cards is left out by the client (GameWriter7985.ts:1449).</summary>
    public const string NoHighlight = "-2";

    /// <summary>A card face down (Card7985.ts:46).</summary>
    public const string Back = "-1";

    /// <summary>
    /// What the client does with an error (Config7985.ts:79-101; Director7985.ts:137-189; GS:360-365).
    /// </summary>
    public static class Errors
    {
        public const string NotEnoughToJoin = "0001";
        public const string CannotLeaveWhilePlaying = "0017";
        public const string KickedForWaiting = "0019";
        public const string ShortForTopUp = "0045";
        public const string WrongTurn = "0047";
        public const string NotEnoughToCashOut = "3001";
        public const string NotTheTimeToCashOut = "3002";
        public const string TableDisabled = "0097";
        public const string Unexpected = "W2000";
        public const string ServerMaintain = "0099";
    }

    /// <summary>The <c>tbId</c> of a table: the service id and the table's id on six digits (as Xì Hoàng Gia's "3966…").</summary>
    public static string TableId(long id) => ServiceId + id.ToString("D6", CultureInfo.InvariantCulture);

    public static bool TryParseTableId(string? text, out long id)
    {
        id = 0;
        return text is { Length: > 4 } && text.StartsWith(ServiceId, StringComparison.Ordinal)
               && long.TryParse(text.AsSpan(ServiceId.Length), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    /// <summary>A table's channel (BTBonusGameState.ts:291-295): "presence-" and its tbId.</summary>
    public static string TableChannel(string tableId) => "presence-" + tableId;

    /// <summary>The lobby's channel (BTGameState.ts:665-666).</summary>
    public const string LobbyChannel = "presence-" + ServiceId + "-lobby";

    /// <summary>A group of the lobby (<c>tg</c>): its size and its level, "21" … "48" — no ':' nor ','.</summary>
    public static string GroupId(int capacity, int level) => capacity.ToString(CultureInfo.InvariantCulture) + level.ToString(CultureInfo.InvariantCulture);

    public static bool TryParseGroupId(string? text, out short capacity, out short level)
    {
        capacity = 0;
        level = 0;
        if (text is not { Length: >= 2 } || !short.TryParse(text.AsSpan(0, 1), NumberStyles.None, CultureInfo.InvariantCulture, out capacity)
            || !short.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out level))
        {
            return false;
        }

        return capacity is 2 or 4 && level > 0;
    }

    /// <summary>
    /// A card on the wire, from the Poker family's code (<c>(face − 1) × 4 + suit</c>, suits ♠ 0 · ♣ 1 · ♦ 2 · ♥ 3): the client's index is
    /// <c>suit × 13 + (face − 1)</c> with suits ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3 (its 53 images, docs/HOP-DONG-POKER-AOF.md §2).
    /// </summary>
    public static int WireCard(int familyCode)
    {
        if (familyCode is < 0 or > 51)
        {
            throw new ArgumentOutOfRangeException(nameof(familyCode), familyCode, "A card is 0 to 51.");
        }

        var face = (familyCode / 4) + 1;
        var clientSuit = 3 - (familyCode % 4);
        return (clientSuit * 13) + (face - 1);
    }

    /// <summary>The family's code of a card the client names (<see cref="WireCard"/> backwards).</summary>
    public static int FamilyCard(int wireCard)
    {
        if (wireCard is < 0 or > 51)
        {
            throw new ArgumentOutOfRangeException(nameof(wireCard), wireCard, "A card is 0 to 51.");
        }

        var face = (wireCard % 13) + 1;
        var familySuit = 3 - (wireCard / 13);
        return ((face - 1) * 4) + familySuit;
    }

    /// <summary>
    /// The client's strength (GD:163-175) of a Poker family's hand category (<c>HandCategory</c>: HighCard 0 … StraightFlush 8,
    /// RoyalFlush 9): 2 … 11.
    /// </summary>
    public static int Strength(int handCategory) => handCategory is >= 0 and <= 9
        ? handCategory + StrengthHighCard
        : throw new ArgumentOutOfRangeException(nameof(handCategory), handCategory, "A hand category is 0 to 9.");
}

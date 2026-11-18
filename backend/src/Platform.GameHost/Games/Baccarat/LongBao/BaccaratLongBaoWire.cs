namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>
/// Baccarat Long Bảo's words on the C5 game socket, each exactly as the page reads or sends it (docs/HOP-DONG-BACCARAT-LONG-BAO.md; paths
/// from <c>Client/assets/c5_baccaratlongbao/_restored_scripts/</c>).
/// </summary>
internal static class BaccaratLongBaoWire
{
    /// <summary>The page's <c>gameId</c> on its socket's URL and in its 216 (r001/C5BCRLLB_Define.ts:98, 180-182).</summary>
    public const string GameId = "bacca_77779";

    /// <summary>The table (r001/C5BCRLLB_Define.ts:102).</summary>
    public const string TableId = "77779";

    /// <summary>
    /// The chat room the page opens once 100 names it (<c>chatRoomId</c> overrides <c>ROOM_ID</c>, r000/C5_BaccaratLiveLongBaoController.ts:505;
    /// its own default "baccarat_77779", r001/C5BCRLLB_Define.ts:110).
    /// </summary>
    public const string ChatRoomId = "baccarat_77779";

    /// <summary>
    /// A round's id is the table and a number, <c>"77779-&lt;n&gt;"</c>: the page splits it on <c>-</c> and compares the second parts in
    /// <c>showResults</c> (r000/C5_BaccaratLiveLongBaoController.ts:565-567) — ours carry the Dealer's round number.
    /// </summary>
    public const string RoundIdPrefix = TableId + "-";

    // The page's commands (r001/C5BCRLLB_Define.ts:22-25; r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:52-90).
    public const int Bet = 200;
    public const int Tip = 201;
    public const int BetHistory = 211;
    public const int TopTip = 216;

    // The frames it reads (r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts:16-50: 102, 105, 107–110, 112, 113, 115, 117 are not read).
    public const int Initial = 100;
    public const int RoundUpdate = 101;
    public const int BetAccepted = 103;
    public const int Finish = 104;
    public const int BetHistoryFrame = 106;
    public const int TipRanking = 114;
    public const int Refused = 406;

    // The round's states as the upstream of table 77779 writes them (the live capture of 2026-11-17: betting, locked, waiting, result).
    // The page has a branch for the first two (r000/C5_BaccaratLiveLongBaoController.ts:554-562) and none for "result": the result is
    // shown by the 104 alone, as for the upstream.
    public const string Betting = "betting";
    public const string Locked = "locked";
    public const string Result = "result";

    /// <summary>
    /// The page's own state for a result (r000/C5_BaccaratLiveLongBaoController.ts:563-575): sent once, alone, after a round that ended with
    /// no 104 (refunded with no result, or a result the rules cannot read), so the next <c>betting</c> clears the table as after a 104
    /// (docs/THIET-KE-BACCARAT-LONG-BAO.md §4.1).
    /// </summary>
    public const string ShowResults = "showResults";

    /// <summary>The most lines of one bet: one a gate, nine at most (its rebet and its x2, r000/C5_BaccaratLiveLongBaoController.ts:762-776).</summary>
    public const int MostLines = 9;

    // A bet history line's status: anything but "LOSE" reads as a win (r000/C5_BaccaratLiveLongBaoController.ts:729).
    public const string Win = "WIN";
    public const string Lose = "LOSE";
}

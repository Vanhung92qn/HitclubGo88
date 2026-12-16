namespace Platform.Protocol.MauBinh;

/// <summary>
/// Mậu Binh's own numbers, as the client spells them (docs/HOP-DONG-MAU-BINH.md). The game's commands are
/// AloneBinhMessageCode.ts:16-22 (<c>BinhCode</c>); everything else at its table is the shared table vocabulary
/// (<see cref="Tables.TableWire"/>) and the start of the BaseBettingGame family the table frame owns (204, 5, 698). They
/// travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id: 600-607 mean this only at a table
/// whose game is Mậu Binh (CLAUDE.md §8).
/// </summary>
public static class MauBinhWire
{
    /// <summary>The client's <c>gid</c> (Define.ts GameID.BINH; AloneConfig.ts:23).</summary>
    public const int GameId = 4;

    // Server to client.
    public const long Deal = 600;
    public const long Finish = 602;

    /// <summary>The countdown before a deal (<c>START_BETTING</c>): the number the table frame sends for this game.</summary>
    public const long Countdown = 607;

    /// <summary>
    /// <c>UPDATE_ARRANGE_CARDS_STATE</c>: up, "Xếp Xong" with the rows (AloneBinhFullScreenGameView.ts:3676-3694); down, the
    /// table told who is done or arranging again (AloneBinhMessageManager.ts:136).
    /// </summary>
    public const long Arranged = 603;

    // Client to server.
    /// <summary><c>REARRANGE_CARDS</c>: "Xếp Lại", no field (AloneBinhFullScreenGameView.ts:3716-3719).</summary>
    public const long Rearrange = 604;

    /// <summary><c>INFORM_ROYALTIES</c>: "Báo Binh" with the rows (AloneBinhFullScreenGameView.ts:3727-3748).</summary>
    public const long Declare = 605;

    /// <summary><c>UPDATE_CURRENT_CARDS_STATE</c>: the rows after each card moved (AloneBinhFullScreenGameView.ts:2068-2084).</summary>
    public const long Update = 606;

    /// <summary>The <c>c</c> of the <c>cmd 1</c> the client reads as "Báo Binh không thành công!" (AloneBinhMessageManager.ts:144).</summary>
    public const long DeclareRefusedCode = 600;

    /// <summary>
    /// <c>mgs</c> of a refused declaration on the generation-B wire: that page has no words of its own for it and shows a <c>cmd 1</c>
    /// by its <c>mgs</c> alone (MainGameViewModel.ts:165-176 of Go88). Sunwin's page's own words (AloneBinhMessageManager.ts:146),
    /// copied (docs/cong/go88/HOP-DONG-MAU-BINH.md §7.2, L-M1).
    /// </summary>
    public const string DeclareRefusedWords = "Báo Binh không thành công!";

    /// <summary><c>gS</c> of a waiting table, a countdown running or not [this server's own value, HOP-DONG §2.1].</summary>
    public const long TableWaiting = 1;

    /// <summary>
    /// <c>gS</c> of a table whose round is arranged: the client reads 4 and 5 as "a round is on" (AloneBinhMessageManager.ts:66),
    /// and Tiến Lên's 3 as "waiting" — a resume told 3 leaves the client waiting (probe B3, mutation gs3-while-arranging).
    /// </summary>
    public const long TableArranging = 4;

    /// <summary>
    /// <c>gS</c> of a table showing a round's result [this server's own value, HOP-DONG §2.1]: a page told 5 with <c>fi</c>
    /// replays that result from where <c>rmT</c> says (AloneBinhMessageManager.ts:66, 102).
    /// </summary>
    public const long TableShowing = 5;

    public const int HandSize = 13;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>.</summary>
    public const int DeckSize = 52;

    /// <summary>The arranging clock the client draws: a literal 60 s, taken from no frame (AloneBinhFullScreenGameView.ts:690).</summary>
    public const long ArrangeMilliseconds = 60_000;

    /// <summary>A result row's <c>rr</c> for "Binh Lủng" (AloneBinhFullScreenGameView.ts:928, 1131).</summary>
    public const int FouledCode = 1;

    /// <summary>
    /// The <c>rr</c> / <c>r</c> of a Mậu Binh the client prints (AloneBinhFullScreenGameView.ts:1137, 1267): 2 three
    /// straights, 3 three flushes, 4 six pairs, 5 five pairs and a triple, 8 one colour (9 prints the same), 10 a dragon,
    /// 11 a dragon of one suit.
    /// </summary>
    public static IReadOnlySet<int> NaturalCodes { get; } = new HashSet<int> { 2, 3, 4, 5, 8, 9, 10, 11 };
}

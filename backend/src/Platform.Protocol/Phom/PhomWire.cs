namespace Platform.Protocol.Phom;

/// <summary>
/// Phỏm's own numbers, as the client spells them (docs/HOP-DONG-PHOM.md). Its commands are 850-858
/// (AlonePhomMessageCode.ts:16-24); everything else at its table is the shared table vocabulary
/// (<see cref="Tables.TableWire"/>). They travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id:
/// 850-858 mean this only at a table whose game is Phỏm (CLAUDE.md §8).
/// </summary>
public static class PhomWire
{
    /// <summary>The client's <c>gid</c> (AloneConfig.ts:27).</summary>
    public const int GameId = 8;

    // Server to client — and, for 852, 853, 854 and 856, the client's own request of the same thing.
    public const long Deal = 850;

    /// <summary>CHANGE_TURN: a card thrown, and the seat that acts now.</summary>
    public const long Turn = 851;

    /// <summary>DRAW_CARD: asked with no body; told with the card to the drawer alone.</summary>
    public const long Draw = 852;

    /// <summary>TAKE_CARD ("ăn"): asked with no body.</summary>
    public const long Eat = 853;

    /// <summary>HA_PHOM ("hạ"): asked with <c>{cs: [codes]}</c>, a flat list the server splits into melds.</summary>
    public const long Lay = 854;

    public const long Finish = 855;

    /// <summary>GUI_BAI ("gửi"): asked with <c>{cs: [codes]}</c>, the server picks each card's meld.</summary>
    public const long Send = 856;

    // Client to server only.

    /// <summary>DANH_BAI: <c>{cs: code}</c> — ONE number, not a list (AlonePhomFullScreenGameView.ts:2501-2506).</summary>
    public const long Discard = 857;

    /// <summary>BAO_U ("báo ù"): no body.</summary>
    public const long Declare = 858;

    /// <summary>A dealt hand; the seat that plays first is dealt one card more (AlonePhomFullScreenGameView.ts:859-863).</summary>
    public const int HandSize = 9;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51.</summary>
    public const int DeckSize = 52;

    /// <summary>
    /// The turn bar the client draws: a literal 20 s for every turn, taken from no frame (AlonePhomFullScreenGameView.ts
    /// :466); on a resume it shows <c>min(rmT / 1000, 20)</c> (:981-984).
    /// </summary>
    public const long TurnBarMilliseconds = 20_000;
}

/// <summary>
/// <c>pS</c> of a seat (docs/HOP-DONG-PHOM.md §6). The client borrows Poker's enum (AlonePokerMessageCode.ts:30-37), whose
/// names are not Phỏm's: what each value does is read from AlonePhomFullScreenGameView.ts:1167-1214 and
/// AlonePhomMessageManager.ts:149-179; 0 and 4 change nothing on screen and are this server's own definition.
/// </summary>
public enum PhomSeatStatus
{
    /// <summary>Seated but not dealt in.</summary>
    NotDealt = 0,

    /// <summary>To act and has not drawn or eaten yet — the first seat's opening turn with ten cards too.</summary>
    ToTake = 1,

    /// <summary>To act, has eaten this turn.</summary>
    Ate = 2,

    /// <summary>To act, has drawn this turn.</summary>
    Drew = 3,

    /// <summary>Dealt in and not to act.</summary>
    Waiting = 4,

    /// <summary>To act, has laid this turn.</summary>
    Laid = 5,

    /// <summary>In 855's <c>fP</c> only: the seat declared a winning hand.</summary>
    Declared = 6,

    /// <summary>To act, has sent this turn.</summary>
    Sent = 7,
}

/// <summary>
/// <c>c</c> of cmd 1 at a Phỏm table: the six codes the client has words of its own for (AlonePhomMessageManager.ts:198-201).
/// Any other refusal is sent with words only.
/// </summary>
public enum PhomRefusalCode
{
    /// <summary>"Ăn bài không hợp lệ!"</summary>
    Eat = 400,

    /// <summary>"Ù không hợp lệ!"</summary>
    Declare = 401,

    /// <summary>"Hạ phỏm không hợp lệ!"</summary>
    Lay = 402,

    /// <summary>"Gửi bài không hợp lệ!"</summary>
    Send = 403,

    /// <summary>"Đánh bài không hợp lệ!"</summary>
    Discard = 405,

    /// <summary>"Phải hạ trước khi đánh bài!"</summary>
    LayFirst = 406,
}

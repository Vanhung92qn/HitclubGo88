namespace Platform.Protocol.CaoRua;

/// <summary>
/// Cào Rùa's own numbers, as the generation-B client spells them (docs/cong/go88/HOP-DONG-CAO-RUA.md). Its live commands are 1500,
/// 1502, 1503 and 1504 (BaCayMessage.ts:2-10); 603-606 are copied from Mậu Binh and never travel (contract §10). Everything else at its
/// table is the shared table vocabulary (<see cref="Tables.TableWire"/>). They travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>,
/// which carry no game id: 1500-1504 mean this only at a table whose game is Cào Rùa (CLAUDE.md §8).
/// </summary>
public static class CaoRuaWire
{
    /// <summary>The client's <c>gid</c>: <c>GAME.BACAY</c> (MessageCardGameHandler.ts:81).</summary>
    public const int GameId = 15;

    /// <summary>The canonical game id (docs/cong/README.md §5).</summary>
    public const int CanonicalGameId = 604;

    // Server to client.

    /// <summary>DEAL_CARDS: ONE seat's three cards, everybody dealt in, and how long the seats reveal their cards.</summary>
    public const long Deal = 1500;

    /// <summary>FINISH_GAME: the round's result, told after its settlement.</summary>
    public const long Finish = 1502;

    /// <summary>START_BETTING: the table's countdown to a deal, <c>{cmd, T}</c> — the table frame sends it (<see cref="Tables.TableFrames.Countdown"/>).</summary>
    public const long Countdown = 1503;

    /// <summary>
    /// ARRANGED, both ways: up, the cards a seat turned (<c>{cmd, uid, cs}</c>, CardGameCommonRequest.ts:83-102); down, to the whole
    /// table, the cards it turned that nobody had seen yet.
    /// </summary>
    public const long Revealed = 1504;

    /// <summary>A dealt hand.</summary>
    public const int HandSize = 3;

    /// <summary>Cards are codes 0 to 51: <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51 (GameCardSprite.ts:126-142).</summary>
    public const int DeckSize = 52;

    /// <summary>The seats of a table: <c>maxPlayer1 = 9</c> (TaoBanViewController.ts:102-107), <c>Mu</c> 9 of a row the client adds (TableListRoomChongQuayNew.ts:335-337).</summary>
    public const int MaximumPlayers = 9;

    /// <summary>A round deals two seats at the least.</summary>
    public const int MinimumPlayers = 2;

    /// <summary>
    /// <c>T</c> of 1503: the countdown to a deal. The client's bar divides by a literal 7 (GameController.ts:909-920), so a longer one
    /// stands full before it falls (contract §5).
    /// </summary>
    public const long CountdownMilliseconds = 7_000;

    /// <summary>
    /// <c>T</c> of 1500: how long the seats reveal their cards before the round is compared [contract §6, Q6]. The page draws no clock;
    /// "Lật tất cả" shows at 3 s and shakes at <c>T − 1.5 s</c> (BaCayController.ts:190-199), so it must be above 4.5 s.
    /// </summary>
    public const long RevealMilliseconds = 15_000;

    /// <summary><c>tp</c> of a row whose three cards are all J, Q or K, "Ba Tây": the client's own score of such a hand (BaCayController.ts:1074-1094).</summary>
    public const int ThreeFacesPoints = 999;

    /// <summary>The highest <c>tp</c> of any other hand: points are the sum of three cards modulo 10.</summary>
    public const int MostPoints = 9;

    /// <summary><c>gS</c> of a waiting table, a countdown running or not: anything but 4 or 5 is WAITING (BaCayController.ts:285-287).</summary>
    public const long TableWaiting = 1;

    /// <summary><c>gS</c> of a table whose seats turn their cards: 4 is VIEWING (BaCayController.ts:285-287).</summary>
    public const long TableRevealing = 4;

    /// <summary><c>gS</c> of a table showing a round's result: 5 is VIEWING, and with <c>fi</c> the page plays that result (BaCayController.ts:309-315).</summary>
    public const long TableShowing = 5;

    /// <summary><c>pS</c> of a row not dealt into the round on or shown.</summary>
    public const long SeatNotDealt = 0;

    /// <summary><c>pS</c> of a row dealt into the round on: 2 or 3 draws three backs (BaCayController.ts:1246-1267).</summary>
    public const long SeatRevealing = 2;

    /// <summary><c>pS</c> of a row dealt into the round whose result shows.</summary>
    public const long SeatShowing = 3;
}

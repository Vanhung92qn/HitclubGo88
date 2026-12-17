namespace Platform.Protocol.Catte;

/// <summary>
/// Catte's own numbers, as the generation-B client spells them (docs/cong/go88/HOP-DONG-CATTE.md). Its commands are 1800-1804
/// (CatteMessage.ts:2-6); everything else at its table is the shared table vocabulary (<see cref="Tables.TableWire"/>). They
/// travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id: 1800-1804 mean this only at a table whose
/// game is Catte (CLAUDE.md §8).
/// </summary>
public static class CatteWire
{
    /// <summary>The client's <c>gid</c>: <c>GAME.CATTE</c> (MessageCardGameHandler.ts:82).</summary>
    public const int GameId = 18;

    /// <summary>The canonical game id (docs/cong/README.md §5).</summary>
    public const int CanonicalGameId = 5003;

    // Server to client.

    /// <summary>DEAL_CARD: ONE seat's six cards and everybody dealt in.</summary>
    public const long Deal = 1800;

    /// <summary>END_GAME: the round's result, told after its settlement.</summary>
    public const long Finish = 1801;

    /// <summary>CHANGE_TURN: the first turn, or a card played and the seat to play next.</summary>
    public const long Turn = 1802;

    // Client to server, each <c>{cs: [code]}</c> (CatteRequest.ts:36-49).

    /// <summary>DISCARD: a card face up — a lead, a beat, round 5's "trưng" and "cúp".</summary>
    public const long PlayUp = 1803;

    /// <summary>IGNORE_TURN: a card face down, "thiệp".</summary>
    public const long PlayDown = 1804;

    /// <summary>A dealt hand.</summary>
    public const int HandSize = 6;

    /// <summary>Cards are codes 0 to 51: <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51 (GameCardSprite.ts:126-142).</summary>
    public const int DeckSize = 52;

    /// <summary><c>fP.c</c> of a card face down, and <c>dCs</c> of a card the page shows face down: its back (GameCardSprite.ts:114-121).</summary>
    public const int FaceDown = -1;

    /// <summary>The rounds a seat plays a card in: 1 to 4, and round 5, "trưng". Round 6 is the machine's: no frame names it.</summary>
    public const int PlayedRounds = 5;

    /// <summary>The turn bar the client draws: <c>timeForTurn</c>, 20 s (CatteController.ts:58).</summary>
    public const long TurnBarMilliseconds = 20_000;

    /// <summary><c>rmT</c> of a resume is the turn's time left on the server's clock less this: the client starts its bar late.</summary>
    public const long ResumeMarginMilliseconds = 3_000;

    /// <summary><c>tfegTb</c>: how long the client shows the result of a round played to round 6 (CatteController.ts:574).</summary>
    public const long ShowdownResultMilliseconds = 9_000;
}

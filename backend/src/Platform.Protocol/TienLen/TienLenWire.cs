namespace Platform.Protocol.TienLen;

/// <summary>
/// Tiến Lên Miền Nam's own numbers, as the client spells them (docs/HOP-DONG-TIEN-LEN.md). The game has five commands
/// (Define.ts:1284-1290, <c>DemLa_Message</c>); everything else at its table is the shared table vocabulary
/// (<see cref="Tables.TableWire"/>). They travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game
/// id: 250-254 mean this only at a table whose game is Tiến Lên (CLAUDE.md §8).
/// </summary>
public static class TienLenWire
{
    /// <summary>The client's <c>gid</c> (Define.ts:352).</summary>
    public const int GameId = 1;

    // Server to client.
    public const long Deal = 250;
    public const long Move = 251;
    public const long Finish = 252;

    // Client to server (GamePlayManager.ts:345-360): 253 {cs: [codes]} plays, 254 passes.
    public const long Play = 253;
    public const long Pass = 254;

    /// <summary>
    /// A hand at the deal. The client starts the first turn when its 13th card has landed (TienLenFullScreenGameView.ts
    /// :1205-1207): a 250 with fewer never starts.
    /// </summary>
    public const int HandSize = 13;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51.</summary>
    public const int DeckSize = 52;

    /// <summary>
    /// The turn bar the client draws: a literal 20 s for every seat, taken from no frame (TienLenFullScreenGameView.ts
    /// :1256, 1266); on a resume it shows <c>min(rmT / 1000, 20)</c> (:876-877).
    /// </summary>
    public const long TurnBarMilliseconds = 20_000;
}

/// <summary>
/// <c>pS</c> of a seat in a resume snapshot (202 with <c>re: 1</c>). The client reads two values
/// (TienLenFullScreenGameView.ts:843-845, 877-880): 3 is the seat to act (it gets the turn bar), 2 a seat that passed in
/// the trick still on the table (counted as a pass); 0 and 1 change nothing on screen and are this server's own definition.
/// </summary>
public enum TienLenSeatStatus
{
    /// <summary>Seated but not dealt in: it watches this game.</summary>
    NotDealt = 0,

    /// <summary>Dealt in, neither to act nor out of the trick.</summary>
    InRound = 1,

    /// <summary>Passed in the current trick.</summary>
    Passed = 2,

    /// <summary>The seat to act.</summary>
    ToAct = 3,
}

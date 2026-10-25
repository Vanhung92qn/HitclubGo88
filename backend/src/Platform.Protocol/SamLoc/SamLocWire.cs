namespace Platform.Protocol.SamLoc;

/// <summary>
/// Sâm Lốc's own numbers, as the client spells them (docs/HOP-DONG-SAM-LOC.md). The game has seven commands (Define.ts
/// :1291-1299, <c>Sam_Message</c>); everything else at its table is the shared table vocabulary
/// (<see cref="Tables.TableWire"/>). They travel as room frames <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game
/// id: 700-706 mean this only at a table whose game is Sâm (CLAUDE.md §8).
/// </summary>
public static class SamLocWire
{
    /// <summary>The client's <c>gid</c> (Define.ts:355).</summary>
    public const int GameId = 2;

    // Server to client.
    public const long Deal = 700;
    public const long Finish = 701;
    public const long Declined = 702;
    public const long Turn = 703;

    // Client to server (GamePlayManager.ts:362-386): 704 {ib} declares Sâm or not, 705 {cs: [codes]} plays, 706 passes.
    public const long Declare = 704;
    public const long Play = 705;
    public const long Pass = 706;

    /// <summary>
    /// A hand at the deal. The client starts the asking when its tenth card has landed (SamFullScreenGameView.ts:1310): a
    /// 700 with fewer never does.
    /// </summary>
    public const int HandSize = 10;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51.</summary>
    public const int DeckSize = 52;

    /// <summary>A table of Sâm seats two to five players (TableListView.ts:285-290).</summary>
    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 5;

    /// <summary>
    /// The turn bar the client draws: a literal 20 s for every seat, taken from no frame (SamFullScreenGameView.ts:1379,
    /// 1389); on a resume it shows <c>min(rmT / 1000, 20)</c> (:975).
    /// </summary>
    public const long TurnBarMilliseconds = 20_000;

    /// <summary>
    /// <c>tfbs</c>: the length of the bar of the asking ("Báo Sâm?"), told in every snapshot of a Sâm table
    /// (SamFullScreenGameView.ts:691-693). The client runs it in <c>round(tfbs / 1000)</c> steps of 0.8 s (:1347-1354).
    /// </summary>
    public const long DeclareBarMilliseconds = 10_000;
}

/// <summary>
/// <c>pS</c> of a seat in a resume snapshot of a Sâm table (202 with <c>re: 1</c>). The client reads two values
/// (SamFullScreenGameView.ts:942-980): 3 is the seat to act (it gets the turn bar), 2 a seat that passed in the trick on
/// the table (counted as a pass); 0 and 1 change nothing on screen and are this server's own definition.
/// </summary>
public enum SamLocSeatStatus
{
    /// <summary>Seated but not dealt in: it watches this game.</summary>
    NotDealt = 0,

    /// <summary>Dealt in, neither to act nor out of the trick — every seat of the round while the seats are asked.</summary>
    InRound = 1,

    /// <summary>Passed in the current trick.</summary>
    Passed = 2,

    /// <summary>The seat to act.</summary>
    ToAct = 3,
}

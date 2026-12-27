namespace Games.Baccarat;

/// <summary>
/// The versions of Baccarat that are BANKED BY THE HOUSE under their canonical game id, and the ONE place a game id picks the
/// table its rounds pay by — as <c>SicboVariants</c> is for Sicbo. The round store, the history store, the host and the admin
/// all ask here, so a round is never taken under one version's rates and settled under another's.
/// <para>
/// The family's live versions (<c>Games.Baccarat/Live</c>, <c>Games.Baccarat/LongBao</c>) are NOT here and never ask: their
/// money is the live layer's (docs/THIET-KE-LIVE.md), they settle through <c>game.live_bet_*</c> and they call neither
/// <see cref="RoundRules"/> nor <see cref="Paytable"/>.
/// </para>
/// </summary>
public static class BaccaratVariants
{
    /// <summary>
    /// Baccarat Kim Tài (Sunwin, client gid 3971): the first version, and the one the family's values were read from. No
    /// portal of this line serves it (its switch is closed); it is kept because the family's shape is its.
    /// </summary>
    public const short KimTaiGameId = 420;

    /// <summary>
    /// Baccarat Classic, the gen-B clients' <c>ktek_rng_3997</c> (Hitclub, Go88): canonical id 2000 + 420
    /// (docs/cong/README.md §5, docs/cong/go88/HOP-DONG-BACCARAT-3997.md §1).
    /// </summary>
    public const short ClassicGameId = 2420;

    /// <summary>
    /// What a round of <paramref name="gameId"/> pays. A game id this family does not bank is refused loudly: paying a round
    /// by a table that is not its own would be money quietly wrong (CLAUDE.md rule 20 — never a default on the money path).
    /// </summary>
    public static Paytable PaytableOf(short gameId) => gameId switch
    {
        KimTaiGameId => Paytable.KimTai,
        ClassicGameId => Paytable.Classic,
        _ => throw new ArgumentOutOfRangeException(
            nameof(gameId), gameId, "No house-banked version of Baccarat has this game id."),
    };

    /// <summary>
    /// How many decks a round of <paramref name="gameId"/> is dealt from. 🔴 It is part of the version's odds, not a detail:
    /// the same rates return 119.5 % on a pair out of eight decks and 94.1 % out of one, so the deck count and the paytable
    /// are chosen together and read from the same place (lead 2026-12-27, docs/THIET-KE-BACCARAT.md §4.1).
    /// </summary>
    public static int DecksOf(short gameId) => gameId switch
    {
        KimTaiGameId => 8,
        ClassicGameId => 1,
        _ => throw new ArgumentOutOfRangeException(
            nameof(gameId), gameId, "No house-banked version of Baccarat has this game id."),
    };

    /// <summary>Whether <paramref name="gameId"/> names a version this family banks.</summary>
    public static bool Has(short gameId) => gameId is KimTaiGameId or ClassicGameId;
}

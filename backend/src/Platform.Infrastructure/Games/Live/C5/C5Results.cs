namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// The ONE form a C5 table's result is kept in, in <c>game.live_round.result_raw</c> (docs/THIET-KE-LIVE.md §4.3). A round is
/// seen by two paths — the live result frame (104) and the history of a connection's initial state (100) — and the result
/// is written once, so the two must give the same string: otherwise the round that both saw reads as a second, different
/// result (prod, 2026-11-12: 40 conflicts on Rồng Hổ, all the same winner). Measured that day, row by row, on what each path
/// wrote: only Rồng Hổ differs; every other table's two paths already agree and keep the upstream's string as it is. What the
/// upstream sent stays verbatim beside it, in the <c>result</c> column. Pure.
/// </summary>
public static class C5Results
{
    /// <summary>Rồng Hổ, the C5 table whose two paths differ.</summary>
    public const int RongHoGameId = 320;

    /// <summary>
    /// The four gates of Rồng Hổ, as its 104 frame names the winner (the client matches it exactly:
    /// <c>C5_RHLViewController.ts:641-658</c>). A suited tie is its own gate, so the gate decides every bet.
    /// </summary>
    private static readonly string[] RongHoGates = ["dragon", "tiger", "tie", "suited_tie"];

    /// <summary>
    /// The result as the mirror keeps it, or null when <paramref name="raw"/> is not a result this table can have: never
    /// stored, so a round is never settled on a guess (its round stays open and, unsettled, is refunded).
    /// </summary>
    public static string? Canonical(int gameId, string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return gameId == RongHoGameId ? RongHo(raw) : raw;
    }

    /// <summary>
    /// Rồng Hổ: the 104 frame says the gate alone ("dragon"); the history says it with the two cards
    /// ("dragon-s1v10:s1v9", the dragon's then the tiger's — the client's bet history draws them from it,
    /// <c>C5_RHLHistoryBetItemViewController.ts:97-98</c>). The gate alone is what both paths can give.
    /// </summary>
    private static string? RongHo(string raw)
    {
        var dash = raw.IndexOf('-', StringComparison.Ordinal);
        var gate = dash < 0 ? raw : raw[..dash];
        return Array.IndexOf(RongHoGates, gate) >= 0 ? gate : null;
    }
}

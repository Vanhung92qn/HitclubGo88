namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A real jackpot pop's game_id is the pool's jackpot CODE, not a game id (the Keno lane's lesson: Keno is 4156/4158, plain Bầu Cua
/// 12). This maps the codes that game.jackpot_pool holds on prod to a game name; a code not here is unknown — the caller drops the
/// line rather than show "game". Cross-checked against game.jackpot_pool (the lead, 2026-11-23: 12,14,16,427,501,506,507,508,4156,4158).
/// </summary>
public static class JackpotCodes
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [9] = "Xóc Đĩa",
        [14] = "Xóc Đĩa",
        [12] = "Bầu Cua",
        [16] = "Bầu Cua",
        [427] = "Roulette",
        [501] = "Sun Rồng",
        [506] = "Sun Phụng",
        [507] = "Rồng Hổ",
        [508] = "Sun Lân",
        [4156] = "Keno",
        [4158] = "Keno",
    };

    /// <summary>The game's name for a jackpot code, or null when the code is not a known jackpot (the line is dropped).</summary>
    public static string? NameOf(int code) => Names.TryGetValue(code, out var name) ? name : null;
}

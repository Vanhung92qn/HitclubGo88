namespace Platform.Infrastructure.Lobby;

/// <summary>
/// A real jackpot pop's game_id is the pool's jackpot CODE, not a game id (the Keno lane's lesson: Keno is 4156/4158, plain Bầu Cua
/// 12). This maps the codes of the pools in game.jackpot_pool to a game name; a code not here is unknown — the caller drops the
/// line rather than show "game". A pool whose code is a game the switch holds is named as that game is (HistoryWords.ServiceOf): the
/// Hitclub and Go88 ones by their clients' names (the lead, 2026-12-18).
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
        [506] = "Sun Phụng",
        [507] = "Rồng Hổ",
        [4156] = "Keno",
        [4158] = "Keno",
        [100] = "Tài Xỉu",
        [601] = "Bát Môn",
        [602] = "Tam Quốc Đại Chiến",
        [610] = "Hắc Hồng",
        [611] = "Cò Quay Nga",
        [2009] = "Xóc Đĩa",
        [2012] = "Bầu Cua",
        [4012] = "Bầu Cua Mini",
        [2305] = "Tài Xỉu Livestream",
        [2306] = "Xóc Đĩa Livestream",
        [2506] = "Aviator",
    };

    /// <summary>The game's name for a jackpot code, or null when the code is not a known jackpot (the line is dropped).</summary>
    public static string? NameOf(int code) => Names.TryGetValue(code, out var name) ? name : null;
}

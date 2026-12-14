namespace Games.TaiXiu.Md5;

/// <summary>
/// Tài Xỉu MD5, the house-banked Tài Xỉu of the generation-B clients (CLAUDE.md, a game's family and its versions: <c>Md5</c>;
/// docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md): its rows' game_id, the key its own parts are registered under. The clients call it gid 101
/// (<c>GAME.TAIXIU_MD5</c>); the platform's id is 2100 (the lead's L-A, 2026-12-14).
/// </summary>
public static class TaiXiuMd5Game
{
    /// <summary>The game's canonical id: its row in game.lease, game.game_switch and game.house_fund (V581).</summary>
    public const short GameId = 2100;
}

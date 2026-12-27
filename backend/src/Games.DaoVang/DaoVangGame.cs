namespace Games.DaoVang;

/// <summary>
/// Đào Vàng as the platform names it (docs/cong/go88/HOP-DONG-DAO-VANG.md): a family of its own, the Hitclub and Go88 clients'
/// <c>vgmn_230</c>. Only the generation-B portals serve it; Sunwin's client has no such game.
/// </summary>
public static class DaoVangGame
{
    /// <summary>Our canonical code, 607 — never the client's gid 230, which only the wire uses.</summary>
    public const short GameId = 607;
}

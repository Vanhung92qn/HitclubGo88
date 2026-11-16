using Games.XocDia.C5Jackpot;
using Platform.GameHost.Games.XocDia.C5;

namespace Platform.GameHost.Games.XocDia.C5Jackpot;

/// <summary>
/// Xóc Đĩa Jackpot (gid 329, the C5 table 77785; docs/THIET-KE-XOC-DIA-C5.md §2, §7): the version as the shared page parts serve it — the
/// <c>gameId</c> of its page (r008/C5XDLJPConfig.ts:26, 77-79), the table and chat room its opening frame names (:24, :34), its chat box's 128
/// (scenes/C5XDLJPScene.scene:18714), and its jackpot: the two meters, the slot, the jackpot history (117/118).
/// </summary>
internal sealed class XocDiaC5Jackpot : IXocDiaC5Version
{
    public static XocDiaC5Table Table { get; } =
        new(XocDiaC5JackpotRules.Id, "xd_77785", "77785", "xocdia_77785", ChatMostLength: 128, "Xóc Đĩa Jackpot", "XocDia:C5Jackpot:Bots", Jackpot: true);
}

/// <summary>Xóc Đĩa Jackpot's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class XocDiaC5JackpotHosting
{
    public static IServiceCollection AddXocDiaC5Jackpot(this IServiceCollection services) => XocDiaC5Hosting.Add<XocDiaC5Jackpot>(services);
}

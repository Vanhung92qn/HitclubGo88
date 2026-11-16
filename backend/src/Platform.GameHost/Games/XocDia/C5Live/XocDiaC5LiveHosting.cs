using Games.XocDia.C5Live;
using Platform.GameHost.Games.XocDia.C5;

namespace Platform.GameHost.Games.XocDia.C5Live;

/// <summary>
/// Xóc Đĩa Techplay (gid 321, the C5 table 77786; docs/THIET-KE-XOC-DIA-C5.md §2): the version as the shared page parts serve it — the
/// <c>gameId</c> of its page (r007/C5XDLConfig.ts:20, 74-76), the table and chat room its opening frame names (:18, :28), its chat box's 60
/// (scenes/C5XocDiaLiveScene.scene:12847).
/// </summary>
internal sealed class XocDiaC5Live : IXocDiaC5Version
{
    public static XocDiaC5Table Table { get; } = new(XocDiaC5LiveRules.Id, "xd_77786", "77786", "xocdia_77786", ChatMostLength: 60, "Xóc Đĩa Techplay", "XocDia:C5Live:Bots");
}

/// <summary>Xóc Đĩa Techplay's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class XocDiaC5LiveHosting
{
    public static IServiceCollection AddXocDiaC5Live(this IServiceCollection services) => XocDiaC5Hosting.Add<XocDiaC5Live>(services);
}

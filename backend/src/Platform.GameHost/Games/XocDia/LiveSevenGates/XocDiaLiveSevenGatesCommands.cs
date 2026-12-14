using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Protocol.Dual;
using Platform.Protocol.XocDia.LiveSevenGates;

namespace Platform.GameHost.Games.XocDia.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live's gen-B version (gid 2306) on the generation-B Live socket — [6, "MiniGame2", "xocdia_live_gateway_plugin", {cmd, …}],
/// served where the Dual zone is (docs/cong/go88/HOP-DONG-LIVE.md §1, §3). L4a: its snapshot alone, under maintenance; every other
/// command of the game is undeclared and so ignored, as any request no game serves (§7).
/// </summary>
internal sealed class XocDiaLiveSevenGatesCommands
{
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(
            DualWire.Zone,
            XocDiaLiveSevenGatesWire.Plugin,
            XocDiaLiveSevenGatesWire.Subscribe,
            QueueClass.Foldable,
            LiveMaintenanceSnapshot.Snapshots,
            RequiresLogin: true,
            new LiveMaintenanceSnapshot(XocDiaLiveSevenGatesFrames.Maintenance)),
    ];
}

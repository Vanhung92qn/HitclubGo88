using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Protocol.Dual;
using Platform.Protocol.TaiXiu.LiveBigSmall;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version (gid 2305) on the generation-B Live socket — [6, "MiniGame2", "taixiu_live_gateway_plugin", {cmd, …}],
/// served where the Dual zone is (docs/cong/go88/HOP-DONG-LIVE.md §1-§2). L4a: its snapshot alone, under maintenance; every other
/// command of the game is undeclared and so ignored, as any request no game serves (§7).
/// </summary>
internal sealed class TaiXiuLiveBigSmallCommands
{
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(
            DualWire.Zone,
            TaiXiuLiveBigSmallWire.Plugin,
            TaiXiuLiveBigSmallWire.Subscribe,
            QueueClass.Foldable,
            LiveMaintenanceSnapshot.Snapshots,
            RequiresLogin: true,
            new LiveMaintenanceSnapshot(TaiXiuLiveBigSmallFrames.Maintenance)),
    ];
}

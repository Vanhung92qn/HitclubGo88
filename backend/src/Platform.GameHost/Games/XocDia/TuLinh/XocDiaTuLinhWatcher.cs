using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// A Dual zone watching one Tứ Linh room — from its 1950 on the room's plugin to its 1951, its next room, or the end of its
/// session: the family's watch (<see cref="XocDiaWatcher"/>), its turns asked of the zone, its snapshot, its falls behind, its
/// retries' pause and its end answered by the room's narrator — as they were before the watch moved into the family
/// (2026-10-16, docs/THIET-KE-XOC-DIA.md §12.2 6c).
/// </summary>
internal sealed class XocDiaTuLinhWatcher(XocDiaTuLinhNarrator narrator, IZoneWatches zone, XocDiaTuLinhRoom room, string plugin, long playerId, string displayName)
    : XocDiaWatcher(plugin, playerId, displayName, zone.PushCodec, zone.Waiting)
{
    public XocDiaTuLinhRoom Room { get; } = room;

    protected override Task<XocDiaSnapshot> SnapshotAsync(CancellationToken cancellationToken) => narrator.SnapshotAsync(this, cancellationToken);

    protected override void FellBehind(string reason) => narrator.FellBehind(reason);

    protected override void SnapshotFailed(Exception exception) => narrator.SnapshotFailed(exception);

    protected override Task PauseAsync(TimeSpan pause) => narrator.PauseAsync(pause);

    protected override void Left() => narrator.Leave(this);
}

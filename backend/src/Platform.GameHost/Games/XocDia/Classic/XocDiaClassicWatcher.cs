using Platform.GameHost.Games.House;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// A socket bound to one of the classic game's tables — from the join the game accepted to its binding's end: the family's watch
/// (<see cref="XocDiaWatcher"/>), its turns asked of the house room's socket (<see cref="IHouseRoomSocket.Waiting"/>), its
/// snapshot, its falls behind, its retries' pause and its end answered by the table's narrator — as Tứ Linh's watch is over a
/// Dual zone.
/// </summary>
internal sealed class XocDiaClassicWatcher(XocDiaClassicNarrator narrator, IHouseRoomSocket socket, int table, long playerId, string displayName)
    : XocDiaWatcher(Name, playerId, displayName, socket.PushCodec, socket.Waiting)
{
    /// <summary>What the watch is named by: a house room's binding holds its watch, and nothing looks one up by its plugin.</summary>
    public const string Name = "xocdia-classic";

    public int Table { get; } = table;

    protected override Task<XocDiaSnapshot> SnapshotAsync(CancellationToken cancellationToken) => narrator.SnapshotAsync(this, cancellationToken);

    protected override void FellBehind(string reason) => narrator.FellBehind(reason);

    protected override void SnapshotFailed(Exception exception) => narrator.SnapshotFailed(exception);

    protected override Task PauseAsync(TimeSpan pause) => narrator.PauseAsync(pause);

    protected override void Left() => narrator.Leave(this);
}

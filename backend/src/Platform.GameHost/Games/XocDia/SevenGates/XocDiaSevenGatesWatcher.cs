using Platform.GameHost.Games.House;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A socket bound to one of the generation-B Xóc Đĩa's tables — from the join the game accepted to its binding's end: the family's
/// watch (<see cref="XocDiaWatcher"/>), its turns asked of the house room's socket (<see cref="IHouseRoomSocket.Waiting"/>), its
/// snapshot, its falls behind, its retries' pause and its end answered by the table's narrator.
/// </summary>
internal sealed class XocDiaSevenGatesWatcher(
    XocDiaSevenGatesNarrator narrator, IHouseRoomSocket socket, int table, long playerId, string displayName, short? avatarId)
    : XocDiaWatcher(Name, playerId, displayName, socket.PushCodec, socket.Waiting)
{
    /// <summary>What the watch is named by: a house room's binding holds its watch, and nothing looks one up by its plugin.</summary>
    public const string Name = "xocdia-seven-gates";

    public int Table { get; } = table;

    /// <summary>The avatar the player chose, as its session has it; null for none.</summary>
    public short? AvatarId { get; } = avatarId;

    protected override Task<XocDiaSnapshot> SnapshotAsync(CancellationToken cancellationToken) => narrator.SnapshotAsync(this, cancellationToken);

    protected override void FellBehind(string reason) => narrator.FellBehind(reason);

    protected override void SnapshotFailed(Exception exception) => narrator.SnapshotFailed(exception);

    protected override Task PauseAsync(TimeSpan pause) => narrator.PauseAsync(pause);

    protected override void Left() => narrator.Leave(this);
}

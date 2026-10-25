using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.Protocol.House;

/// <summary>
/// The room frames of a house-banked game on zone "Simms" that are not a card table's (docs/HOP-DONG-PHONG-NHA.md §4): the
/// answer to a JoinRoom of a house room — <see cref="TableFrames.JoinAccepted"/> names a table's own id and nothing above —
/// and the words of a room that is no game's. Every other room answer is the card tables' own frame, as the client reads it
/// whatever the room: <see cref="TableFrames.JoinRefused"/>, <see cref="TableFrames.LeaveAccepted"/>,
/// <see cref="TableFrames.LeaveRefusedWhilePlaying"/>.
/// </summary>
public static class HouseFrames
{
    /// <summary>
    /// The words of a JoinRoom of a house room no game serves here — a gid not registered, or not on this socket's path —
    /// and of a card room on a path of house rooms only (§4).
    /// </summary>
    public const string NoSuchRoom = "Phòng không tồn tại";

    /// <summary>
    /// JoinRoom of a house room accepted: <c>[3, true, 0, rid, ""]</c>, the card table's answer with the house room's id
    /// (GamePlayManager.ts stores index 3 as the room every later room frame names). The game's snapshot follows it: the
    /// first turn of the room's watch.
    /// </summary>
    public static JsonArray JoinAccepted(long roomId)
    {
        if (!HouseRoomId.Is(roomId))
        {
            throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "The answer names a house room's id.");
        }

        return [JsonValue.Create(TableWire.JoinRoomResponse), true, JsonValue.Create(0L), JsonValue.Create(roomId), ""];
    }
}

namespace Platform.Protocol.House;

/// <summary>
/// The room ids (<c>rid</c>) of the house-banked games on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md §2): a RANGE of its own,
/// told apart from a card table's id and a pool's number by the number alone, never by a lookup — <c>2,100,000,000 + gid ×
/// 10,000 + index</c>, the index 0 to 9,999 and the gid 1 to 4,700, so every one is at most 2,147,009,999: within int32, as
/// every rid any page has ever been sent (the lead, 2026-10-16: a <c>rid | 0</c> would turn a larger one negative, silently).
/// </summary>
/// <remarks>
/// The ranges, both ways: a card table's id is below <see cref="Tables.TableWire.FirstPoolNumber"/> (2,000,000,000); a pool's
/// number is above it and far below 2,100,000,000 (Tables/PoolNumber.cs: under ~2,002,100,000); a house room is from
/// <see cref="First"/> to <see cref="Last"/>. Xóc Đĩa's first table is 2,100,090,000; Bầu Cua's room 2,100,120,000.
/// </remarks>
public static class HouseRoomId
{
    /// <summary>The first house room id: game 0's index 0 — no game has gid 0, so no room is ever this one.</summary>
    public const long First = 2_100_000_000;

    /// <summary>The last id of the range: int32's largest. Ids above 2,147,009,999 are of no gid a host may register.</summary>
    public const long Last = int.MaxValue;

    /// <summary>How many rooms one game may number: its index is 0 to 9,999.</summary>
    public const int RoomsPerGame = 10_000;

    /// <summary>The largest gid with a room range: 2,100,000,000 + 4,700 × 10,000 + 9,999 = 2,147,009,999.</summary>
    public const long LastGameId = 4_700;

    /// <summary>Whether <paramref name="roomId"/> is in the house rooms' range — whatever game it names, registered or not.</summary>
    public static bool Is(long roomId) => roomId is >= First and <= Last;

    /// <summary>The gid a house room id names (<see cref="Is"/> first).</summary>
    public static long GameOf(long roomId) => Is(roomId)
        ? (roomId - First) / RoomsPerGame
        : throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "Not a house room id.");

    /// <summary>The room's index within its game (<see cref="Is"/> first).</summary>
    public static int IndexOf(long roomId) => Is(roomId)
        ? (int)((roomId - First) % RoomsPerGame)
        : throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "Not a house room id.");

    /// <summary>The id of room <paramref name="index"/> of game <paramref name="gameId"/>.</summary>
    public static long Of(long gameId, int index)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gameId, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gameId, LastGameId);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, RoomsPerGame);
        return First + gameId * RoomsPerGame + index;
    }
}

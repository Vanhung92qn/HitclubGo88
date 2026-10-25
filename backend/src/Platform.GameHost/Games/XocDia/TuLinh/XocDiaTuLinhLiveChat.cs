namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Which chat lines Tứ Linh's narrator tells in its four rooms: the family's pacing (<see cref="XocDiaLiveChat"/>) over game 14's
/// rooms — its type and constructor what they were before the pacing moved into the family (2026-10-16).
/// </summary>
/// <remarks>The narrator's loop only.</remarks>
internal sealed class XocDiaTuLinhLiveChat(TimeProvider time) : XocDiaLiveChat(time, (short)XocDiaTuLinhOptions.AllRooms.Count);

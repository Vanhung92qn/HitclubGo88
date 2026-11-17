using System.Globalization;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A line told at a room of a Xóc Đĩa version — a player's or a guest's — as the room keeps it: its writer and its words.</summary>
internal readonly record struct XocDiaRoomLine(long PlayerId, string Text);

/// <summary>
/// The rooms' chat as a Xóc Đĩa version keeps it for a joiner (docs/THIET-KE-QUAN-LY-BOT.md §7.2): each room's last lines, across a deploy
/// too (<see cref="BotChatTails"/>, a room keyed by its index). The client keeps no chat and asks for none — its lines are bubbles over
/// the seats (XocDiaFullScreenGameView.ts:570-578, XocDiaTuLinhGameView.ts:1526-1544) — so a joiner is told the room's last lines right
/// after its snapshot, as the chat lines (102) they were.
/// </summary>
internal static class XocDiaRoomChat
{
    /// <summary>The kept lines of <paramref name="room"/> of <paramref name="gameId"/>: as many as a joiner may ever be given.</summary>
    public static KeptChat<XocDiaRoomLine> Keep(BotChatTails tails, TimeProvider time, short gameId, int room) =>
        new(tails, time, gameId, room.ToString(CultureInfo.InvariantCulture), BotChatTails.Keep, Body, TryRead);

    /// <summary>
    /// The origin of a player's line read from the room's chat table (<c>game.xocdia_chat</c>, by its id): every host names it alike, so
    /// both colours keep it once.
    /// </summary>
    public static string OriginOf(long chatId) => "chat:" + chatId.ToString(CultureInfo.InvariantCulture);

    private static JsonObject Body(XocDiaRoomLine line) => new() { ["u"] = line.PlayerId, ["m"] = line.Text };

    private static bool TryRead(JsonNode body, out XocDiaRoomLine line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new XocDiaRoomLine(writer, words);
            return true;
        }

        line = default;
        return false;
    }
}

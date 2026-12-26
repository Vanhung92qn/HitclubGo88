using System.Globalization;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Bots;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A line told at a room of a Xóc Đĩa version — a player's or a guest's — as the room keeps it: its writer, the name it was told under and its words.</summary>
internal readonly record struct XocDiaRoomLine(long PlayerId, string DisplayName, string Text);

/// <summary>
/// The rooms' chat as a Xóc Đĩa version keeps it for a joiner (docs/THIET-KE-QUAN-LY-BOT.md §7.2): each room's last lines, across a deploy
/// too (<see cref="BotChatTails"/>, a room keyed by its index). The client empties its chat box at every 202 and fills it with the
/// frame's <c>cH</c>: the room's last lines (<see cref="History"/>).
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

    /// <summary>The last <paramref name="count"/> lines of a room as its 202 lists them, oldest first.</summary>
    public static IReadOnlyList<TableChatLine> History(KeptChat<XocDiaRoomLine> chat, int count)
    {
        ArgumentNullException.ThrowIfNull(chat);
        return [.. chat.LastSaid(count).Select(said => new TableChatLine(said.Line.PlayerId, said.Line.DisplayName, said.Line.Text, said.At))];
    }

    private static JsonObject Body(XocDiaRoomLine line) => new() { ["u"] = line.PlayerId, ["n"] = line.DisplayName, ["m"] = line.Text };

    private static bool TryRead(JsonNode body, out XocDiaRoomLine line)
    {
        if (body is JsonObject kept && kept["u"]?.GetValue<long>() is { } writer && kept["m"]?.GetValue<string>() is { } words)
        {
            // A line kept before 2026-12-27 has no name.
            line = new XocDiaRoomLine(writer, kept["n"]?.GetValue<string>() ?? string.Empty, words);
            return true;
        }

        line = default;
        return false;
    }
}

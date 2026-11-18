using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Games.Volta;

/// <summary>A Volta version's chat room, as its page names it (313 "volta": r001/VoltaConfig.ts:27; 325 "volta_balanced": r000/JVoltaConfig.ts:28).</summary>
internal sealed record VoltaChatRoom(string Name, short GameId);

/// <summary>What a page sent on the chat socket, read: its command, the room it names, its login's token, its line.</summary>
internal sealed record VoltaChatAsk(string Command, string? RoomName, string? AccessToken, string? Content);

/// <summary>
/// The Volta chat's frames (docs/HOP-DONG-VOLTA.md §10; both pages: 313 r002/VoltaChatWebSocketHandler.ts:68-88,
/// r002/VoltaChatController.ts:92-121; 325 r002/JVoltaChatWebSocketHandler.ts, r001/JVoltaChatController.ts:86-116): JSON text objects
/// <c>{command, …}</c>. A line's <c>message</c> is itself a JSON string <c>{"chatContent": …}</c> — the page parses it without a guard on a
/// live line (r002/VoltaChatController.ts:121), so it is always written whole. Pure: no I/O, no clock.
/// </summary>
internal static class VoltaChatFrames
{
    public const string LogIn = "login";

    public const string FetchChatBox = "fetchChatBox";

    public const string Chat = "chat";

    /// <summary>The answer to a login (the page then asks its room: r002/VoltaChatWebSocketHandler.ts:71-75).</summary>
    public static string LoggedIn() => """{"command":"login"}""";

    /// <summary>A token that stands for nobody: only logged by the page (r002/VoltaChatWebSocketHandler.ts:84-85).</summary>
    public static string Refused() => """{"command":"error"}""";

    /// <summary>
    /// A page's frame read; null when it is not a JSON object with a command — the page's pings (<c>[7,"Simms",N,0]</c>,
    /// r002/VoltaChatWebSocketHandler.ts:62-65) are an array: nothing to answer.
    /// </summary>
    public static VoltaChatAsk? Read(ReadOnlySpan<byte> frame)
    {
        JsonObject? read;
        try
        {
            read = JsonNode.Parse(frame) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        return read is not null && TextOf(read, "command") is { } command
            ? new VoltaChatAsk(command, TextOf(read, "roomName"), TextOf(read, "accessToken"), ContentOf(TextOf(read, "message")))
            : null;
    }

    /// <summary>The room's lines a page that asks is told, oldest first; a tip is not a line here (the page drops <c>t == "TIP"</c>).</summary>
    public static string Box(string roomName, IEnumerable<LivestreamChatLine> lines)
    {
        var messages = new JsonArray();
        foreach (var line in lines)
        {
            if (Said(line) is { } said)
            {
                messages.Add(new JsonObject { ["fromUser"] = said.From, ["message"] = said.Message, ["top"] = 0 });
            }
        }

        return new JsonObject { ["command"] = FetchChatBox, ["roomName"] = roomName, ["messages"] = messages }.ToJsonString();
    }

    /// <summary>One new line of the room as every page in it is told it, its writer too (the page never shows its own first); null for a tip.</summary>
    public static string? Told(string roomName, LivestreamChatLine line) =>
        Said(line) is { } said
            ? new JsonObject
            {
                ["command"] = Chat,
                ["roomName"] = roomName,
                ["fromUser"] = said.From,
                ["message"] = said.Message,
                ["top"] = 0,
            }.ToJsonString()
            : null;

    /// <summary>
    /// A line as the pages read it: who said it, its text inside JSON; its rank is always 0 (no "[TOP n]" prefix,
    /// r002/VoltaChatItemView.ts:68). Null for a tip (no text) and a line without a name (drawn as an error, r002/VoltaChatItemView.ts:72).
    /// </summary>
    private static (string From, string Message)? Said(LivestreamChatLine line) =>
        line.Kind == LivestreamChatKind.Tip || string.IsNullOrEmpty(line.Text) || string.IsNullOrEmpty(line.SenderName)
            ? null
            : (line.SenderName, new JsonObject { ["chatContent"] = line.Text }.ToJsonString());

    /// <summary>The text inside a sent line's message (<c>JSON.stringify({chatContent})</c>, r002/VoltaChatController.ts:67-69); null otherwise.</summary>
    private static string? ContentOf(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(message) is JsonObject body ? TextOf(body, "chatContent") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonObject frame, string name) =>
        frame[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

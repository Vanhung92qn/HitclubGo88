using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Volta;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The Volta chat's frames (docs/HOP-DONG-VOLTA.md §10): what a page sends read as r002/VoltaChatWebSocketHandler.ts writes it, what it is
/// told written as r002/VoltaChatController.ts:92-121 reads it — a line's text always JSON inside the frame, never a line the page would
/// draw as an error or drop.
/// </summary>
public sealed class VoltaChatFramesTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 18, 10, 0, 0, TimeSpan.Zero);

    private static VoltaChatAsk? Read(string text) => VoltaChatFrames.Read(Encoding.UTF8.GetBytes(text));

    private static LivestreamChatLine Line(LivestreamChatKind kind, string sender, string? text) =>
        new(null, 313, kind, sender, text, kind == LivestreamChatKind.Tip ? 5_000 : null, null, At);

    [Fact]
    public void A_pages_messages_are_read_as_it_writes_them()
    {
        Assert.Equal(new VoltaChatAsk("login", null, "abc", null), Read("""{"command":"login","accessToken":"abc","wsToken":"w"}"""));
        Assert.Equal(new VoltaChatAsk("fetchChatBox", "volta", null, null), Read("""{"command":"fetchChatBox","roomName":"volta"}"""));
        Assert.Equal(
            new VoltaChatAsk("chat", "volta", null, "Nhà 1-0"),
            Read("""{"command":"chat","roomName":"volta","message":"{\"chatContent\":\"Nhà 1-0\"}"}"""));
    }

    [Theory]
    [InlineData("""[7,"Simms",1,0]""")]
    [InlineData("ping")]
    [InlineData("""{"roomName":"volta"}""")]
    [InlineData("""{"command":7}""")]
    public void A_ping_or_anything_without_a_command_is_nothing_to_answer(string text) => Assert.Null(Read(text));

    [Theory]
    [InlineData("""{"command":"chat","roomName":"volta","message":"Nhà 1-0"}""")]
    [InlineData("""{"command":"chat","roomName":"volta","message":"{\"chatContent\":7}"}""")]
    [InlineData("""{"command":"chat","roomName":"volta"}""")]
    public void A_line_whose_message_is_not_its_json_has_no_text(string text) => Assert.Null(Read(text)!.Content);

    [Fact]
    public void A_line_is_told_with_its_text_inside_json_and_no_rank()
    {
        var told = JsonNode.Parse(VoltaChatFrames.Told("volta", Line(LivestreamChatKind.Line, "anhvolta", "Khách \"1-0\" <b>"))!)!;

        Assert.Equal(
            ["command", "roomName", "fromUser", "message", "top"],
            told.AsObject().Select(field => field.Key));
        Assert.Equal("chat", told["command"]!.GetValue<string>());
        Assert.Equal("volta", told["roomName"]!.GetValue<string>());
        Assert.Equal("anhvolta", told["fromUser"]!.GetValue<string>());
        Assert.Equal("Khách \"1-0\" <b>", JsonNode.Parse(told["message"]!.GetValue<string>())!["chatContent"]!.GetValue<string>());
        Assert.Equal(0, told["top"]!.GetValue<int>());
    }

    [Fact]
    public void A_tip_or_a_line_without_a_name_is_never_told_and_never_in_the_box()
    {
        var tip = Line(LivestreamChatKind.Tip, "binh", null);
        var nameless = Line(LivestreamChatKind.Told, "", "xin chào");
        var bot = Line(LivestreamChatKind.Told, "Minh Tú", "Nhà đang lên");

        Assert.Null(VoltaChatFrames.Told("volta", tip));
        Assert.Null(VoltaChatFrames.Told("volta", nameless));

        var box = JsonNode.Parse(VoltaChatFrames.Box("volta", [tip, nameless, bot]))!;
        Assert.Equal("fetchChatBox", box["command"]!.GetValue<string>());
        Assert.Equal("volta", box["roomName"]!.GetValue<string>());
        var only = Assert.Single(box["messages"]!.AsArray())!;
        Assert.Equal("Minh Tú", only["fromUser"]!.GetValue<string>());
        Assert.Equal(["fromUser", "message", "top"], only.AsObject().Select(field => field.Key));
    }

    [Fact]
    public void The_login_and_the_refusal_are_the_frames_the_page_switches_on()
    {
        Assert.Equal("""{"command":"login"}""", VoltaChatFrames.LoggedIn());
        Assert.Equal("""{"command":"error"}""", VoltaChatFrames.Refused());
    }
}

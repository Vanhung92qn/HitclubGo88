using System.Text;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a C5 chat's frames carry beyond Sunwin's (step C5b of docs/cong/THIET-KE-C5-DOI-B.md §2.8): on the generation-B wire, who said each
/// line (<c>memberId</c>, a bot's line none), who the page is and the room's least balance in BACK_ROOM_DATA (<c>memberId</c>,
/// <c>minBalance</c>), a flood as RATE_LIMIT_EXCEEDED and a ban as USER_BLOCKED; on Sunwin's, its frames to the byte as they always were.
/// </summary>
public sealed class C5ChatExtrasTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);

    private static readonly LivestreamChatLine Said = new(11, 323, LivestreamChatKind.Line, "an", "xin chao", null, null, At) { PlayerId = 42 };

    private static readonly LivestreamChatLine Tipped = new(12, 323, LivestreamChatKind.Tip, "an", null, 10_000, null, At) { PlayerId = 42 };

    private static readonly LivestreamChatLine BotSaid = new(null, 323, LivestreamChatKind.Told, "bot", "chao ca nha", null, null, At);

    private static C5ChatExtras GenerationB => new SimmsJsonC5Dialect(identity: null!).ChatExtras;

    [Fact]
    public void The_dialects_say_what_their_pages_read_the_generation_b_chat_all_three_sunwins_none()
    {
        Assert.Equal(new C5ChatExtras(Members: true, LeastBalance: true, RefusalKinds: true), GenerationB);
        Assert.Equal(C5ChatExtras.None, new SunwinC5Dialect(tickets: null!).ChatExtras);
    }

    [Fact]
    public void A_generation_b_line_names_its_player_as_text_a_bots_line_names_nobody()
    {
        Assert.Equal(
            """{"type":"BACK_MESSAGE","body":{"senderFullName":"an","type":"MESSAGE","message":"xin chao","memberId":"42"}}""",
            Text(C5ChatSocket.FrameOf(Said, GenerationB)));
        Assert.Equal(
            """{"type":"BACK_USER_EVENT","body":{"senderFullName":"an","type":"DEALER_TIPS","message":"10000-10K","memberId":"42"}}""",
            Text(C5ChatSocket.FrameOf(Tipped, GenerationB)));
        Assert.Equal(
            """{"type":"BACK_MESSAGE","body":{"senderFullName":"bot","type":"MESSAGE","message":"chao ca nha"}}""",
            Text(C5ChatSocket.FrameOf(BotSaid, GenerationB)));
    }

    [Fact]
    public void A_generation_b_room_tells_its_lines_who_the_page_is_and_the_least_balance_it_was_given()
    {
        Assert.Equal(
            """{"type":"BACK_ROOM_DATA","body":{"messages":[{"senderFullName":"an","type":"MESSAGE","message":"xin chao","memberId":"42"},"""
            + """{"senderFullName":"bot","type":"MESSAGE","message":"chao ca nha"}],"memberId":"7","minBalance":50001}}""",
            Text(C5ChatSocket.RoomFrameOf([Said, BotSaid], GenerationB, playerId: 7, leastBalance: 50_001)));
    }

    [Fact]
    public void Sunwins_frames_are_as_they_always_were_a_players_id_never_told()
    {
        foreach (var extras in new C5ChatExtras?[] { null, C5ChatExtras.None })
        {
            Assert.Equal(
                """{"type":"BACK_MESSAGE","body":{"senderFullName":"an","type":"MESSAGE","message":"xin chao"}}""",
                Text(C5ChatSocket.FrameOf(Said, extras)));
            Assert.Equal(
                """{"type":"BACK_USER_EVENT","body":{"senderFullName":"an","type":"DEALER_TIPS","message":"10000-10K"}}""",
                Text(C5ChatSocket.FrameOf(Tipped, extras)));
            Assert.Equal(
                """{"type":"BACK_ROOM_DATA","body":{"messages":[{"senderFullName":"an","type":"MESSAGE","message":"xin chao"}]}}""",
                Text(C5ChatSocket.RoomFrameOf([Said], extras, playerId: 7, leastBalance: 50_001)));
        }
    }

    [Theory]
    [InlineData(nameof(LivestreamChatRefusal.InsufficientBalance), "INSUFFICIENT_BALANCE", "INSUFFICIENT_BALANCE")]
    [InlineData(nameof(LivestreamChatRefusal.TooLong), "MESSAGE_LENGTH_EXCEEDED", "MESSAGE_LENGTH_EXCEEDED")]
    [InlineData(nameof(LivestreamChatRefusal.LongWord), "MESSAGE_LENGTH_EXCEEDED", "MESSAGE_LENGTH_EXCEEDED")]
    [InlineData(nameof(LivestreamChatRefusal.TooFast), "RATE_LIMIT_EXCEEDED", "MESSAGE_LENGTH_EXCEEDED")]
    [InlineData(nameof(LivestreamChatRefusal.Banned), "USER_BLOCKED", null)]
    [InlineData(nameof(LivestreamChatRefusal.Empty), null, null)]
    [InlineData(nameof(LivestreamChatRefusal.NoRoom), null, null)]
    [InlineData(nameof(LivestreamChatRefusal.Unavailable), null, null)]
    public void A_refusal_is_told_by_its_own_kind_on_the_generation_b_wire_as_it_always_was_on_sunwins(
        string refused, string? generationB, string? sunwin)
    {
        var refusal = Enum.Parse<LivestreamChatRefusal>(refused);
        Assert.Equal(generationB, KindOf(C5ChatSocket.ErrorFrameOf(refusal, GenerationB)));
        Assert.Equal(sunwin, KindOf(C5ChatSocket.ErrorFrameOf(refusal, C5ChatExtras.None)));
        Assert.Equal(sunwin, KindOf(C5ChatSocket.ErrorFrameOf(refusal)));
    }

    [Fact]
    public void A_generation_b_ban_is_told_as_user_blocked_with_the_bans_words()
    {
        Assert.Equal(
            $$$"""{"type":"BACK_ERROR","body":{"senderFullName":"","type":"USER_BLOCKED","message":"{{{Escaped(IdentityMessages.ChatBanned)}}}"}}""",
            Text(C5ChatSocket.ErrorFrameOf(LivestreamChatRefusal.Banned, GenerationB)!));
    }

    private static string Text(byte[] frame) => Encoding.UTF8.GetString(frame);

    private static string? KindOf(byte[]? frame) =>
        frame is null ? null : System.Text.Json.Nodes.JsonNode.Parse(frame)!["body"]!["type"]!.GetValue<string>();

    /// <summary>The words as the frame's writer escapes them (System.Text.Json's default: every non-ASCII letter as \uXXXX).</summary>
    private static string Escaped(string words) => System.Text.Json.JsonSerializer.Serialize(words)[1..^1];
}

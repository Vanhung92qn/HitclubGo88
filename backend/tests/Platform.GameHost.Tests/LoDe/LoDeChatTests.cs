using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Lô Đề Nhanh's chat end to end — the real game host pipeline, a real database, players signed up and logged in for real,
/// the socket spoken as LDSTWebSocketHandler.ts speaks it (docs/HOP-DONG-LO-DE.md §2.11): every frame compared WHOLE with
/// what the client parses.
/// </summary>
public sealed class LoDeChatTests(PostgresFixture fixture)
{
    private const string Room = "lodesieutoc_new";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>The fields of a <c>chat</c> frame, in order (LDSTChatController.ts:56-60).</summary>
    private static readonly string[] ChatFields = ["command", "roomName", "fromUser", "message"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_logged_in_player_reads_the_room_and_a_line_reaches_everybody_in_it_its_writer_too()
    {
        await using var host = await HostAsync();
        var anh = await host.SignUpAsync("lodechat01", "anhlode");
        var binh = await host.SignUpAsync("lodechat02", "binhlode");
        await using var one = await host.ConnectAsync();
        await using var two = await host.ConnectAsync();

        await one.SendAsync($$"""{"command":"login","accessToken":"{{anh.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await one.ReceiveAsync());
        await two.SendAsync($$"""{"command":"login","accessToken":"{{binh.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await two.ReceiveAsync());

        await one.SendAsync("""{"command":"fetchChatBox","roomName":"lodesieutoc_new"}""");
        Assert.Equal("""{"command":"fetchChatBox","roomName":"lodesieutoc_new","messages":[]}""", await one.ReceiveAsync());

        // As LDSTChatView.ts:152 writes a line: its text inside JSON inside the frame; a ping between, answered by nothing.
        await one.SendAsync("""{"c":"p","id":1}""");
        await one.SendAsync(Line("  Chào cả nhà  "));
        var told = Unescaped("""{"command":"chat","roomName":"lodesieutoc_new","fromUser":"anhlode","message":"{\"chatContent\":\"Chào cả nhà\"}"}""");
        Assert.Equal(told, Unescaped(await one.ReceiveAsync()));
        Assert.Equal(told, Unescaped(await two.ReceiveAsync()));

        // A second line within the second is dropped, as the client would have kept it (LDSTChatView.ts:150).
        await one.SendAsync(Line("quá nhanh"));
        await Task.Delay(TimeSpan.FromSeconds(1.1), Ct);
        await one.SendAsync(Line("lô 79"));
        Assert.Contains("lô 79", Unescaped(await two.ReceiveAsync()), StringComparison.Ordinal);

        await two.SendAsync("""{"command":"fetchChatBox","roomName":"lodesieutoc_new"}""");
        Assert.Equal(
            Unescaped("""{"command":"fetchChatBox","roomName":"lodesieutoc_new","messages":[{"fromUser":"anhlode","message":"{\"chatContent\":\"Chào cả nhà\"}"},{"fromUser":"anhlode","message":"{\"chatContent\":\"lô 79\"}"}]}"""),
            Unescaped(await two.ReceiveAsync()));
    }

    [Fact]
    public async Task A_token_that_names_no_login_is_told_the_error_both_clients_read_and_the_socket_is_closed()
    {
        await using var host = await HostAsync();
        await using var socket = await host.ConnectAsync();

        await socket.SendAsync("""{"command":"login","accessToken":"not-a-token"}""");

        Assert.Equal("""{"command":"error","status":500,"code":500}""", await socket.ReceiveAsync());
        await socket.ExpectClosedAsync();
    }

    [Fact]
    public async Task A_line_of_a_player_below_20000_is_not_told_nor_one_before_the_login_nor_one_of_another_room()
    {
        await using var host = await HostAsync();
        var rich = await host.SignUpAsync("lodechat03", "richlode");
        var poor = await new TaiXiuWorld(host.Db).PlayerAsync(19_999, Ct);
        var poorToken = await host.Identity.IssueAccessTokenAsync(poor.LoginId, Ct);
        Assert.NotNull(poorToken);
        await using var listener = await host.ConnectAsync();
        await using var speaker = await host.ConnectAsync();
        await listener.SendAsync($$"""{"command":"login","accessToken":"{{rich.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await listener.ReceiveAsync());

        await speaker.SendAsync(Line("chưa đăng nhập"));
        await speaker.SendAsync($$"""{"command":"login","accessToken":"{{poorToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await speaker.ReceiveAsync());
        await speaker.SendAsync(Line("dưới hai mươi nghìn"));
        await speaker.SendAsync(Line("phòng khác").Replace(Room, "lode", StringComparison.Ordinal));

        // The listener speaks last: its own line is the first it hears — nothing of the speaker came before it.
        await listener.SendAsync(Line("chỉ dòng này"));
        Assert.Contains("chỉ dòng này", Unescaped(await listener.ReceiveAsync()), StringComparison.Ordinal);
        Assert.Contains("chỉ dòng này", Unescaped(await speaker.ReceiveAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// Part B3, gate C6, and B3b, in Lô Đề Nhanh (303): a line of a person whose chat the admin closed — everywhere — is told to nobody; the
    /// person alone is answered the §8 words on the page's own warning line ("SystemWarning", LDSTChatItemView.ts:58), the time as Việt Nam
    /// reads it (past midnight UTC); muted in Lô Đề thường (302) only, the person is heard here.
    /// </summary>
    [Fact]
    public async Task A_person_whose_chat_is_closed_is_answered_alone_on_the_pages_warning_line_and_a_ban_of_the_other_lo_de_closes_nothing()
    {
        await using var host = await HostAsync();
        await ExpectTheWarningAsync(
            host,
            LoDeSieuTocRest.SocketPath,
            LoDeSieuTocHosting.ChatRoom,
            "SystemWarning",
            otherGame: "302",
            thisGame: "NULL",
            until: "2099-06-30T17:05:00Z",
            words: "Bạn đang bị khoá chat tới 00:05 ngày 01/07.");
    }

    /// <summary>
    /// B3b in Lô Đề thường (302): the person alone is answered on 302's own warning line — from no one, "" (ChatController.ts:116,
    /// LoDeChatItem.ts:66-69) — and nobody else in "lode" hears a thing; muted in Lô Đề Nhanh (303) only, the person is heard here.
    /// </summary>
    [Fact]
    public async Task A_person_whose_chat_is_closed_in_lo_de_thuong_is_answered_alone_on_its_pages_warning_line()
    {
        await using var host = await HostAsync();
        await ExpectTheWarningAsync(
            host,
            LoDeClassicRest.SocketPath,
            LoDeClassicHosting.ChatRoom,
            "",
            otherGame: "303",
            thisGame: "302",
            until: "2099-01-02T18:30:00Z",
            words: "Bạn đang bị khoá chat tới 01:30 ngày 03/01.");
    }

    /// <summary>
    /// The B3b scene of one room: heard while muted in the other Lô Đề; muted here, the speaker's line answered with the warning frame —
    /// compared whole — on its socket alone; the listener's own line, after the muted one had time to arrive, the next either of them hears;
    /// the room's lines without the words.
    /// </summary>
    private static async Task ExpectTheWarningAsync(
        ChatHost host, string path, string room, string warningName, string otherGame, string thisGame, string until, string words)
    {
        var listen = await host.SignUpAsync("lodechat05", "nghelode");
        var speak = await host.SignUpAsync("lodechat06", "noilode");
        await using var listener = await host.ConnectAsync(path);
        await using var speaker = await host.ConnectAsync(path);
        await listener.SendAsync($$"""{"command":"login","accessToken":"{{listen.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await listener.ReceiveAsync());
        await speaker.SendAsync($$"""{"command":"login","accessToken":"{{speak.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await speaker.ReceiveAsync());
        var restrictions = host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>();

        // Muted in the other Lô Đề only: heard here.
        await MuteAsync(otherGame, "NULL");
        await restrictions.ReadAsync(Ct);
        await speaker.SendAsync(Line(room, "vẫn nói được"));
        Assert.Contains("vẫn nói được", Unescaped(await listener.ReceiveAsync()), StringComparison.Ordinal);
        Assert.Contains("vẫn nói được", Unescaped(await speaker.ReceiveAsync()), StringComparison.Ordinal);

        // Muted here: the speaker alone is answered. Given time to reach the room (a told line takes a balance's read and the room's turn: far
        // under the wait), the listener's own line is still the next it hears, and the speaker's after the warning.
        await MuteAsync(thisGame, $"'{until}'");
        await restrictions.ReadAsync(Ct);
        await speaker.SendAsync(Line(room, "bị khoá rồi"));
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
        await listener.SendAsync(Line(room, "chỉ dòng này"));
        Assert.Contains("chỉ dòng này", Unescaped(await listener.ReceiveAsync()), StringComparison.Ordinal);
        var warning = JsonNode.Parse(await speaker.ReceiveAsync())!.AsObject();
        Assert.Equal(ChatFields, warning.Select(field => field.Key));
        Assert.Equal("chat", warning["command"]!.GetValue<string>());
        Assert.Equal(room, warning["roomName"]!.GetValue<string>());
        Assert.Equal(warningName, warning["fromUser"]!.GetValue<string>());
        Assert.True(
            JsonNode.DeepEquals(new JsonObject { ["chatContent"] = words }, JsonNode.Parse(warning["message"]!.GetValue<string>())),
            warning["message"]!.GetValue<string>());
        Assert.Contains("chỉ dòng này", Unescaped(await speaker.ReceiveAsync()), StringComparison.Ordinal);

        // The room keeps the listener's line, and nothing of the muted one or of its answer.
        await listener.SendAsync($$"""{"command":"fetchChatBox","roomName":"{{room}}"}""");
        var kept = Unescaped(await listener.ReceiveAsync());
        Assert.Contains("chỉ dòng này", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("bị khoá", kept, StringComparison.Ordinal);

        async Task MuteAsync(string game, string ends)
        {
            await using var mute = host.Db.Admin.CreateCommand(
                $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({speak.PlayerId}, 3, {game}, {ends}, 'kiểm tra', 1)");
            Assert.Equal(1, await mute.ExecuteNonQueryAsync(Ct));
        }
    }

    private static string Line(string text) => Line(Room, text);

    private static string Line(string room, string text) =>
        new JsonObject
        {
            ["command"] = "chat",
            ["roomName"] = room,
            ["message"] = new JsonObject { ["chatContent"] = text }.ToJsonString(),
        }.ToJsonString();

    /// <summary>A frame parsed and written again with its letters unescaped — and its message's own JSON too.</summary>
    private static string Unescaped(string frame)
    {
        var options = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var node = JsonNode.Parse(frame)!.AsObject();
        if (node["message"] is JsonValue message)
        {
            node["message"] = JsonNode.Parse(message.GetValue<string>())!.ToJsonString(options);
        }

        if (node["messages"] is JsonArray lines)
        {
            foreach (var line in lines)
            {
                line!["message"] = JsonNode.Parse(line["message"]!.GetValue<string>())!.ToJsonString(options);
            }
        }

        return node.ToJsonString(options);
    }

    private async Task<ChatHost> HostAsync() => new(await fixture.CreateDatabaseAsync());

    /// <summary>The real game host on an in-memory server and a fresh database (Lô Đề Nhanh's switch closed: its driver idles).</summary>
    private sealed class ChatHost : WebApplicationFactory<Program>
    {
        public ChatHost(TestDatabase db)
        {
            Db = db;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-lode", 4, System.Net.IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<ChatClient> ConnectAsync(string path = LoDeSieuTocRest.SocketPath)
        {
            var client = Server.CreateWebSocketClient();
            return new ChatClient(await client.ConnectAsync(new Uri(Server.BaseAddress, path), Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The client's side of the chat socket: one JSON object a text message.</summary>
    private sealed class ChatClient(WebSocket socket) : IAsyncDisposable
    {
        public Task SendAsync(string json) =>
            socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, Ct);

        public async Task<string> ReceiveAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[16 * 1024];
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(buffer.AsMemory(length), patience.Token);
                Assert.NotEqual(WebSocketMessageType.Close, received.MessageType);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            return Encoding.UTF8.GetString(buffer, 0, length);
        }

        public async Task ExpectClosedAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[1024];
            var received = await socket.ReceiveAsync(buffer.AsMemory(), patience.Token);
            Assert.Equal(WebSocketMessageType.Close, received.MessageType);
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }
    }
}

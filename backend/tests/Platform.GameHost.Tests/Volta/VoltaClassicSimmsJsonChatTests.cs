using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// Volta 313's chat on the generation-B MINIGAME socket (docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V5): its frames as the page reads them
/// (subgames/vo/scripts/T755/VoChatController.ts:402-462), each line's stamp above the last one told — the page drops a line whose stamp is the
/// one before it (VCC:440-445) — and the room listened to on the host only while a zone listens (a bot asks whether it is heard).
/// The real socket: SocketGatewayTests.VoltaGenerationBChat.
/// </summary>
public sealed class VoltaClassicSimmsJsonChatTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_frames_are_the_ones_the_page_reads_a_tip_or_a_line_without_words_or_a_name_left_out()
    {
        LivestreamChatLine[] lines =
        [
            Line("Minh Tú", "Khách đang lên tay", Noon),
            new(null, VoltaClassicSimmsJsonChat.Game, LivestreamChatKind.Tip, "Minh Tú", null, 10_000, "Lan", Noon),
            Line("Minh Tú", "", Noon),
            Line("", "không tên", Noon),
            Line("anhgenb", "Nhà thắng nhé", Noon.AddMilliseconds(7)),
        ];
        var at = Noon.ToUnixTimeMilliseconds();

        // 1805 (VCC:404-409): cH, each line's mgs a string the page trims, c the number 0 (a player's line, VCC:449), tst in ms.
        Assert.Equal(
            $$"""[5,{"cmd":1805,"cH":[{"fu":"Minh Tú","mgs":"Khách đang lên tay","c":0,"tst":{{at}}},{"fu":"anhgenb","mgs":"Nhà thắng nhé","c":0,"tst":{{at + 7}}}]}]""",
            Unescaped(VoltaClassicSimmsJsonChatFrames.Box(lines)));
        Assert.Equal("""[5,{"cmd":1805,"cH":[]}]""", Unescaped(VoltaClassicSimmsJsonChatFrames.Box([])));

        // 1811 (VCC:412-414, 439-462), whatever stamp it is given.
        Assert.Equal(
            $$"""[5,{"fu":"anhgenb","mgs":"Nhà thắng nhé","c":0,"tst":{{at + 9}},"cmd":1811}]""",
            Unescaped(VoltaClassicSimmsJsonChatFrames.Told(lines[^1], at + 9)));

        // A refusal: the host's error frame, a popup of mgs (MiniGameNode.ts:943-967).
        Assert.Equal(
            """[5,{"cmd":1,"c":1811,"mgs":"Bạn không thể spam chat"}]""",
            Unescaped(VoltaClassicSimmsJsonChatFrames.Refused(VoltaClassicSimmsJsonChat.Chat, "Bạn không thể spam chat")));
    }

    [Fact]
    public void The_least_balance_s_words_are_the_room_s_rule_written_as_the_host_writes_it()
    {
        // formatMoneyNumberWithColom writes thousands with a comma (T639/StringUtil.ts:81-100).
        var least = VoltaClassicHosting.ChatRules.LeastBalance.ToString("#,0", CultureInfo.InvariantCulture);
        Assert.Equal("20,000", least);
        Assert.Equal(VoltaClassicSimmsJsonChat.NotEnoughMoneyWords, $"Số dư của bạn phải trên {least} để có thể chat");
    }

    [Fact]
    public void Each_line_is_stamped_once_above_the_last_and_every_zone_listening_is_told_it_in_order()
    {
        var chat = new CountingChat();
        var voltaChat = new VoltaClassicSimmsJsonChat(chat);
        var (one, oneZone) = Joined(voltaChat);
        var (two, twoZone) = Joined(voltaChat);
        Assert.Equal((1, 1, 2), (chat.Listens, chat.Listening, voltaChat.Listening));

        var at = Noon.ToUnixTimeMilliseconds();
        voltaChat.Heard(Line("Minh Tú", "Một", Noon));
        voltaChat.Heard(Line("Minh Tú", "Hai", Noon));
        voltaChat.Heard(Line("Minh Tú", "Ba", Noon.AddMilliseconds(-50)));
        voltaChat.Heard(Line("Minh Tú", "Bốn", Noon.AddMilliseconds(10)));
        voltaChat.Heard(new LivestreamChatLine(null, VoltaClassicSimmsJsonChat.Game, LivestreamChatKind.Tip, "Minh Tú", null, 10_000, "Lan", Noon));

        var told = Stamps(Take(one));
        Assert.Equal([("Một", at), ("Hai", at + 1), ("Ba", at + 2), ("Bốn", at + 10)], told);
        Assert.Equal(told, Stamps(Take(two)));
        Assert.Equal((1, 1), (oneZone.Turns, twoZone.Turns));

        // A zone that leaves is told nothing more; the last one to leave stops the host's listening, the next one to come starts it again.
        one.Dispose();
        voltaChat.Heard(Line("Minh Tú", "Năm", Noon));
        Assert.Empty(Take(one));
        Assert.Equal([("Năm", at + 11)], Stamps(Take(two)));
        Assert.Equal((1, 1), (chat.Listening, voltaChat.Listening));
        two.Dispose();
        two.Dispose();
        Assert.Equal((0, 0), (chat.Listening, voltaChat.Listening));
        var (three, _) = Joined(voltaChat);
        Assert.Equal((2, 1), (chat.Listens, chat.Listening));

        // The stamps go on from the host's last, past a zone's coming and going: the page keeps its last stamp while its box is closed.
        voltaChat.Heard(Line("Minh Tú", "Sáu", Noon));
        Assert.Equal([("Sáu", at + 12)], Stamps(Take(three)));
    }

    [Fact]
    public void A_line_waiting_that_the_history_holds_is_not_told_again_and_the_newest_lines_are_kept_past_the_most()
    {
        var voltaChat = new VoltaClassicSimmsJsonChat(new CountingChat());
        var (watch, _) = Joined(voltaChat);
        var first = Line("Minh Tú", "Một", Noon);
        var second = Line("anhgenb", "Hai", Noon.AddMilliseconds(1));
        voltaChat.Heard(first);
        voltaChat.Heard(second);
        watch.Told([Line("Minh Tú", "cũ", Noon.AddMinutes(-1)), first]);
        Assert.Equal(["Hai"], Stamps(Take(watch)).Select(line => line.Words));

        for (var i = 0; i < VoltaClassicSimmsJsonChatWatch.MaxWaitingLines + 3; i++)
        {
            voltaChat.Heard(Line("Minh Tú", $"dòng {i}", Noon.AddSeconds(i)));
        }

        var kept = Stamps(Take(watch)).Select(line => line.Words).ToList();
        Assert.Equal(VoltaClassicSimmsJsonChatWatch.MaxWaitingLines, kept.Count);
        Assert.Equal(("dòng 3", $"dòng {VoltaClassicSimmsJsonChatWatch.MaxWaitingLines + 2}"), (kept[0], kept[^1]));
    }

    private static LivestreamChatLine Line(string name, string text, DateTimeOffset at) =>
        new(null, VoltaClassicSimmsJsonChat.Game, LivestreamChatKind.Told, name, text, null, null, at);

    private static (VoltaClassicSimmsJsonChatWatch Watch, Zone Zone) Joined(VoltaClassicSimmsJsonChat voltaChat)
    {
        var zone = new Zone();
        return (voltaChat.Join(zone), zone);
    }

    private static Outgoing[] Take(VoltaClassicSimmsJsonChatWatch watch) => watch.TakeAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();

    private static List<(string Words, long Stamp)> Stamps(Outgoing[] frames) =>
        [.. frames.Select(frame => JsonNode.Parse(Encoding.UTF8.GetString(frame.Bytes))![1]!)
            .Select(body => (body["mgs"]!.GetValue<string>(), body["tst"]!.GetValue<long>()))];

    private static string Unescaped(JsonArray frame) => frame.ToJsonString(new System.Text.Json.JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>A zone of a JSON socket: what it watches, and how many turns were queued for it.</summary>
    private sealed class Zone : IZoneWatches
    {
        private readonly Dictionary<string, IZoneWatch> _watching = [];

        public int Turns { get; private set; }

        public WebSocketMessageType PushCodec => WebSocketMessageType.Text;

        public void Watch(IZoneWatch watch)
        {
            if (_watching.Remove(watch.Plugin, out var old))
            {
                old.Dispose();
            }

            _watching[watch.Plugin] = watch;
        }

        public void Unwatch(string plugin)
        {
            if (_watching.Remove(plugin, out var old))
            {
                old.Dispose();
            }
        }

        public bool IsWatching(string plugin) => _watching.ContainsKey(plugin);

        public IZoneWatch? Watching(string plugin) => _watching.GetValueOrDefault(plugin);

        public bool Waiting(IZoneWatch watch)
        {
            Turns++;
            return true;
        }
    }

    /// <summary>The core's chat as far as the host's listener of the room uses it: how often it was listened to, and how many listen now.</summary>
    private sealed class CountingChat : ILivestreamChat
    {
        public int Listens { get; private set; }

        public int Listening { get; private set; }

        public IDisposable Listen(short gameId, ILivestreamChatListener listener)
        {
            Assert.Equal(VoltaClassicSimmsJsonChat.Game, gameId);
            Listens++;
            Listening++;
            return new Stop(this);
        }

        public LivestreamChatRoom? RoomOf(short gameId) => null;

        public LivestreamChatRoom? RoomOfC5(string roomId) => null;

        public Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Tell(short gameId, string senderName, string text) => throw new NotSupportedException();

        public Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Wake()
        {
        }

        private sealed class Stop(CountingChat chat) : IDisposable
        {
            private bool _done;

            public void Dispose()
            {
                if (!_done)
                {
                    _done = true;
                    chat.Listening--;
                }
            }
        }
    }
}

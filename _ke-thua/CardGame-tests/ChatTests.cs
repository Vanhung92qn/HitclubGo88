using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Chat và emote trong bàn (PROTOCOL.md §5.3).
///
/// Chat trông vô hại nên dễ bị làm ẩu, nhưng nó là đường DUY NHẤT người chơi đẩy được
/// văn bản tự do của mình lên màn hình người khác — nên cũng là đường lạm dụng rẻ nhất:
/// spam, và ký tự điều khiển phá bố cục. Cả hai phải chặn ở SERVER, vì client là thứ
/// duy nhất kẻ phá không thèm dùng.
/// </summary>
public class ChatTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static async Task GuiAsync(WebSocket ws, object o) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o),
            WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> NhanDenKhiAsync(
        WebSocket ws, Func<JsonElement, bool> dk, int toiDa = 80)
    {
        var buf = new byte[64 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        for (var i = 0; i < toiDa; i++)
        {
            var n = await ws.ReceiveAsync(buf, cts.Token);
            if (n.Count == 0) continue;
            var m = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone();
            if (dk(m)) return m;
        }
        throw new TimeoutException("Không nhận được bản tin mong đợi");
    }

    /// <summary>Vét mọi bản tin tới trong <paramref name="ms"/> mili giây rồi thôi.</summary>
    private static async Task<List<JsonElement>> VetAsync(WebSocket ws, int ms)
    {
        var ra = new List<JsonElement>();
        var buf = new byte[64 * 1024];
        using var cts = new CancellationTokenSource(ms);
        try
        {
            while (true)
            {
                var n = await ws.ReceiveAsync(buf, cts.Token);
                if (n.Count == 0) continue;
                ra.Add(JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone());
            }
        }
        catch (OperationCanceledException) { }
        return ra;
    }

    private static bool LaCmd(JsonElement m, int c) =>
        m.TryGetProperty("c", out var x) && x.GetInt32() == c;

    private static async Task<(WebSocket Ws, long Rid, int Seat)> VaoBanAsync(
        FastHost host, long uid, string ten, long? rid = null)
    {
        var ws = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(ws, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{uid}:{ten}" } });

        if (rid is null)
        {
            await GuiAsync(ws, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        }
        else
        {
            await GuiAsync(ws, new { i = 2, t = (int)MsgType.JoinRoom, d = new { rid = rid.Value } });
        }

        var join = await NhanDenKhiAsync(ws, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        return (ws, join.GetProperty("d").GetProperty("rid").GetInt64(),
                    join.GetProperty("d").GetProperty("mySeat").GetInt32());
    }

    [Fact]
    public async Task Chat_toi_CA_BAN_ke_ca_chinh_nguoi_gui()
    {
        using var host = new FastHost();
        var (a, rid, gheA) = await VaoBanAsync(host, 200_156_100, "A");
        var (b, _, _) = await VaoBanAsync(host, 200_156_101, "B", rid);
        using var da = a;
        using var db = b;

        await GuiAsync(a, new
        {
            i = 9, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
            d = new { text = "bài đẹp quá" },
        });

        var oB = await NhanDenKhiAsync(b, m => LaCmd(m, Cmd.ChatMsg));
        Assert.Equal(gheA, oB.GetProperty("d").GetProperty("seat").GetInt32());
        Assert.Equal("bài đẹp quá", oB.GetProperty("d").GetProperty("text").GetString());

        // Người gửi CŨNG nhận: client không phải tự vẽ tin của mình rồi đoán xem
        // server có nhận được hay không.
        var oA = await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.ChatMsg));
        Assert.Equal("bài đẹp quá", oA.GetProperty("d").GetProperty("text").GetString());

        _out.WriteLine($"Ghế {gheA} chat → cả bàn nhận, kể cả người gửi");
    }

    [Fact]
    public async Task Ky_tu_dieu_khien_bi_LOC_SACH()
    {
        using var host = new FastHost();
        var (a, _, _) = await VaoBanAsync(host, 200_156_110, "A");
        using var da = a;

        // 30 dòng trống đủ đẩy hết tin của người khác ra khỏi khung chat —
        // chặn bằng ĐỘ DÀI không chặn được bằng SỐ DÒNG.
        var tho = "  xin\nchào\r\n\t" + new string('\n', 30) + "cả nhà  ";

        await GuiAsync(a, new
        {
            i = 9, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
            d = new { text = tho },
        });

        var tin = await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.ChatMsg));
        var text = tin.GetProperty("d").GetProperty("text").GetString();

        Assert.Equal("xinchàocả nhà", text);
        Assert.DoesNotContain('\n', text!);
        _out.WriteLine($"Lọc sạch ký tự điều khiển → [{text}]");
    }

    [Theory]
    [InlineData("")]
    [InlineData("      ")]
    [InlineData("\n\n\n")]
    public async Task Tin_RONG_bi_tu_choi(string text)
    {
        using var host = new FastHost();
        var (a, _, _) = await VaoBanAsync(host, 200_156_120 + text.Length, "A");
        using var da = a;

        await GuiAsync(a, new
        {
            i = 77, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
            d = new { text },
        });

        var res = await NhanDenKhiAsync(a, m => m.GetProperty("i").GetInt32() == 77);
        Assert.Equal((int)Err.BadMessage, res.GetProperty("e").GetInt32());
    }

    [Fact]
    public async Task Tin_QUA_DAI_bi_tu_choi()
    {
        using var host = new FastHost();
        var (a, _, _) = await VaoBanAsync(host, 200_156_130, "A");
        using var da = a;

        await GuiAsync(a, new
        {
            i = 78, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
            d = new { text = new string('x', 5_000) },
        });

        var res = await NhanDenKhiAsync(a, m => m.GetProperty("i").GetInt32() == 78);
        Assert.Equal((int)Err.BadMessage, res.GetProperty("e").GetInt32());
        _out.WriteLine("Tin 5.000 ký tự bị chặn — độ dài không phải thứ client tự giữ lấy");
    }

    [Fact]
    public async Task Spam_bi_HAN_NGACH_chan_lai()
    {
        using var host = new FastHost();
        var (a, rid, _) = await VaoBanAsync(host, 200_156_140, "A");
        var (b, _, _) = await VaoBanAsync(host, 200_156_141, "B", rid);
        using var da = a;
        using var db = b;

        // Gửi dồn 30 tin không nghỉ — đúng kiểu một script spam, không phải người gõ phím.
        for (var i = 0; i < 30; i++)
        {
            await GuiAsync(a, new
            {
                i = 100 + i, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
                d = new { text = $"spam {i}" },
            });
        }

        var thay = (await VetAsync(b, 1200)).Count(m => LaCmd(m, Cmd.ChatMsg));

        // Gáo chứa 6 lượt, nạp 1 lượt mỗi 1,5 giây: trong ~1,2 giây vét tin thì
        // nhiều nhất 6 lượt dồn sẵn + 1 lượt nạp thêm lọt qua.
        Assert.InRange(thay, 1, 8);
        _out.WriteLine($"Gửi dồn 30 tin → chỉ {thay} tin tới được bàn");
    }

    [Fact]
    public async Task Chat_khi_CHUA_VAO_BAN_bi_tu_choi()
    {
        using var host = new FastHost();
        using var c = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(c, new { i = 1, t = (int)MsgType.Login, d = new { token = "200156150:A" } });
        await NhanDenKhiAsync(c, m => m.GetProperty("t").GetInt32() == (int)MsgRes.Login);

        await GuiAsync(c, new
        {
            i = 5, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Chat,
            d = new { text = "alo" },
        });

        var res = await NhanDenKhiAsync(c, m => m.GetProperty("i").GetInt32() == 5);
        Assert.Equal((int)Err.NotInRoom, res.GetProperty("e").GetInt32());
    }

    [Fact]
    public async Task Emote_co_DICH_bay_toi_ca_ban()
    {
        using var host = new FastHost();
        var (a, rid, gheA) = await VaoBanAsync(host, 200_156_160, "A");
        var (b, _, gheB) = await VaoBanAsync(host, 200_156_161, "B", rid);
        using var da = a;
        using var db = b;

        await GuiAsync(a, new
        {
            i = 9, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Emote,
            d = new { id = 7, toSeat = gheB },
        });

        var tin = await NhanDenKhiAsync(b, m => LaCmd(m, Cmd.EmoteMsg));
        Assert.Equal(gheA, tin.GetProperty("d").GetProperty("fromSeat").GetInt32());
        Assert.Equal(gheB, tin.GetProperty("d").GetProperty("toSeat").GetInt32());
        Assert.Equal(7, tin.GetProperty("d").GetProperty("id").GetInt32());

        _out.WriteLine($"Emote #7: ghế {gheA} → ghế {gheB}, cả bàn thấy đường bay");
    }

    [Theory]
    [InlineData(-1, -1, (int)Err.BadMessage)]      // id âm
    [InlineData(9_999, -1, (int)Err.BadMessage)]   // id ngoài dải
    [InlineData(3, 99, (int)Err.BadMessage)]       // ghế đích ngoài bàn
    [InlineData(3, 6, (int)Err.InvalidAction)]     // ghế đích trống
    public async Task Emote_SAI_bi_tu_choi(int id, int toSeat, int loiMongDoi)
    {
        using var host = new FastHost();
        var (a, _, _) = await VaoBanAsync(host, 200_156_170 + id + toSeat, "A");
        using var da = a;

        await GuiAsync(a, new
        {
            i = 42, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Emote,
            d = new { id, toSeat },
        });

        var res = await NhanDenKhiAsync(a, m => m.GetProperty("i").GetInt32() == 42);
        Assert.Equal(loiMongDoi, res.GetProperty("e").GetInt32());
    }
}

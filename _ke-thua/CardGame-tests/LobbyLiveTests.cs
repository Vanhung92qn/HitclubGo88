using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Kiểm chứng hai thứ mà client BẮT BUỘC cần nhưng trước đây thiếu:
/// • <c>RESYNC</c> — nối lại mạng xong phải lấy lại được trạng thái bàn.
/// • Cập nhật sảnh trực tiếp — <c>SubscribedLobbies</c> từng được GHI mà không ai ĐỌC,
///   nên người đứng ngoài sảnh đăng ký rồi chẳng bao giờ nhận được gì.
/// </summary>
public class LobbyLiveTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static async Task GuiAsync(WebSocket ws, object o) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o),
            WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> NhanDenKhiAsync(
        WebSocket ws, Func<JsonElement, bool> dk, int toiDa = 60)
    {
        var buf = new byte[32 * 1024];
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

    private static bool LaCmd(JsonElement m, int c) =>
        m.TryGetProperty("c", out var x) && x.GetInt32() == c;

    [Fact]
    public async Task RESYNC_tra_lai_AY_NGUYEN_trang_thai_ban()
    {
        using var host = new FastHost();
        var ws = host.Server.CreateWebSocketClient();
        using var conn = await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(conn, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155300:người" } });
        await GuiAsync(conn, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        var join = await NhanDenKhiAsync(conn, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var rid = join.GetProperty("d").GetProperty("rid").GetInt64();
        var ghe = join.GetProperty("d").GetProperty("mySeat").GetInt32();

        // Giả lập vừa nối lại mạng: client mù, xin lại toàn bộ trạng thái.
        await GuiAsync(conn, new { i = 9, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Resync, d = new { } });

        var snap = await NhanDenKhiAsync(conn, m => LaCmd(m, Cmd.Snapshot));
        Assert.Equal(0, snap.GetProperty("e").GetInt32());

        var d = snap.GetProperty("d");
        Assert.Equal(rid, d.GetProperty("rid").GetInt64());
        Assert.Equal(ghe, d.GetProperty("mySeat").GetInt32());
        Assert.True(d.GetProperty("maxSeat").GetInt32() > 0);
        Assert.True(d.TryGetProperty("seats", out _));
        Assert.True(d.TryGetProperty("phase", out _));

        _out.WriteLine($"RESYNC trả đúng bàn {rid}, ghế {ghe}, pha {d.GetProperty("phase").GetString()}");
    }

    [Fact]
    public async Task RESYNC_khi_KHONG_o_trong_ban_thi_bao_loi_ro_rang()
    {
        using var host = new FastHost();
        var ws = host.Server.CreateWebSocketClient();
        using var conn = await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);

        await GuiAsync(conn, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155301:người" } });
        await NhanDenKhiAsync(conn, m => m.GetProperty("t").GetInt32() == (int)MsgRes.Login);

        await GuiAsync(conn, new { i = 5, t = (int)MsgType.RoomCmd, g = GameId.BaCay, c = Cmd.Resync, d = new { } });

        var res = await NhanDenKhiAsync(conn, m => m.TryGetProperty("i", out var i) && i.GetInt32() == 5);
        Assert.Equal((int)Err.NotInRoom, res.GetProperty("e").GetInt32());
        _out.WriteLine("RESYNC ngoài bàn → NotInRoom, không phải im lặng");
    }

    [Fact]
    public async Task Nguoi_dung_ngoai_sanh_NHAN_DUOC_cap_nhat_khi_ban_doi()
    {
        using var host = new FastHost();

        // A đứng ngoài sảnh, đăng ký theo dõi.
        var wsA = host.Server.CreateWebSocketClient();
        using var a = await wsA.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(a, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155310:người_xem" } });
        await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.Login);

        await GuiAsync(a, new { i = 2, t = (int)MsgType.ZoneCmd, g = GameId.BaCay, c = Cmd.RoomSub });
        await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.RoomSub));
        _out.WriteLine("A đã đăng ký theo dõi sảnh");

        // B vào bàn — sĩ số đổi, A phải được báo.
        var wsB = host.Server.CreateWebSocketClient();
        using var b = await wsB.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(b, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155311:người_chơi" } });
        await GuiAsync(b, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        // Bộ phát gom nhóm theo nhịp 1 giây nên phải chờ ít nhất một nhịp.
        var upd = await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.RoomUpd), toiDa: 80);

        var rooms = upd.GetProperty("d").GetProperty("rooms");
        Assert.True(rooms.GetArrayLength() > 0);

        var r = rooms[0];
        Assert.True(r.GetProperty("seats").GetInt32() > 0);
        Assert.True(r.GetProperty("maxSeat").GetInt32() > 0);
        _out.WriteLine($"A nhận ROOM_UPD: bàn {r.GetProperty("rid").GetInt64()} " +
                       $"{r.GetProperty("seats").GetInt32()}/{r.GetProperty("maxSeat").GetInt32()}");
    }

    [Fact]
    public async Task Bo_theo_doi_thi_NGUNG_nhan_cap_nhat_sanh()
    {
        using var host = new FastHost();

        var wsA = host.Server.CreateWebSocketClient();
        using var a = await wsA.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(a, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155320:người_xem" } });
        await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.Login);

        await GuiAsync(a, new { i = 2, t = (int)MsgType.ZoneCmd, g = GameId.BaCay, c = Cmd.RoomSub });
        await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.RoomSub));

        await GuiAsync(a, new { i = 3, t = (int)MsgType.ZoneCmd, g = GameId.BaCay, c = Cmd.RoomUnsub });
        var huy = await NhanDenKhiAsync(a, m => LaCmd(m, Cmd.RoomUnsub));
        Assert.Equal(0, huy.GetProperty("e").GetInt32());

        // Sau khi bỏ theo dõi, 2,5 giây (hơn 2 nhịp phát) không được nhận ROOM_UPD nào.
        var nhanDuoc = 0;
        var buf = new byte[16 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(2500));
        try
        {
            while (a.State == WebSocketState.Open)
            {
                var n = await a.ReceiveAsync(buf, cts.Token);
                if (n.Count == 0) continue;
                var m = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement;
                if (LaCmd(m, Cmd.RoomUpd) || LaCmd(m, Cmd.RoomGone)) nhanDuoc++;
            }
        }
        catch (OperationCanceledException) { }

        Assert.Equal(0, nhanDuoc);
        _out.WriteLine("Bỏ theo dõi → 2,5 giây không nhận thêm cập nhật sảnh nào");
    }
}

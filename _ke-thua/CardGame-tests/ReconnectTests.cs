using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using CardGame.Server.Table;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Ân hạn giữ ghế khi mất kết nối.
///
/// Không có nó thì rớt sóng 2 giây là mất bàn: người chơi quay lại thấy chỗ của mình đã
/// có người khác ngồi. Đây là trải nghiệm tệ nhất có thể, và cũng là thứ khiến lệnh
/// <c>RESYNC</c> trở nên vô nghĩa — resync mà ghế đã mất thì đồng bộ vào đâu.
/// </summary>
public class ReconnectTests(ITestOutputHelper output)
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
    public async Task Mat_ket_noi_thi_GIU_GHE_chu_khong_go_ngay()
    {
        using var host = new FastHost();
        var reg = host.Services.GetRequiredService<TableRegistry>();
        const long Uid = 200_155_400;

        var ws1 = host.Server.CreateWebSocketClient();
        var c1 = await ws1.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(c1, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{Uid}:người" } });
        await GuiAsync(c1, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        var join = await NhanDenKhiAsync(c1, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var rid = join.GetProperty("d").GetProperty("rid").GetInt64();
        var ghe = join.GetProperty("d").GetProperty("mySeat").GetInt32();

        // Đứt phũ như mất sóng thật, không LEAVE_ROOM tử tế.
        c1.Abort();
        c1.Dispose();
        await Task.Delay(600);

        Assert.True(reg.TryGet(rid, out var ban), "Bàn phải còn tồn tại");
        var s = ban.SeatOf(Uid);

        Assert.NotNull(s);                       // ghế VẪN còn
        Assert.True(s!.DangVang, "Ghế phải ở trạng thái VẮNG");
        Assert.Null(s.Conn);                     // nhưng không còn socket
        _out.WriteLine($"Đứt kết nối → ghế {ghe} giữ nguyên ở trạng thái VẮNG");
    }

    [Fact]
    public async Task Noi_lai_thi_ve_DUNG_GHE_CU_va_nhan_anh_chup()
    {
        using var host = new FastHost();
        const long Uid = 200_155_401;

        var ws1 = host.Server.CreateWebSocketClient();
        var c1 = await ws1.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(c1, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{Uid}:người" } });
        await GuiAsync(c1, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        var join1 = await NhanDenKhiAsync(c1, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var ridCu = join1.GetProperty("d").GetProperty("rid").GetInt64();
        var gheCu = join1.GetProperty("d").GetProperty("mySeat").GetInt32();
        _out.WriteLine($"Lần đầu: bàn {ridCu}, ghế {gheCu}");

        c1.Abort();
        c1.Dispose();
        await Task.Delay(400);

        // Nối lại bằng kết nối MỚI, cùng tài khoản.
        var ws2 = host.Server.CreateWebSocketClient();
        using var c2 = await ws2.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(c2, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{Uid}:người" } });

        // Server tự đẩy ảnh chụp bàn cũ ngay sau phản hồi đăng nhập — client KHÔNG phải
        // tự biết mình đang dở ván nào.
        var veCho = await NhanDenKhiAsync(c2, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        Assert.Equal(ridCu, veCho.GetProperty("d").GetProperty("rid").GetInt64());
        Assert.Equal(gheCu, veCho.GetProperty("d").GetProperty("mySeat").GetInt32());
        _out.WriteLine($"Nối lại: về ĐÚNG bàn {ridCu}, ĐÚNG ghế {gheCu} — không phải xếp chỗ mới");
    }

    [Fact]
    public async Task Ca_ban_duoc_bao_ghe_do_dang_VANG_chu_khong_phai_da_roi()
    {
        using var host = new FastHost();

        // A và B cùng bàn.
        var wsA = host.Server.CreateWebSocketClient();
        var a = await wsA.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(a, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155410:A" } });
        await GuiAsync(a, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        var joinA = await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var rid = joinA.GetProperty("d").GetProperty("rid").GetInt64();

        var wsB = host.Server.CreateWebSocketClient();
        using var b = await wsB.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(b, new { i = 1, t = (int)MsgType.Login, d = new { token = "200155411:B" } });
        await GuiAsync(b, new { i = 2, t = (int)MsgType.JoinRoom, d = new { rid } });
        await NhanDenKhiAsync(b, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        a.Abort();
        a.Dispose();

        // B phải nhận tin, và lý do phải là "away" chứ không phải "left" —
        // client vẽ ghế mờ đi thay vì xoá hẳn, để người chơi biết đối thủ đang rớt mạng
        // chứ không tưởng họ đang nghĩ lâu.
        var tin = await NhanDenKhiAsync(b, m => LaCmd(m, Cmd.PlayerLeft), toiDa: 80);
        Assert.Equal("away", tin.GetProperty("d").GetProperty("reason").GetString());
        _out.WriteLine("Cả bàn được báo reason=\"away\" — phân biệt rõ với rời bàn thật");
    }

    [Fact]
    public async Task Roi_ban_TU_TE_thi_go_ghe_NGAY_khong_giu_an_han()
    {
        using var host = new FastHost();
        var reg = host.Services.GetRequiredService<TableRegistry>();
        const long Uid = 200_155_420;

        var ws = host.Server.CreateWebSocketClient();
        using var c = await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(c, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{Uid}:người" } });
        await GuiAsync(c, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        var join = await NhanDenKhiAsync(c, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var rid = join.GetProperty("d").GetProperty("rid").GetInt64();

        // Chủ động rời: đây là ý định rõ ràng, KHÔNG phải sự cố mạng ⇒ không giữ ghế.
        await GuiAsync(c, new { i = 3, t = (int)MsgType.LeaveRoom });
        await NhanDenKhiAsync(c, m => m.GetProperty("t").GetInt32() == (int)MsgRes.LeaveRoom);
        await Task.Delay(200);

        if (reg.TryGet(rid, out var ban))
        {
            Assert.Null(ban.SeatOf(Uid));
            _out.WriteLine("Rời bàn tử tế → ghế được gỡ NGAY, không ân hạn");
        }
        else
        {
            _out.WriteLine("Bàn đã bị dọn vì rỗng — cũng đúng");
        }
    }
}

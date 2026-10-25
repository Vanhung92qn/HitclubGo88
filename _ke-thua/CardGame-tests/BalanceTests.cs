using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Games.BaCay.State;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Đẩy số dư về client (<see cref="Cmd.Balance"/>, PROTOCOL.md §5.1).
///
/// Trước khi có nó, client chỉ biết số dư đúng vào đúng hai lúc: khi vào bàn và khi RESYNC.
/// Giữa chừng nó phải TỰ CỘNG TRỪ lấy theo bản tin SETTLE — và con số tự tính ấy trôi dần
/// khỏi sự thật sau mỗi ván lỗi, mỗi lần mất gói, mỗi lần làm tròn phế khác server.
/// Người chơi nhìn thấy một số, ví thật là một số khác.
/// </summary>
public class BalanceTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static readonly BaCayTableOptions Fast = new()
    {
        Confirm = TimeSpan.FromMilliseconds(1),
        Dealing = TimeSpan.FromMilliseconds(1),
        Flipping = TimeSpan.FromMilliseconds(1),
        Showdown = TimeSpan.FromMilliseconds(1),
        Extratime = TimeSpan.FromMilliseconds(1),
        Settling = TimeSpan.FromMilliseconds(1),
        WakeDelay = TimeSpan.FromMilliseconds(1),
    };

    private static BaCayTable NewTable() => new(
        rid: 1, bet: 1000, maxSeat: 9, Fast,
        [
            new ConfirmPhase(), new DealingPhase(), new FlippingPhase(),
            new ShowdownPhase(), new ExtratimePhase(), new SettlingPhase(),
        ],
        _ => { },
        NullLogger.Instance);

    // ── Cái bẫy thật sự: ghi số dư lên nhầm người ──────────────────────────

    [Fact]
    public void Tra_ghe_theo_TAI_KHOAN_chu_khong_theo_SO_GHE()
    {
        var t = NewTable();

        // An ngồi ghế 0, rồi rời. Bình vào sau và nhận ĐÚNG cái ghế 0 đó.
        t.TrySit(200_157_001, "An", null, 5_000_000);
        t.Leave(200_157_001);
        t.TrySit(200_157_002, "Bình", null, 9_000_000);

        Assert.Equal(0, t.SeatOf(200_157_002)!.Index);

        // 🔴 Giờ mới tới lượt ví trả lời cho lệnh ghi sổ CỦA AN — chậm vài chục mili giây
        // vì phải đi một vòng SQL. Nếu dán theo SỐ GHẾ thì số dư của An đè lên ví của Bình.
        t.CapNhatSoDu(200_157_001, soDu: 1, delta: -4_999_999);

        Assert.Equal(9_000_000, t.SeatOf(200_157_002)!.Balance);
        _out.WriteLine("Ghi sổ của người CŨ về muộn → không đụng được vào ví người MỚI cùng ghế");
    }

    [Fact]
    public void Nguoi_da_roi_han_thi_BO_QUA_chu_khong_nem_loi()
    {
        var t = NewTable();
        t.TrySit(200_157_010, "An", null, 5_000_000);
        t.Leave(200_157_010);

        // Ví của họ trong DB đã đúng rồi, chỉ là không còn ghế nào để hiển thị.
        // Ném lỗi ở đây sẽ giết cả vòng ghi sổ và những người CÒN NGỒI mất tiền oan.
        t.CapNhatSoDu(200_157_010, soDu: 4_000_000, delta: -1_000_000);
        t.CapNhatSoDu(accountId: 999_999_999, soDu: 1, delta: 1);
    }

    [Fact]
    public void Ghi_so_du_moi_vao_dung_ghe()
    {
        var t = NewTable();
        t.TrySit(200_157_020, "An", null, 5_000_000);
        t.TrySit(200_157_021, "Bình", null, 5_000_000);

        t.CapNhatSoDu(200_157_021, soDu: 4_000_000, delta: -1_000_000);

        Assert.Equal(5_000_000, t.SeatOf(200_157_020)!.Balance);
        Assert.Equal(4_000_000, t.SeatOf(200_157_021)!.Balance);
    }

    // ── Qua dây thật ───────────────────────────────────────────────────────

    private static async Task GuiAsync(WebSocket ws, object o) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o),
            WebSocketMessageType.Text, true, CancellationToken.None);

    [Fact]
    public async Task Choi_that_thi_so_du_va_delta_LUON_KHOP_NHAU()
    {
        using var host = new FastHost();

        // Cào Rùa không có lệnh đặt cược: chỉ cần ngồi vào bàn là tiền tự chảy khi chia tiền.
        // Cần HAI người thật để ván chạy được (một mình thì không có ai để ăn tiền).
        using var b = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(b, new { i = 1, t = (int)MsgType.Login, d = new { token = "200157090:B" } });
        await GuiAsync(b, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });

        var rid = await DocRidAsync(b);

        using var c = await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
        await GuiAsync(c, new { i = 1, t = (int)MsgType.Login, d = new { token = "200157100:C" } });
        await GuiAsync(c, new { i = 2, t = (int)MsgType.JoinRoom, d = new { rid } });

        var buf = new byte[64 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var gheToi = -1;
        long soDuHienTai = 0;
        var soLanNhan = 0;

        try
        {
            while (true)
            {
                var n = await c.ReceiveAsync(buf, cts.Token);
                if (n.Count == 0) continue;
                var m = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement;

                // Ảnh chụp lúc vào bàn — mốc khởi đầu của chuỗi.
                if (gheToi < 0 && m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom
                    && m.TryGetProperty("d", out var dj) && dj.TryGetProperty("mySeat", out var ms))
                {
                    gheToi = ms.GetInt32();
                    soDuHienTai = dj.GetProperty("seats").EnumerateArray()
                        .First(s => s.GetProperty("seat").GetInt32() == gheToi)
                        .GetProperty("balance").GetInt64();
                    continue;
                }

                if (gheToi < 0 || !m.TryGetProperty("c", out var cEl)) continue;
                if (cEl.GetInt32() != Cmd.Balance) continue;

                var d = m.GetProperty("d");
                if (d.GetProperty("seat").GetInt32() != gheToi) continue;

                var soDuMoi = d.GetProperty("balance").GetInt64();
                var delta = d.GetProperty("delta").GetInt64();

                // 🔴 Đây là lời hứa của bản tin này: con số TUYỆT ĐỐI và phần CHÊNH LỆCH
                // phải kể cùng một câu chuyện. Lệch nhau thì client tin cái nào cũng sai,
                // và không có cách nào tự phát hiện ra.
                Assert.Equal(soDuHienTai + delta, soDuMoi);
                Assert.NotEqual(0, delta);   // Cào Rùa không có ván hoà tiền: thắng hoặc thua

                soDuHienTai = soDuMoi;
                soLanNhan++;
            }
        }
        catch (OperationCanceledException) { }

        Assert.True(soLanNhan > 0, "Không nhận được bản tin BALANCE nào — client vẫn phải tự đoán số dư");
        _out.WriteLine($"Ghế {gheToi}: {soLanNhan} lần đẩy số dư, chuỗi absolute/delta khớp hết, chốt {soDuHienTai:N0}");
    }

    private static async Task<long> DocRidAsync(WebSocket ws)
    {
        var buf = new byte[64 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        for (var i = 0; i < 60; i++)
        {
            var n = await ws.ReceiveAsync(buf, cts.Token);
            if (n.Count == 0) continue;
            var m = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement;
            if (m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom)
            {
                return m.GetProperty("d").GetProperty("rid").GetInt64();
            }
        }
        throw new TimeoutException("Không vào được bàn");
    }
}

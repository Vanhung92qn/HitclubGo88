using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using CardGame.Contracts;
using CardGame.Server.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Vòng đời kết nối. Bộ test này sinh ra từ một lỗi THẬT đã tái hiện 200/200 lần:
/// client đóng WebSocket tử tế thì server treo vĩnh viễn ở <c>await pump</c>,
/// <c>CloseAsync</c> hết giờ sau 15 giây và kết nối nằm lại ESTABLISHED.
///
/// Nguyên nhân là một vòng chờ ba bên: vòng bơm chờ bản tin mới ở <c>ReadAllAsync</c>,
/// hàng đợi thì chưa ai đóng, còn thẻ huỷ chỉ được bật trong <c>DisposeAsync</c> —
/// mà <c>DisposeAsync</c> lại chạy SAU vòng bơm.
/// </summary>
public class ConnectionLifecycleTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Dựng một cặp WebSocket nối với nhau qua TCP loopback.</summary>
    private static async Task<(WebSocket Server, WebSocket Client, IDisposable Cleanup)> CapWebSocketAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var cong = ((IPEndPoint)listener.LocalEndpoint).Port;

        var clientTcp = new TcpClient();
        var noiTask = clientTcp.ConnectAsync(IPAddress.Loopback, cong);
        var serverTcp = await listener.AcceptTcpClientAsync();
        await noiTask;
        listener.Stop();

        var serverWs = WebSocket.CreateFromStream(
            serverTcp.GetStream(), isServer: true, subProtocol: null, TimeSpan.FromSeconds(30));
        var clientWs = WebSocket.CreateFromStream(
            clientTcp.GetStream(), isServer: false, subProtocol: null, TimeSpan.FromSeconds(30));

        return (serverWs, clientWs, new Cleanup(() =>
        {
            serverTcp.Dispose();
            clientTcp.Dispose();
        }));
    }

    private sealed class Cleanup(Action hanhDong) : IDisposable
    {
        public void Dispose() => hanhDong();
    }

    [Fact]
    public async Task StopSending_phai_ket_thuc_vong_bom_NGAY_khong_treo()
    {
        var (serverWs, _, cleanup) = await CapWebSocketAsync();
        using var _c = cleanup;

        await using var conn = new Connection(serverWs, NullLogger.Instance);
        var pump = conn.PumpAsync(CancellationToken.None);

        // Vòng bơm đang chờ bản tin mới — đúng trạng thái gây treo trước đây.
        Assert.False(pump.IsCompleted);

        conn.StopSending();

        // Trước khi vá: treo vĩnh viễn, CloseAsync hết giờ sau 15 giây.
        var xong = await Task.WhenAny(pump, Task.Delay(TimeSpan.FromSeconds(3)));

        Assert.Same(pump, xong);
        _out.WriteLine("Vòng bơm kết thúc ngay sau StopSending — không còn treo.");
    }

    [Fact]
    public async Task Dong_ket_noi_tu_te_phai_xong_duoi_mot_giay()
    {
        var (serverWs, clientWs, cleanup) = await CapWebSocketAsync();
        using var _c = cleanup;

        await using var conn = new Connection(serverWs, NullLogger.Instance);
        var pump = conn.PumpAsync(CancellationToken.None);

        // Bơm vài bản tin để đệm gửi được dùng thật, giống phiên chơi bình thường.
        for (var i = 0; i < 5; i++) conn.Send(Envelope.Ok(i, (int)MsgRes.Pong));

        // Client đóng TỬ TẾ — đúng kịch bản đã tái hiện lỗi 200/200 lần.
        await clientWs.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);

        var env = await conn.ReceiveAsync(CancellationToken.None);
        Assert.Null(env);   // nhận null = client đã đóng

        var dongHo = System.Diagnostics.Stopwatch.StartNew();
        conn.StopSending();
        await pump.WaitAsync(TimeSpan.FromSeconds(3));
        dongHo.Stop();

        _out.WriteLine($"Đóng sạch trong {dongHo.ElapsedMilliseconds} ms");
        Assert.True(dongHo.ElapsedMilliseconds < 1000,
            $"Đóng kết nối mất {dongHo.ElapsedMilliseconds} ms — phải dưới 1 giây");
    }

    [Fact]
    public async Task Hai_muoi_ket_noi_dong_cung_luc_deu_phai_sach()
    {
        // Lỗi cũ tái hiện 200/200 lần; ở đây dùng 20 cho test chạy nhanh nhưng vẫn bắt được
        // hồi quy — nếu vòng chờ ba bên quay lại thì cả 20 cùng treo.
        var viec = Enumerable.Range(0, 20).Select(async _ =>
        {
            var (serverWs, clientWs, cleanup) = await CapWebSocketAsync();
            using var _c = cleanup;

            await using var conn = new Connection(serverWs, NullLogger.Instance);
            var pump = conn.PumpAsync(CancellationToken.None);
            conn.Send(Envelope.Ok(1, (int)MsgRes.Pong));

            await clientWs.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            await conn.ReceiveAsync(CancellationToken.None);

            conn.StopSending();
            await pump.WaitAsync(TimeSpan.FromSeconds(5));
            return true;
        });

        var kq = await Task.WhenAll(viec);
        Assert.All(kq, Assert.True);
        _out.WriteLine($"{kq.Length}/{kq.Length} kết nối đóng sạch, không cái nào treo.");
    }
}

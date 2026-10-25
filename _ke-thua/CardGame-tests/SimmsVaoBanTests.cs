using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Server.Simms;
using CardGame.Server.Wallet;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>Host test cho đường Simms — chọn được họ game, ví giả, không cần Redis/SQL.</summary>
internal sealed class SimmsHost(string khoaGame) : WebApplicationFactory<Program>
{
    public ViGia Vi { get; } = new();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("Game", khoaGame);
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IWallet>();
            s.AddSingleton<IWallet>(Vi);
            s.RemoveAll<CardGame.Server.Auth.ITokenValidator>();
            s.AddSingleton<CardGame.Server.Auth.ITokenValidator>(new ViKiemTokenGia());
        });
    }
}

/// <summary>
/// ĐƯỜNG SIMMS VÀO BÀN, ĐI THẬT TỪ ĐẦU TỚI CUỐI — cho CẢ BỐN game.
///
/// ── VÌ SAO CÓ TỆP NÀY ───────────────────────────────────────────────────────────────────
/// Ngày 2026-09-23 người chơi báo: Liêng và TLMN "ấn vào bàn thì quay vòng mãi, không vào
/// được". Bộ kiểm lúc đó có 281 bài và XANH HẾT. Nó xanh vì bài đầu–cuối duy nhất
/// (<c>EndToEndTests</c>) đi giao thức phong bì CŨ ở tuyến <c>/ws</c>, trong khi client Go88
/// đi giao thức Simms ở tuyến <c>/websocket</c>. Cả tuyến Simms chưa có một bài đầu–cuối nào.
///
/// Lỗi thật nằm ở chỗ không ai ngờ: gói <c>202</c> KHÔNG TUẦN TỰ HOÁ ĐƯỢC (cặp ô
/// <c>MMBI</c>/<c>mMBI</c> chỉ khác một chữ hoa), nên nó chết ngay trong vòng bơm và giết luôn
/// kết nối. Không lỗi trên màn hình, không popup — chỉ có vòng xoay.
///
/// 🔴 BÀI HỌC ĐÓNG ĐINH: bộ kiểm xanh chỉ chứng minh thứ ĐƯỢC KIỂM là đúng. Tuyến nào không có
/// bài đi thật thì hỏng bao lâu cũng không ai biết. Tệp này đi đúng tuyến người chơi đi, và đi
/// cho MỌI game trong bảng khai — game thứ mười cắm vào là tự có lưới, không phải nhớ gì thêm.
/// </summary>
public class SimmsVaoBanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Mọi họ game đang khai — thêm game mới vào <see cref="HoGame.TatCa"/> là tự có mặt.</summary>
    public static TheoryData<string> MoiHoGame()
    {
        var d = new TheoryData<string>();
        foreach (var h in HoGame.TatCa) d.Add(h.Khoa);
        return d;
    }

    private static async Task<WebSocket> NoiAsync(SimmsHost host) =>
        await host.Server.CreateWebSocketClient()
            .ConnectAsync(new Uri(host.Server.BaseAddress, "/websocket"), CancellationToken.None);

    /// <summary>Khung Simms là MẢNG theo vị trí: <c>[type, zone, target, data]</c>.</summary>
    private static async Task GuiAsync(WebSocket ws, params object?[] o) =>
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o),
            WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>
    /// Nhận cho tới khi gặp gói mang <c>cmd</c> mong đợi.
    ///
    /// 🔴 Kết nối ĐỨT phải báo là đứt, không được lặng lẽ hết giờ: đúng triệu chứng của lỗi
    /// 2026-09-23 là socket chết giữa chừng, và một bài kiểm chỉ nói "hết giờ" sẽ khiến người
    /// sau đi tìm sai hướng.
    /// </summary>
    private async Task<JsonElement> ChoCmdAsync(WebSocket ws, int cmdCan, int toiDa = 40)
    {
        var buf = new byte[64 * 1024];
        var thay = new List<int>();

        for (var i = 0; i < toiDa; i++)
        {
            using var hetGio = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            WebSocketReceiveResult n;
            try
            {
                n = await ws.ReceiveAsync(buf, hetGio.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException(
                    $"Chờ cmd {cmdCan} quá 10 giây. Đã nhận: [{string.Join(", ", thay)}]");
            }

            if (n.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException(
                    $"🔴 SERVER ĐÓNG KẾT NỐI khi đang chờ cmd {cmdCan} — đúng triệu chứng " +
                    $"'vào bàn quay vòng mãi'. Đã nhận trước đó: [{string.Join(", ", thay)}]");
            }

            var el = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone();
            var goi = TimGoi(el);
            if (goi is null) continue;

            var cmd = goi.Value.TryGetProperty("cmd", out var c) ? c.GetInt32() : 0;
            thay.Add(cmd);
            if (cmd == cmdCan) return goi.Value;
        }

        throw new TimeoutException($"Không thấy cmd {cmdCan} sau {toiDa} khung. Đã nhận: [{string.Join(", ", thay)}]");
    }

    /// <summary>
    /// Chờ khung đáp dạng MẢNG PHẲNG <c>[type, ok, …]</c> — đăng nhập trả <c>[1, ok, …]</c>,
    /// vào bàn trả <c>[3, ok, …]</c>. Đây KHÔNG phải dạng <c>[5, {cmd}]</c> của sự kiện đẩy;
    /// lẫn hai dạng là bài kiểm chờ mãi một thứ không bao giờ tới.
    /// </summary>
    private async Task<JsonElement> ChoDapAsync(WebSocket ws, int loai, int toiDa = 40)
    {
        var buf = new byte[64 * 1024];
        var thay = new List<string>();

        for (var i = 0; i < toiDa; i++)
        {
            using var hetGio = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            WebSocketReceiveResult n;
            try { n = await ws.ReceiveAsync(buf, hetGio.Token); }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"Chờ khung đáp loại {loai} quá 10 giây. Đã nhận: [{string.Join(", ", thay)}]");
            }

            if (n.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException(
                    $"🔴 SERVER ĐÓNG KẾT NỐI khi đang chờ khung đáp loại {loai}. Đã nhận: [{string.Join(", ", thay)}]");

            var el = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone();
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() == 0) continue;

            var t0 = el[0];
            var loaiKhung = t0.ValueKind == JsonValueKind.Number ? t0.GetInt32() : -1;
            thay.Add(loaiKhung == 5 && TimGoi(el) is { } g && g.TryGetProperty("cmd", out var c)
                ? $"5/cmd{c.GetInt32()}" : loaiKhung.ToString());

            if (loaiKhung == loai) return el;
        }

        throw new TimeoutException($"Không thấy khung đáp loại {loai}. Đã nhận: [{string.Join(", ", thay)}]");
    }

    /// <summary>Khung ra cũng là mảng theo vị trí; phần thân là ô CUỐI, và chỉ khi nó là object.</summary>
    private static JsonElement? TimGoi(JsonElement khung)
    {
        if (khung.ValueKind != JsonValueKind.Array || khung.GetArrayLength() == 0) return null;
        var cuoi = khung[khung.GetArrayLength() - 1];
        return cuoi.ValueKind == JsonValueKind.Object ? cuoi : null;
    }

    /// <summary>
    /// 🔴 BÀI CHÍNH — tái hiện đúng thao tác người chơi: đăng nhập → xin danh sách bàn →
    /// ấn vào bàn đầu tiên → PHẢI nhận được ảnh chụp bàn (<c>cmd 202</c>).
    ///
    /// Đây chính là bài mà nếu có từ trước thì lỗi 2026-09-23 không bao giờ ra tới người chơi.
    /// </summary>
    [Theory]
    [MemberData(nameof(MoiHoGame))]
    public async Task Vao_ban_phai_nhan_duoc_anh_chup_ban_202(string khoaGame)
    {
        var ho = HoGame.Tra(khoaGame);
        using var host = new SimmsHost(khoaGame);
        using var ws = await NoiAsync(host);

        // 1. Đăng nhập. ViKiemTokenGia nhận token dạng "uid:nick".
        await GuiAsync(ws, 1, "Simms", string.Empty, new { accessToken = "200154259:nguoi_mot" });
        var dn = await ChoDapAsync(ws, 1);          // [1, ok, code, sessionId, zone, msg]
        Assert.True(dn[1].GetBoolean(), $"{khoaGame}: đăng nhập bị từ chối — {dn[dn.GetArrayLength() - 1]}");

        // 2. Xin danh sách bàn — đúng như client làm khi mở sảnh.
        await GuiAsync(ws, 6, "Simms", "1", new { cmd = 300 });
        var sanh = await ChoCmdAsync(ws, 300);

        var ds = sanh.GetProperty("rs");
        Assert.True(ds.GetArrayLength() > 0, $"{khoaGame}: sảnh không có bàn nào");
        var rid = ds[0].GetProperty("rid").GetInt64();

        // 3. Ấn vào bàn.
        await GuiAsync(ws, 3, "Simms", rid.ToString(), string.Empty);
        var dap = await ChoDapAsync(ws, 3);         // [3, ok, code, -1, msg]
        Assert.True(dap[1].GetBoolean(), $"{khoaGame}: vào bàn bị từ chối — {dap[dap.GetArrayLength() - 1]}");

        // 4. 🔴 ĐIỀU PHẢI XẢY RA. Trước bản vá, chính khung này giết kết nối.
        var anh = await ChoCmdAsync(ws, 202);

        Assert.True(anh.TryGetProperty("MMBI", out _), $"{khoaGame}: gói 202 thiếu ô MMBI");
        Assert.True(anh.TryGetProperty("mMBI", out _), $"{khoaGame}: gói 202 thiếu ô mMBI");
        Assert.True(anh.TryGetProperty("ps", out var ps), $"{khoaGame}: gói 202 thiếu ps[]");
        Assert.True(ps.GetArrayLength() >= 1, $"{khoaGame}: vào bàn rồi mà ps[] không có ai");

        _out.WriteLine($"  {ho.Khoa,-9} rid={rid} → 202 có đủ MMBI/mMBI, ps[]={ps.GetArrayLength()}");
    }

    /// <summary>
    /// Kết nối phải còn SỐNG sau khi vào bàn.
    ///
    /// Vì sao tách riêng: bài trên có thể xanh ngay cả khi kết nối chết ngay sau gói 202 — mà
    /// đó lại đúng là hình dạng của lỗi cũ (một khung hỏng giết cả vòng bơm, các khung sau
    /// không bao giờ ra). Ping–pong sau khi vào bàn là phép thử rẻ nhất chứng minh vòng bơm
    /// vẫn quay.
    /// </summary>
    [Theory]
    [MemberData(nameof(MoiHoGame))]
    public async Task Vao_ban_xong_ket_noi_phai_con_song(string khoaGame)
    {
        using var host = new SimmsHost(khoaGame);
        using var ws = await NoiAsync(host);

        await GuiAsync(ws, 1, "Simms", string.Empty, new { accessToken = "200154260:nguoi_hai" });
        Assert.True((await ChoDapAsync(ws, 1))[1].GetBoolean(), $"{khoaGame}: đăng nhập bị từ chối");

        await GuiAsync(ws, 6, "Simms", "1", new { cmd = 300 });
        var sanh = await ChoCmdAsync(ws, 300);
        var rid = sanh.GetProperty("rs")[0].GetProperty("rid").GetInt64();

        await GuiAsync(ws, 3, "Simms", rid.ToString(), string.Empty);
        Assert.True((await ChoDapAsync(ws, 3))[1].GetBoolean(), $"{khoaGame}: vào bàn bị từ chối");
        await ChoCmdAsync(ws, 202);

        // Vòng bơm còn quay thì ping phải có pong.
        await GuiAsync(ws, 7, "Simms", "1", 12345);

        var buf = new byte[16 * 1024];
        using var hetGio = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var n = await ws.ReceiveAsync(buf, hetGio.Token);

        Assert.NotEqual(WebSocketMessageType.Close, n.MessageType);
        Assert.Equal(WebSocketState.Open, ws.State);
        _out.WriteLine($"  {khoaGame,-9} vào bàn xong, socket vẫn Open và còn trả lời");
    }
}

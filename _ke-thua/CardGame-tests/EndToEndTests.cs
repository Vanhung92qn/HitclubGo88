using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Wallet;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Ví giả: giữ số dư trong bộ nhớ, không chạm SQL.
/// Test phải chạy được trên máy không có SQL Server — và phải chạy nhanh.
/// </summary>
internal sealed class ViGia : IWallet
{
    private readonly Dictionary<long, long> _soDu = [];
    public long MacDinh { get; init; } = 10_000_000;

    public List<(long Acc, long Amount, string Desc)> NhatKy { get; } = [];

    private long Lay(long acc) => _soDu.TryGetValue(acc, out var v) ? v : MacDinh;

    /// <summary>Đọc số dư — để bài kiểm soi được bất biến tiền mà không phải mò vào trong.</summary>
    public long SoDuCua(long acc) { lock (_soDu) return Lay(acc); }

    /// <summary>Dấu chống trùng — ví giả của test cũng phải có, xem lý do ở DevWallet.</summary>
    private readonly HashSet<string> _daGhi = [];

    public Task<WalletResult> ExchangeAsync(int gameId, long accountId, string username,
        long amount, string description, long gameSessionId, int serviceId, CancellationToken ct,
        string? maBanTin = null)
    {
        lock (_soDu)
        {
            if (maBanTin is not null && !_daGhi.Add(maBanTin))
                return Task.FromResult(new WalletResult(1, Lay(accountId)));

            var moi = Lay(accountId) + amount;
            if (moi < 0) return Task.FromResult(new WalletResult(-520, Lay(accountId)));
            _soDu[accountId] = moi;
            NhatKy.Add((accountId, amount, description));
            return Task.FromResult(new WalletResult(0, moi));
        }
    }

    public Task<long> GetBalanceAsync(int gameId, long accountId, CancellationToken ct)
    {
        lock (_soDu) return Task.FromResult(Lay(accountId));
    }

    public Task<long> GetTableBalanceAsync(int gameId, long accountId, long roomId, CancellationToken ct)
    {
        if (!CardGame.Server.Wallet.SqlWallet.CoViBan(gameId))
            return GetBalanceAsync(gameId, accountId, ct);
        lock (_soDu) return Task.FromResult(_chip.TryGetValue((accountId, roomId), out var c) ? c : 0L);
    }

    // ── Ví bàn ────────────────────────────────────────────────────────────────────────────
    // Giữ đủ ba bất biến của SP thật: nguyên tử, chip không âm, chống trùng theo mã bản tin.
    // Dùng chung ổ khoá `_soDu` để một lượt mua chip (đụng CẢ ví lẫn chip) là nguyên tử thật.

    private readonly Dictionary<(long Acc, long Rid), long> _chip = [];

    /// <summary>Soi chip từ ngoài — để bài kiểm khẳng định được "không còn đồng nào kẹt".</summary>
    public long ChipCua(long acc, long rid)
    {
        lock (_soDu) return _chip.TryGetValue((acc, rid), out var c) ? c : 0L;
    }

    /// <summary>Tổng chip đang nằm trên MỌI bàn — vế thứ hai của bất biến bảo toàn tiền.</summary>
    public long TongChip { get { lock (_soDu) return _chip.Values.Sum(); } }

    public Task<ChipResult> MuaChipAsync(
        int gameId, long accountId, long roomId, long soTien, string maBanTin, CancellationToken ct)
    {
        lock (_soDu)
        {
            var chip = _chip.TryGetValue((accountId, roomId), out var c) ? c : 0L;
            if (!_daGhi.Add(maBanTin)) return Task.FromResult(new ChipResult(1, chip, Lay(accountId)));
            if (soTien <= 0 || Lay(accountId) < soTien)
                return Task.FromResult(new ChipResult(-520, chip, Lay(accountId)));

            _soDu[accountId] = Lay(accountId) - soTien;
            _chip[(accountId, roomId)] = chip + soTien;
            NhatKy.Add((accountId, -soTien, "Mua chip"));
            return Task.FromResult(new ChipResult(0, chip + soTien, _soDu[accountId]));
        }
    }

    public Task<ChipResult> RutChipVeViAsync(
        int gameId, long accountId, long roomId, string maBanTin, CancellationToken ct)
    {
        lock (_soDu)
        {
            if (!_daGhi.Add(maBanTin)) return Task.FromResult(new ChipResult(1, 0, Lay(accountId)));
            if (!_chip.Remove((accountId, roomId), out var chip) || chip == 0)
                return Task.FromResult(new ChipResult(0, 0, Lay(accountId)));

            _soDu[accountId] = Lay(accountId) + chip;
            NhatKy.Add((accountId, chip, "Rut chip"));
            return Task.FromResult(new ChipResult(0, 0, _soDu[accountId], chip));
        }
    }

    public Task<ChipResult> ChuyenChipAsync(
        int gameId, long accountId, long roomId, long soTien, long maVan, string moTa,
        string maBanTin, CancellationToken ct)
    {
        lock (_soDu)
        {
            var chip = _chip.TryGetValue((accountId, roomId), out var c) ? c : 0L;
            if (!_daGhi.Add(maBanTin)) return Task.FromResult(new ChipResult(1, chip, 0));
            if (chip + soTien < 0) return Task.FromResult(new ChipResult(-520, chip, 0));

            _chip[(accountId, roomId)] = chip + soTien;
            return Task.FromResult(new ChipResult(0, chip + soTien, 0));
        }
    }

    public Task<IReadOnlyList<(long AccountId, long RoomId, long SoChip)>> LietKeChipConLaiAsync(
        int gameId, CancellationToken ct)
    {
        lock (_soDu)
        {
            IReadOnlyList<(long, long, long)> ds =
                [.. _chip.Where(k => k.Value > 0).Select(k => (k.Key.Acc, k.Key.Rid, k.Value))];
            return Task.FromResult(ds);
        }
    }
}


/// <summary>
/// Kiểm token giả cho test: chấp nhận chuỗi dạng <c>"uid:nick"</c>.
/// Test KHÔNG được phụ thuộc vào bí mật production, và cũng không nên tự dựng token thật
/// cho mọi ca — việc kiểm thuật toán thật nằm ở TokenTests.
/// </summary>
internal sealed class ViKiemTokenGia : CardGame.Server.Auth.ITokenValidator
{
    public CardGame.Server.Auth.TokenPrincipal? Validate(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var p = token.Split(':');
        if (p.Length < 2 || !long.TryParse(p[0], out var uid) || uid <= 0) return null;
        return new CardGame.Server.Auth.TokenPrincipal(uid, p[1], 1, 0, DateTime.Now.AddHours(1));
    }
}

/// <summary>Host test: thay ví thật bằng ví giả, bỏ Redis để chạy độc lập.</summary>
internal sealed class TestHost : WebApplicationFactory<Program>
{
    public ViGia Vi { get; } = new();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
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
/// Đường đi ĐẦU–CUỐI thật: nối WebSocket → đăng nhập → vào bàn → đặt cược.
///
/// Bộ test này ra đời vì một phát hiện đáng nhớ: trước khi có tầng sảnh, KHÔNG dòng nào ghi
/// <c>conn.RoomId</c> nên mọi <c>ROOM_CMD</c> đều bị chặn — toàn bộ tầng bàn là MÃ CHẾT và
/// mọi phép đo hiệu năng trên nó đều vô nghĩa. Test này là thứ ngăn điều đó tái diễn.
/// </summary>
public class EndToEndTests(ITestOutputHelper output) : IClassFixture<TestHostFixture>
{
    private readonly ITestOutputHelper _out = output;

    private static async Task<WebSocket> NoiAsync(TestHost host)
    {
        var ws = host.Server.CreateWebSocketClient();
        return await ws.ConnectAsync(new Uri(host.Server.BaseAddress, "/ws"), CancellationToken.None);
    }

    private static async Task GuiAsync(WebSocket ws, object obj)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(obj);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<JsonElement> NhanAsync(WebSocket ws)
    {
        var buf = new byte[32 * 1024];
        var n = await ws.ReceiveAsync(buf, CancellationToken.None);
        return JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n.Count)).RootElement.Clone();
    }

    /// <summary>Nhận cho tới khi gặp bản tin thoả điều kiện, bỏ qua các bản tin đẩy xen giữa.</summary>
    private static async Task<JsonElement> NhanDenKhiAsync(WebSocket ws, Func<JsonElement, bool> dieuKien)
    {
        for (var i = 0; i < 30; i++)
        {
            var m = await NhanAsync(ws);
            if (dieuKien(m)) return m;
        }
        throw new TimeoutException("Không nhận được bản tin mong đợi");
    }

    private static async Task DangNhapAsync(WebSocket ws, long uid, string nick)
    {
        await GuiAsync(ws, new { i = 1, t = (int)MsgType.Login, d = new { token = $"{uid}:{nick}" } });
        var res = await NhanDenKhiAsync(ws, m => m.GetProperty("t").GetInt32() == (int)MsgRes.Login);
        Assert.Equal(0, res.GetProperty("e").GetInt32());
    }

    [Fact]
    public async Task Duong_day_du_noi_dang_nhap_vao_ban_dat_cuoc()
    {
        using var host = new TestHost();
        using var ws = await NoiAsync(host);

        // 1. Đăng nhập
        await DangNhapAsync(ws, 200_154_259, "nguoi_mot");

        // 2. Chơi ngay → server tự mở bàn và xếp chỗ
        await GuiAsync(ws, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        var join = await NhanDenKhiAsync(ws, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        Assert.Equal(0, join.GetProperty("e").GetInt32());
        var snap = join.GetProperty("d");
        var rid = snap.GetProperty("rid").GetInt64();
        var mySeat = snap.GetProperty("mySeat").GetInt32();

        Assert.True(rid > 0);
        Assert.True(mySeat >= 0, "Ảnh chụp phải cho biết mình ngồi ghế nào");
        Assert.Equal(9, snap.GetProperty("maxSeat").GetInt32());
        _out.WriteLine($"Vào bàn {rid}, ghế {mySeat}, {snap.GetProperty("maxSeat").GetInt32()} ghế");

        // 3. Lật bài — hành động DUY NHẤT của người chơi trong ván Cào Rùa.
        // Không kèm khoá chống trùng vì nó không đụng một đồng nào.
        await GuiAsync(ws, new
        {
            i = 3,
            t = (int)MsgType.RoomCmd,
            g = GameId.BaCay,
            c = BaCayCmd.Flip,
            d = new { all = true },
        });

        var res = await NhanDenKhiAsync(ws, m =>
            m.TryGetProperty("i", out var i) && i.GetInt32() == 3);

        // Chưa tới pha nắn bài thì WrongPhase — vẫn là đường đi ĐÚNG, không phải NotInRoom.
        var e = res.GetProperty("e").GetInt32();
        _out.WriteLine($"Lật bài trả e={e} ({(Err)e})");
        Assert.True(e is 0 or (int)Err.WrongPhase,
            $"Phải tới được tầng game (0 hoặc WrongPhase), nhận {e}");
        Assert.NotEqual((int)Err.NotInRoom, e);   // ← lỗi cũ: mã chết, không bao giờ vào được bàn
    }

    [Fact]
    public async Task Nguoi_thu_hai_vao_cung_ban_va_nguoi_dau_nhan_duoc_tin()
    {
        using var host = new TestHost();

        using var a = await NoiAsync(host);
        await DangNhapAsync(a, 200_155_001, "người_A");
        await GuiAsync(a, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        var joinA = await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var ridA = joinA.GetProperty("d").GetProperty("rid").GetInt64();

        using var b = await NoiAsync(host);
        await DangNhapAsync(b, 200_155_002, "người_B");
        await GuiAsync(b, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 1000 } });
        var joinB = await NhanDenKhiAsync(b, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);
        var ridB = joinB.GetProperty("d").GetProperty("rid").GetInt64();

        // "Chơi ngay" phải ưu tiên bàn ĐÃ có người — vào bàn sẵn thì ván chạy ngay.
        Assert.Equal(ridA, ridB);
        _out.WriteLine($"Cả hai vào chung bàn {ridA} — chơi ngay ưu tiên bàn có người.");

        // A phải nhận được tin B vào bàn (delta, không phải ảnh chụp).
        var tin = await NhanDenKhiAsync(a, m =>
            m.TryGetProperty("c", out var c) && c.GetInt32() == Cmd.PlayerJoined);
        Assert.Equal(200_155_002, tin.GetProperty("d").GetProperty("uid").GetInt64());
    }

    [Fact]
    public async Task Danh_sach_ban_ngoai_sanh_hien_dung_so_nguoi()
    {
        using var host = new TestHost();

        using var a = await NoiAsync(host);
        await DangNhapAsync(a, 200_155_010, "người_A");
        await GuiAsync(a, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 2000 } });
        await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        using var b = await NoiAsync(host);
        await DangNhapAsync(b, 200_155_011, "người_B");
        await GuiAsync(b, new { i = 5, t = (int)MsgType.ZoneCmd, g = GameId.BaCay, c = Cmd.RoomList,
                                d = new { bet = 2000 } });

        var ds = await NhanDenKhiAsync(b, m => m.TryGetProperty("c", out var c) && c.GetInt32() == Cmd.RoomListRes);
        var rooms = ds.GetProperty("d").GetProperty("rooms");

        Assert.True(rooms.GetArrayLength() >= 1);
        var r = rooms[0];
        Assert.Equal(1, r.GetProperty("seats").GetInt32());      // seats = số thực thể ĐANG ngồi
        Assert.Equal(9, r.GetProperty("maxSeat").GetInt32());
        Assert.Equal(2000, r.GetProperty("bet").GetInt64());
        _out.WriteLine($"Sảnh hiện {r.GetProperty("seats").GetInt32()}/{r.GetProperty("maxSeat").GetInt32()} — khớp thực tế.");
    }

    [Fact]
    public async Task Dut_ket_noi_phai_NHA_GHE_ra()
    {
        using var host = new TestHost();

        using var a = await NoiAsync(host);
        await DangNhapAsync(a, 200_155_020, "người_A");
        await GuiAsync(a, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 5000 } });
        await NhanDenKhiAsync(a, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        // B ngồi cùng bàn để bàn không bị xoá khi A rời.
        using var b = await NoiAsync(host);
        await DangNhapAsync(b, 200_155_021, "người_B");
        await GuiAsync(b, new { i = 2, t = (int)MsgType.QuickJoin, g = GameId.BaCay, d = new { bet = 5000 } });
        await NhanDenKhiAsync(b, m => m.GetProperty("t").GetInt32() == (int)MsgRes.JoinRoom);

        // A đứt đột ngột — không LEAVE_ROOM tử tế, đúng kiểu mất mạng thật.
        a.Abort();

        // B phải nhận tin A rời. Thiếu bước dọn này thì ghế bị ma chiếm vĩnh viễn.
        var tin = await NhanDenKhiAsync(b, m =>
            m.TryGetProperty("c", out var c) && c.GetInt32() == Cmd.PlayerLeft);

        Assert.True(tin.GetProperty("d").GetProperty("seat").GetInt32() >= 0);
        _out.WriteLine("Kết nối đứt → ghế được nhả ra, cả bàn được báo.");
    }
}

/// <summary>Chỗ giữ cho xUnit; host thật được dựng riêng trong từng test để khỏi dính trạng thái.</summary>
public sealed class TestHostFixture;

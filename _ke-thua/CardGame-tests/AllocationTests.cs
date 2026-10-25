using System.Text;
using CardGame.Server.Net;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Đo CẤP PHÁT trên đường nóng. Cấp phát là kẻ thù số một gây giật lag ở game server .NET:
/// rác Gen0 dồn nhanh thì GC chạy giữa ván, và người chơi thấy khựng.
///
/// Đây là test ĐO, không phải test khẳng định — nó chạy thật rồi so với ngưỡng.
/// </summary>
public class AllocationTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Đo số byte cấp phát của một đoạn việc, đã trừ nhiễu nền.</summary>
    private static long DoCapPhat(Action viec, int soLan)
    {
        // Chạy nóng trước để JIT xong, khỏi tính nhầm chi phí biên dịch lần đầu.
        for (var i = 0; i < 100; i++) viec();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var truoc = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < soLan; i++) viec();
        return GC.GetAllocatedBytesForCurrentThread() - truoc;
    }

    [Fact]
    public void Vung_dem_nhan_KHONG_cap_phat_o_trang_thai_on_dinh()
    {
        // Lệnh Ba Cây thật: đặt cược 1.000 kèm khoá chống trùng.
        var goi = Encoding.UTF8.GetBytes(
            """{"i":42,"t":5,"g":51,"c":51001,"d":{"amount":1000},"x":"9f2c1b7e-4d3a-4c2f-9a1e-7b6d5c4e3f2a"}""");

        using var buf = new MessageBuffer();

        const int SoLan = 10_000;
        var capPhat = DoCapPhat(() =>
        {
            buf.Reset();
            buf.EnsureSpace();
            goi.CopyTo(buf.FreeSpace.Span);
            buf.Advance(goi.Length);
            _ = buf.Written.Length;
        }, SoLan);

        var moiLan = (double)capPhat / SoLan;
        _out.WriteLine($"Gói {goi.Length} byte × {SoLan:N0} lần → cấp phát {capPhat:N0} byte ({moiLan:F2} byte/lần)");

        // Bản đầu tiên cấp phát 65.536 byte MỖI LẦN. Giờ phải gần 0.
        Assert.True(moiLan < 1.0,
            $"Vùng đệm nhận còn cấp phát {moiLan:F2} byte/lần — đường nóng phải bằng 0");
    }

    [Fact]
    public void So_sanh_truc_tiep_voi_cach_cu_cap_phat_64KB_moi_lan()
    {
        const int SoLan = 2_000;

        // Cách cũ: new byte[64 * 1024] mỗi lần nhận.
        var cu = DoCapPhat(() =>
        {
            var buffer = new byte[64 * 1024];
            buffer[0] = 1;
        }, SoLan);

        // Cách mới: một vùng đệm dùng lại.
        using var buf = new MessageBuffer();
        var moi = DoCapPhat(() =>
        {
            buf.Reset();
            buf.EnsureSpace();
            buf.FreeSpace.Span[0] = 1;
            buf.Advance(1);
        }, SoLan);

        _out.WriteLine($"Cũ : {cu:N0} byte cho {SoLan:N0} lần ({(double)cu / SoLan:N0} byte/lần)");
        _out.WriteLine($"Mới: {moi:N0} byte cho {SoLan:N0} lần ({(double)moi / SoLan:F2} byte/lần)");
        if (moi > 0) _out.WriteLine($"Giảm {(double)cu / moi:N0}×");

        // Quy đổi ra tải thật: 1.000 kết nối × 2 bản tin/giây.
        var cuMBps = (double)cu / SoLan * 1000 * 2 / (1024 * 1024);
        var moiMBps = (double)moi / SoLan * 1000 * 2 / (1024 * 1024);
        _out.WriteLine($"Ở 1.000 kết nối × 2 bản tin/giây: cũ {cuMBps:N1} MB/s → mới {moiMBps:N3} MB/s");

        Assert.True(moi * 100 < cu, "Cách mới phải cấp phát ít hơn cách cũ ít nhất 100 lần");
    }

    [Fact]
    public void Ban_tin_lon_lam_no_vung_dem_thi_phai_THU_lai_sau_do()
    {
        using var buf = new MessageBuffer();

        // Nới dần tới trần.
        var soLanNoi = 0;
        while (buf.EnsureSpace() && soLanNoi < 100)
        {
            buf.Advance(buf.FreeSpace.Length);
            soLanNoi++;
            if (buf.Length >= MessageBuffer.MaxSize) break;
        }

        Assert.True(buf.Length >= MessageBuffer.MaxSize,
            "Phải nới được tới trần trước khi từ chối");

        // Chạm trần thì từ chối, KHÔNG nới vô hạn.
        Assert.False(buf.EnsureSpace(), "Chạm trần rồi phải trả false để tầng trên đóng kết nối");

        // Thu lại: một bản tin lớn không được khiến kết nối giữ 64 KB mãi mãi.
        // 5.000 kết nối × 64 KB = 320 MB nằm chết nếu quên bước này.
        buf.TrimIfGrown();
        Assert.Equal(0, buf.Length);
        Assert.True(buf.FreeSpace.Length <= 4096, "Sau khi thu phải về cỡ ban đầu");
    }

    [Fact]
    public void Vung_dem_giu_nguyen_du_lieu_khi_noi_rong()
    {
        using var buf = new MessageBuffer();

        // Ghi đầy cỡ ban đầu bằng dữ liệu nhận dạng được.
        buf.EnsureSpace();
        var phan1 = buf.FreeSpace.Length;
        for (var i = 0; i < phan1; i++) buf.FreeSpace.Span[i] = (byte)(i % 251);
        buf.Advance(phan1);

        // Nới — dữ liệu cũ PHẢI còn nguyên, mất là hỏng bản tin đang ghép dở.
        Assert.True(buf.EnsureSpace());

        var written = buf.Written;
        for (var i = 0; i < phan1; i++)
        {
            Assert.Equal((byte)(i % 251), written[i]);
        }
    }
}

using CardGame.Server.Games.BaCay;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.SoCai;
using CardGame.Server.Table;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// HỘP THƯ ĐI — bản tin ghi sổ phải sống sót qua lúc tiến trình chết.
///
/// ── BẤT BIẾN DUY NHẤT CẦN CHỨNG MINH ────────────────────────────────────────────────────────
/// 🔴 <b>Chỉ báo đã nhận SAU KHI SQL commit.</b> Mọi bài dưới đây chỉ xoay quanh một câu hỏi:
/// chết ở từng thời điểm khác nhau thì tiền có còn đúng không.
///
/// Ba thời điểm chết, ba kết quả phải đúng:
///   1. chết TRƯỚC khi ghi      → bản tin còn, lần sau ghi bình thường
///   2. chết SAU ghi TRƯỚC báo  → bản tin còn, lần sau ghi lại nhưng chống trùng chặn
///   3. chết SAU khi báo nhận   → xong hẳn, không còn gì
///
/// Bài kiểm chạy trên <see cref="HopThuTrongBoNho"/> — bản KHÔNG bền. Nghe nghịch lý, nhưng nó
/// mô phỏng ĐÚNG ngữ nghĩa chờ-báo-nhận của Redis Streams, nên logic của người thợ được kiểm
/// trọn vẹn mà không cần dựng Redis. Phần Redis không thay thế được bằng bài kiểm này là phần
/// BỀN QUA TIẾN TRÌNH — cái đó phải đo trên máy thật, đã ghi vào báo cáo.
/// </summary>
public class HopThuDiTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const int GameId = 200;
    private const long Rid = 187;
    private const long MaVan = 777001;
    private const long Cuoc = 50_000;

    private const long AccThua = 200_200_001;
    private const long AccThang = 200_200_002;

    private static SettlementRequest MotVan(long maVan = MaVan) => new(
        roundId: maVan,
        thu: [new MoneyMove(0, AccThua, -Cuoc, "CaoRua thua")],
        gheNhan: 1,
        accountNhan: AccThang,
        rakeRate: 0.04);

    private static BanTinGhiSo BanTin(long maVan = MaVan) =>
        new($"{GameId}:{Rid}:{maVan}", GameId, Rid, MotVan(maVan));

    private static (SoCaiVan SoCai, ViGia Vi) DungSoCai()
    {
        var vi = new ViGia();
        return (new SoCaiVan(vi, new TableRegistry(), NullLogger<SoCaiVan>.Instance), vi);
    }

    [Fact]
    public async Task Ban_tin_chua_bao_nhan_thi_NHAN_LAI_DUOC()
    {
        var hop = new HopThuTrongBoNho();
        await hop.GuiAsync(BanTin(), CancellationToken.None);

        var lan1 = await hop.NhanAsync(10, CancellationToken.None);
        Assert.Single(lan1);
        Assert.Equal(1, hop.SoChoBaoNhan);

        // Chưa báo nhận — như thể tiến trình chết ngay sau khi nhận.
        var lan2 = await hop.NhanAsync(10, CancellationToken.None);
        Assert.Single(lan2);
        Assert.Equal(lan1[0].Id, lan2[0].Id);

        _out.WriteLine("chưa báo nhận ⇒ lần sau vẫn nhận lại được đúng bản tin đó");
    }

    [Fact]
    public async Task Bao_nhan_roi_thi_KHONG_quay_lai()
    {
        var hop = new HopThuTrongBoNho();
        await hop.GuiAsync(BanTin(), CancellationToken.None);

        var dot = await hop.NhanAsync(10, CancellationToken.None);
        await hop.DaNhanAsync(dot[0].Id, CancellationToken.None);

        Assert.Equal(0, hop.SoChoBaoNhan);
        _out.WriteLine("báo nhận xong ⇒ hộp sạch, không giao lại nữa");
    }

    /// <summary>
    /// 🔴 BÀI QUAN TRỌNG NHẤT CỦA CẢ HỘP THƯ ĐI.
    ///
    /// Dựng đúng kịch bản tệ nhất: ghi sổ XONG rồi tiến trình chết TRƯỚC khi kịp báo nhận.
    /// Bản tin quay lại, được ghi lần hai. Nếu chống trùng không hoạt động thì đây là chỗ tiền
    /// bị trừ hai lần — và nó sẽ xảy ra thật, vì đó chính là cửa sổ mà hộp thư đi mở ra.
    /// </summary>
    [Fact]
    public async Task Ghi_xong_ma_CHET_truoc_khi_bao_nhan_thi_KHONG_tru_hai_lan()
    {
        var hop = new HopThuTrongBoNho();
        var (soCai, vi) = DungSoCai();
        await hop.GuiAsync(BanTin(), CancellationToken.None);

        // ── Vòng 1: nhận, ghi sổ xong… rồi "chết" (KHÔNG gọi DaNhanAsync).
        var v1 = await hop.NhanAsync(10, CancellationToken.None);
        await soCai.GhiAsync(v1[0].Tin.GameId, v1[0].Tin.Van, v1[0].Tin.Rid);
        var sauVong1 = (vi.SoDuCua(AccThua), vi.SoDuCua(AccThang));

        // ── Tiến trình sống lại: bản tin còn nguyên trong hộp.
        var v2 = await hop.NhanAsync(10, CancellationToken.None);
        Assert.Single(v2);
        await soCai.GhiAsync(v2[0].Tin.GameId, v2[0].Tin.Van, v2[0].Tin.Rid);
        await hop.DaNhanAsync(v2[0].Id, CancellationToken.None);

        var sauVong2 = (vi.SoDuCua(AccThua), vi.SoDuCua(AccThang));

        Assert.Equal(sauVong1, sauVong2);
        Assert.Equal(vi.MacDinh - Cuoc, vi.SoDuCua(AccThua));            // trừ ĐÚNG một lần
        Assert.Equal(vi.MacDinh + Cuoc - (long)Math.Floor(Cuoc * 0.04), vi.SoDuCua(AccThang));

        _out.WriteLine($"sau vòng 1: {sauVong1}");
        _out.WriteLine($"sau vòng 2: {sauVong2}  → ghi lại KHÔNG làm dịch chuyển thêm đồng nào");
    }

    /// <summary>
    /// Kịch bản ngược lại: chết TRƯỚC khi kịp ghi. Bản tin phải còn, và lần sau ghi bình thường —
    /// người thắng vẫn được trả đủ.
    /// </summary>
    [Fact]
    public async Task Chet_TRUOC_khi_ghi_thi_lan_sau_van_ghi_du()
    {
        var hop = new HopThuTrongBoNho();
        var (soCai, vi) = DungSoCai();
        await hop.GuiAsync(BanTin(), CancellationToken.None);

        // Nhận rồi "chết" ngay, chưa ghi gì.
        _ = await hop.NhanAsync(10, CancellationToken.None);
        Assert.Equal(vi.MacDinh, vi.SoDuCua(AccThua));     // chưa ai bị trừ

        // Sống lại.
        var lai = await hop.NhanAsync(10, CancellationToken.None);
        await soCai.GhiAsync(lai[0].Tin.GameId, lai[0].Tin.Van, lai[0].Tin.Rid);
        await hop.DaNhanAsync(lai[0].Id, CancellationToken.None);

        Assert.Equal(vi.MacDinh - Cuoc, vi.SoDuCua(AccThua));
        Assert.Equal(vi.MacDinh + Cuoc - (long)Math.Floor(Cuoc * 0.04), vi.SoDuCua(AccThang));
        _out.WriteLine("chết trước khi ghi ⇒ lần sau ghi đủ, không mất đồng nào");
    }

    /// <summary>
    /// Người thợ chạy thật: đẩy nhiều ván vào hộp rồi để nó xử, kiểm tổng tiền toàn hệ.
    /// Đây là bài duy nhất chạy qua <see cref="ThoGhiSo"/> — phần còn lại kiểm từng mảnh.
    /// </summary>
    [Fact]
    public async Task Tho_ghi_so_xu_het_va_tong_tien_chi_hut_dung_phan_PHE()
    {
        var hop = new HopThuTrongBoNho();
        var (soCai, vi) = DungSoCai();
        var tho = new ThoGhiSo(hop, soCai, NullLogger<ThoGhiSo>.Instance);

        const int soVan = 5;
        var truoc = vi.SoDuCua(AccThua) + vi.SoDuCua(AccThang);

        for (var i = 0; i < soVan; i++)
            await hop.GuiAsync(BanTin(MaVan + i), CancellationToken.None);

        var phe = soVan * (long)Math.Floor(Cuoc * 0.04);
        var mongDoi = truoc - phe;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await tho.StartAsync(cts.Token);

        // 🔴 CHỜ TỚI TRẠNG THÁI ĐÍCH, đừng chờ "hộp sạch".
        // Bản đầu của bài này chờ `SoChoBaoNhan == 0`, mà con số đó bằng 0 NGAY TỪ ĐẦU — chưa
        // giao bản tin nào thì chưa có gì chờ báo nhận. Vòng chờ thoát luôn, bài kiểm đo lúc
        // thợ chưa kịp làm gì, rồi vẫn XANH nếu ta không so tổng tiền. Một điều kiện chờ sai
        // biến bài kiểm thành trang trí.
        while (vi.SoDuCua(AccThua) + vi.SoDuCua(AccThang) != mongDoi && !cts.IsCancellationRequested)
            await Task.Delay(20, CancellationToken.None);

        await tho.StopAsync(CancellationToken.None);

        var sau = vi.SoDuCua(AccThua) + vi.SoDuCua(AccThang);

        Assert.Equal(0, hop.SoChoBaoNhan);
        Assert.Equal(mongDoi, sau);
        _out.WriteLine($"{soVan} ván · tổng {truoc:N0} → {sau:N0}, hụt đúng phế {phe:N0}");
    }
}

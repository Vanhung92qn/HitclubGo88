using CardGame.Server.Games.BaCay;
using CardGame.Server.SoCai;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Table;
using CardGame.Server.Wallet;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// Ghi sổ lại LẦN HAI thì tiền phải y nguyên — không mất, không nhân đôi.
///
/// ── VÌ SAO BÀI NÀY TỒN TẠI ──────────────────────────────────────────────────────────────────
/// Ván tiền sắp đi qua một HỘP THƯ ĐI để tiến trình chết giữa chừng không làm mất tiền. Hàng đợi
/// giao "ít nhất một lần", nên cùng một ván CÓ THỂ được ghi lại. Nếu ghi lại mà không an toàn
/// thì ta vừa đổi một lỗi mất tiền lấy một lỗi trừ tiền hai lần — tệ hơn hiện trạng.
///
/// Trước bản vá, <c>SP_Transaction_Exchange</c> không hề chống trùng: gọi hai lần là trừ hai lần.
/// Nay dấu chống trùng và tiền commit trong CÙNG một giao dịch, nên chúng không thể lệch nhau.
///
/// 🔴 Bài quan trọng nhất là <see cref="Chet_giua_chung_roi_giao_lai_thi_nguoi_thang_VAN_duoc_tra"/>.
/// Nó canh đúng cái bẫy mà một bản chống trùng ngây thơ sẽ rơi vào: mọi khoản trừ trả về
/// "đã ghi rồi" ⇒ tổng thu đếm ra 0 ⇒ bỏ qua phần trả thưởng ⇒ người thắng KHÔNG BAO GIỜ
/// được trả, và tiền người thua thì đã bay. Mất tiền vĩnh viễn, không một dòng lỗi nào.
/// </summary>
public class GiaoLaiKhongMatTienTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const int GameId = 200;      // Cào Rùa
    private const long Rid = 187;
    private const long MaVan = 424242;
    private const long Cuoc = 50_000;

    private const long AccThua1 = 200_100_001;
    private const long AccThua2 = 200_100_002;
    private const long AccThang = 200_100_003;

    /// <summary>Một ván: hai người thua mỗi người −50.000, người thắng nhận phần còn lại sau phế.</summary>
    private static SettlementRequest MotVan() => new(
        roundId: MaVan,
        thu: [
            new MoneyMove(0, AccThua1, -Cuoc, "CaoRua thua"),
            new MoneyMove(1, AccThua2, -Cuoc, "CaoRua thua"),
        ],
        gheNhan: 2,
        accountNhan: AccThang,
        rakeRate: 0.04);

    private static (SoCaiVan SoCai, ViGia Vi) Dung()
    {
        var vi = new ViGia();
        var soCai = new SoCaiVan(vi, new TableRegistry(), NullLogger<SoCaiVan>.Instance);
        return (soCai, vi);
    }

    private static long[] ChupSoDu(ViGia vi) =>
        [vi.SoDuCua(AccThua1), vi.SoDuCua(AccThua2), vi.SoDuCua(AccThang)];

    [Fact]
    public async Task Ghi_lai_lan_hai_thi_tien_KHONG_doi()
    {
        var (soCai, vi) = Dung();

        await soCai.GhiAsync(GameId, MotVan(), Rid);
        var sauLan1 = ChupSoDu(vi);

        // Y HỆT bản tin cũ — đúng như hộp thư đi giao lại.
        await soCai.GhiAsync(GameId, MotVan(), Rid);
        var sauLan2 = ChupSoDu(vi);

        Assert.Equal(sauLan1, sauLan2);
        _out.WriteLine($"lần 1: [{string.Join(", ", sauLan1)}]");
        _out.WriteLine($"lần 2: [{string.Join(", ", sauLan2)}]  → không một đồng nào dịch chuyển thêm");
    }

    [Fact]
    public async Task Tong_tien_toan_he_chi_hut_dung_phan_PHE()
    {
        var (soCai, vi) = Dung();
        var truoc = ChupSoDu(vi).Sum();

        await soCai.GhiAsync(GameId, MotVan(), Rid);
        await soCai.GhiAsync(GameId, MotVan(), Rid);   // giao lại
        await soCai.GhiAsync(GameId, MotVan(), Rid);   // giao lại lần nữa

        var sau = ChupSoDu(vi).Sum();
        var phe = (long)Math.Floor(2 * Cuoc * 0.04);

        // 🔴 Bất biến tiền: tổng chỉ hụt ĐÚNG phần phế, dù ghi lại bao nhiêu lần.
        // Hụt nhiều hơn = trừ hai lần. Hụt ít hơn (hoặc tăng) = in tiền.
        Assert.Equal(truoc - phe, sau);
        _out.WriteLine($"tổng trước {truoc:N0} → sau {sau:N0}, hụt {truoc - sau:N0} (phế đúng {phe:N0})");
    }

    /// <summary>
    /// 🔴 BÀI QUAN TRỌNG NHẤT.
    ///
    /// Dựng lại đúng kịch bản chết-giữa-chừng: trừ xong người thua rồi tiến trình tắt, người
    /// thắng chưa được trả đồng nào. Hộp thư đi giao lại bản tin.
    ///
    /// Bản chống trùng NGÂY THƠ sẽ hỏng ở đây: mọi khoản trừ trả "đã ghi rồi", tổng thu đếm
    /// ra 0, nhánh "không thu được đồng nào" nuốt luôn phần trả thưởng. Tiền người thua đã bay
    /// mà không ai nhận.
    /// </summary>
    [Fact]
    public async Task Chet_giua_chung_roi_giao_lai_thi_nguoi_thang_VAN_duoc_tra()
    {
        var (soCai, vi) = Dung();
        var van = MotVan();

        // ── Giả lập nửa đầu: CHỈ trừ người thua, đúng cách và đúng mã như SoCaiVan làm.
        foreach (var m in van.Thu)
        {
            var kq = await vi.ExchangeAsync(
                GameId, m.AccountId, string.Empty, m.Amount, m.Description,
                van.RoundId, 0, CancellationToken.None,
                maBanTin: $"{GameId}:{Rid}:{van.RoundId}:T{m.SeatIndex}:{m.AccountId}");
            Assert.True(kq.Ok);
        }

        var truocKhiGiaoLai = vi.SoDuCua(AccThang);
        Assert.Equal(vi.MacDinh, truocKhiGiaoLai);      // chưa ai trả cho người thắng

        // ── Tiến trình sống lại, hộp thư đi giao lại NGUYÊN bản tin.
        await soCai.GhiAsync(GameId, van, Rid);

        var phe = (long)Math.Floor(2 * Cuoc * 0.04);
        var phaiNhan = 2 * Cuoc - phe;

        Assert.Equal(vi.MacDinh + phaiNhan, vi.SoDuCua(AccThang));
        // và người thua KHÔNG bị trừ thêm lần nữa
        Assert.Equal(vi.MacDinh - Cuoc, vi.SoDuCua(AccThua1));
        Assert.Equal(vi.MacDinh - Cuoc, vi.SoDuCua(AccThua2));

        _out.WriteLine($"người thắng nhận {phaiNhan:N0} sau khi giao lại — không mất đồng nào");
        _out.WriteLine($"người thua vẫn chỉ bị trừ {Cuoc:N0} mỗi người — không trừ hai lần");
    }

    [Fact]
    public async Task Khong_co_ma_ban_tin_thi_van_chay_nhu_cu()
    {
        // Tương thích ngược: đường cũ (không truyền mã) phải giữ nguyên hành vi, vì còn chỗ gọi.
        var vi = new ViGia();

        var a = await vi.ExchangeAsync(GameId, AccThua1, "", -1000, "x", 1, 0, CancellationToken.None);
        var b = await vi.ExchangeAsync(GameId, AccThua1, "", -1000, "x", 1, 0, CancellationToken.None);

        Assert.True(a.Ok);
        Assert.True(b.Ok);                               // KHÔNG chống trùng khi không có mã
        Assert.Equal(vi.MacDinh - 2000, vi.SoDuCua(AccThua1));
    }
}

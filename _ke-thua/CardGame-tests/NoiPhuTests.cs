using CardGame.Server.Games.BaCay;
using CardGame.Server.SoCai;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Table;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// NỒI PHỤ — chia tiền cho NHIỀU người nhận trong một ván.
///
/// ── VÌ SAO CẦN ──────────────────────────────────────────────────────────────────────────────
/// Ba Cây có đúng một nồi, một người thắng, và cấu trúc cũ ghi cứng điều đó bằng hai ô
/// <c>GheNhan</c>/<c>AccountNhan</c>. Liêng thì có NỒI PHỤ: bản tin kết thúc mang <c>pots</c>
/// là một MẢNG, mỗi phần tử một người nhận riêng — <c>LiengController.js:1046-1068</c> dựng một
/// khối chip cho TỪNG nồi rồi chuyển về đúng người thắng nồi đó.
///
/// ── BẤT BIẾN PHẢI GIỮ ───────────────────────────────────────────────────────────────────────
/// 🔴 <b>Tổng chia ra phải bằng đúng (thu được − phế), không hơn không kém.</b>
/// Chia nguyên luôn để lại vài đồng lẻ. Không vét chúng vào nồi cuối thì mỗi ván bốc hơi vài
/// đồng — nhỏ, nhưng nó phá đúng cái bất biến "không đồng nào sinh ra hay biến mất" mà cả tầng
/// tiền dựa vào, và sai lệch tích lại theo từng ván.
/// </summary>
public class NoiPhuTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const int GameId = 200;
    private const long Rid = 55;
    private const double Phe = 0.04;

    private const long A = 200_300_001;   // thua
    private const long B = 200_300_002;   // thua
    private const long C = 200_300_003;   // thắng nồi chính
    private const long D = 200_300_004;   // thắng nồi phụ

    private static (SoCaiVan SoCai, ViGia Vi) Dung()
    {
        var vi = new ViGia();
        return (new SoCaiVan(vi, new TableRegistry(), NullLogger<SoCaiVan>.Instance), vi);
    }

    [Fact]
    public async Task Hai_noi_thi_MOI_NGUOI_deu_duoc_tra()
    {
        var (soCai, vi) = Dung();

        // Thu 90.000; chia hai nồi 60.000 và 30.000 (tỉ lệ 2:1).
        var van = new SettlementRequest(
            RoundId: 900001,
            Thu: [
                new MoneyMove(0, A, -60_000, "Lieng thua"),
                new MoneyMove(1, B, -30_000, "Lieng thua"),
            ],
            Chia: [
                new KhoanChia(2, C, 60_000),
                new KhoanChia(3, D, 30_000),
            ],
            RakeRate: Phe);

        await soCai.GhiAsync(GameId, van, Rid);

        var conLai = 90_000 - (long)Math.Floor(90_000 * Phe);   // 86.400
        var noiChinh = (long)Math.Floor((decimal)conLai * 60_000 / 90_000);
        var noiPhu = conLai - noiChinh;

        Assert.Equal(vi.MacDinh + noiChinh, vi.SoDuCua(C));
        Assert.Equal(vi.MacDinh + noiPhu, vi.SoDuCua(D));
        _out.WriteLine($"còn lại {conLai:N0} → nồi chính {noiChinh:N0} + nồi phụ {noiPhu:N0}");
    }

    /// <summary>
    /// 🔴 BÀI QUAN TRỌNG NHẤT: tổng chia ra phải KHỚP TỪNG ĐỒNG, kể cả khi phép chia lẻ.
    /// Chọn số cố tình chia không hết cho 3 để bắt đúng chỗ rò.
    /// </summary>
    [Fact]
    public async Task Ba_noi_chia_le_thi_KHONG_bay_mot_dong_nao()
    {
        var (soCai, vi) = Dung();
        var truoc = vi.SoDuCua(A) + vi.SoDuCua(B) + vi.SoDuCua(C) + vi.SoDuCua(D);

        // 100.003 — cố tình lẻ, và ba nồi chia không chẵn.
        var van = new SettlementRequest(
            RoundId: 900002,
            Thu: [new MoneyMove(0, A, -100_003, "Lieng thua")],
            Chia: [
                new KhoanChia(1, B, 33_334),
                new KhoanChia(2, C, 33_334),
                new KhoanChia(3, D, 33_335),
            ],
            RakeRate: Phe);

        await soCai.GhiAsync(GameId, van, Rid);

        var sau = vi.SoDuCua(A) + vi.SoDuCua(B) + vi.SoDuCua(C) + vi.SoDuCua(D);
        var phe = (long)Math.Floor(100_003 * Phe);

        // Tổng chỉ hụt ĐÚNG phần phế. Hụt hơn = tiền bốc hơi ở phép làm tròn.
        Assert.Equal(truoc - phe, sau);
        _out.WriteLine($"tổng {truoc:N0} → {sau:N0}, hụt đúng phế {phe:N0} — không đồng nào bay");
    }

    [Fact]
    public async Task Giao_lai_van_nhieu_noi_thi_KHONG_tra_hai_lan()
    {
        var (soCai, vi) = Dung();
        var van = new SettlementRequest(
            RoundId: 900003,
            Thu: [new MoneyMove(0, A, -90_000, "Lieng thua")],
            Chia: [new KhoanChia(1, B, 45_000), new KhoanChia(2, C, 45_000)],
            RakeRate: Phe);

        await soCai.GhiAsync(GameId, van, Rid);
        var lan1 = (vi.SoDuCua(A), vi.SoDuCua(B), vi.SoDuCua(C));

        await soCai.GhiAsync(GameId, van, Rid);   // hộp thư đi giao lại
        var lan2 = (vi.SoDuCua(A), vi.SoDuCua(B), vi.SoDuCua(C));

        Assert.Equal(lan1, lan2);
        _out.WriteLine("ghi lại ván nhiều nồi ⇒ không một đồng nào dịch chuyển thêm");
    }

    /// <summary>
    /// Hai nồi cùng trả cho MỘT người — chuyện có thật ở Liêng khi một người thắng cả hai.
    /// 🔴 Mã chống trùng phải mang CHỈ SỐ NỒI, nếu không khoản thứ hai bị nuốt mất.
    /// </summary>
    [Fact]
    public async Task Mot_nguoi_thang_HAI_noi_thi_nhan_du_ca_hai()
    {
        var (soCai, vi) = Dung();
        var van = new SettlementRequest(
            RoundId: 900004,
            Thu: [new MoneyMove(0, A, -100_000, "Lieng thua")],
            Chia: [new KhoanChia(1, B, 50_000), new KhoanChia(2, B, 50_000)],
            RakeRate: Phe);

        await soCai.GhiAsync(GameId, van, Rid);

        var conLai = 100_000 - (long)Math.Floor(100_000 * Phe);
        Assert.Equal(vi.MacDinh + conLai, vi.SoDuCua(B));
        _out.WriteLine($"một người thắng hai nồi ⇒ nhận đủ {conLai:N0}, không bị chống trùng nuốt");
    }
}

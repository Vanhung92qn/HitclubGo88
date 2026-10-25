using CardGame.Contracts;
using CardGame.Server.Wallet;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// VÍ BÀN (chip) — nền tiền của họ game tố (Liêng, Poker, Xì Tố).
///
/// ── NGHIỆP VỤ ───────────────────────────────────────────────────────────────────────────────
/// Ba Cây/Cào Rùa chốt trọn mỗi ván: tiền đi thẳng ví ra ví. Liêng thì người chơi MUA CHIP vào
/// bàn và chip tồn qua nhiều ván. Đã đọc client để chắc chứ không suy: <c>LiengController.js:331</c>
/// chặn nút bằng <c>_realMoney &lt; minMoneyBuyIn</c> ⇒ chip là TIỀN THẬT RỜI KHỎI VÍ. Nếu mua
/// chip mà ví không giảm thì người chơi nhìn thấy "ví 1.000.000 + chip 100.000", tự nhiên có thêm
/// tiền.
///
/// ── BẤT BIẾN PHẢI GIỮ ───────────────────────────────────────────────────────────────────────
/// 🔴 <b>ví + chip = hằng số</b> qua mọi thao tác trừ phế. Tiền lúc nào cũng nằm ở ĐÚNG MỘT chỗ.
/// 🔴 <b>Không đồng nào được kẹt trên bàn</b> sau khi người chơi rời đi — client Go88 KHÔNG có
///    lệnh rút chip về ví, nên nếu server quên trả thì người chơi không có cách nào đòi lại.
/// </summary>
public class ViBanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const int Lieng = GameId.LiengGo88;   // có ví bàn
    private const int CaoRua = GameId.CaoRua;     // KHÔNG có ví bàn
    private const long Ban = 55;

    private const long A = 700_100_001;
    private const long B = 700_100_002;

    private static ViGia Dung() => new();

    /// <summary>Tổng tiền A và B đang nắm, cả trong ví lẫn trên bàn.</summary>
    private static long TongTien(ViGia vi) => vi.SoDuCua(A) + vi.SoDuCua(B) + vi.TongChip;

    // ── Mua chip ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Mua_chip_CHUYEN_tien_tu_vi_sang_ban_chu_khong_tao_them()
    {
        var vi = Dung();
        var truoc = TongTien(vi);

        var kq = await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);

        Assert.True(kq.Ok);
        Assert.Equal(300_000, kq.SoChip);
        Assert.Equal(vi.MacDinh - 300_000, kq.SoDuVi);
        Assert.Equal(truoc, TongTien(vi));          // 🔴 bất biến
        _out.WriteLine($"ví {vi.MacDinh:N0} → {kq.SoDuVi:N0}, chip {kq.SoChip:N0}, tổng KHÔNG đổi");
    }

    [Fact]
    public async Task Mua_chip_qua_so_du_thi_KHONG_dong_nao_dich_chuyen()
    {
        var vi = Dung();
        var kq = await vi.MuaChipAsync(Lieng, A, Ban, vi.MacDinh + 1, "M1", default);

        Assert.True(kq.NotEnough);
        Assert.Equal(vi.MacDinh, vi.SoDuCua(A));
        Assert.Equal(0, vi.ChipCua(A, Ban));
    }

    /// <summary>
    /// 🔴 Lệnh mua có thể bị gửi lại (người chơi rớt mạng lúc đang chờ, hoặc lớp trên thử lại).
    /// Chống trùng phải chặn, nếu không một lượt bấm bị tính tiền hai lần.
    /// </summary>
    [Fact]
    public async Task Mua_chip_giao_lai_cung_ma_thi_KHONG_tru_hai_lan()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);
        var kq = await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);

        Assert.True(kq.DaGhiRoi);
        Assert.Equal(vi.MacDinh - 300_000, vi.SoDuCua(A));
        Assert.Equal(300_000, vi.ChipCua(A, Ban));
    }

    /// <summary>
    /// Mặt trái của bài trên: HAI lượt bấm thật thì phải tính HAI lần. Mã bản tin vì thế KHÔNG
    /// được suy từ (người, bàn, số tiền) — suy vậy là nuốt mất lượt mua thứ hai.
    /// </summary>
    [Fact]
    public async Task Hai_luot_mua_THAT_thi_tru_du_hai_lan()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 100_000, "M1", default);
        await vi.MuaChipAsync(Lieng, A, Ban, 100_000, "M2", default);

        Assert.Equal(vi.MacDinh - 200_000, vi.SoDuCua(A));
        Assert.Equal(200_000, vi.ChipCua(A, Ban));
    }

    // ── Chốt ván ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Chot_van_chi_lam_chip_doi_chu_va_KHONG_dung_vi()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);
        await vi.MuaChipAsync(Lieng, B, Ban, 300_000, "M2", default);
        var viA = vi.SoDuCua(A);
        var viB = vi.SoDuCua(B);

        await vi.ChuyenChipAsync(Lieng, A, Ban, -100_000, 1, "thua", "C1", default);
        await vi.ChuyenChipAsync(Lieng, B, Ban, +100_000, 1, "thắng", "C2", default);

        Assert.Equal(200_000, vi.ChipCua(A, Ban));
        Assert.Equal(400_000, vi.ChipCua(B, Ban));
        Assert.Equal(viA, vi.SoDuCua(A));   // 🔴 ví KHÔNG được động giữa ván
        Assert.Equal(viB, vi.SoDuCua(B));
    }

    [Fact]
    public async Task Chot_van_qua_so_chip_dang_co_thi_bi_chan()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 100_000, "M1", default);

        var kq = await vi.ChuyenChipAsync(Lieng, A, Ban, -100_001, 1, "quá tay", "C1", default);

        Assert.True(kq.NotEnough);
        Assert.Equal(100_000, vi.ChipCua(A, Ban));
    }

    // ── Rời bàn ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 🔴 BÀI QUAN TRỌNG NHẤT CỦA TỆP NÀY.
    ///
    /// Client Go88 chỉ có nút MUA VÀO, không có nút rút chip về ví. Nếu server không tự trả thì
    /// tiền nằm lại trong SQL mãi mãi và người chơi không có bất kỳ đường nào đòi lại. Sổ sách
    /// vẫn cân, nên kiểu hỏng này KHÔNG lộ ra ở đối soát — nó chỉ lộ khi có người kêu mất tiền.
    /// </summary>
    [Fact]
    public async Task Roi_ban_thi_chip_ve_HET_ve_vi_khong_dong_nao_ket_lai()
    {
        var vi = Dung();
        var truoc = TongTien(vi);

        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);
        await vi.MuaChipAsync(Lieng, B, Ban, 300_000, "M2", default);
        await vi.ChuyenChipAsync(Lieng, A, Ban, -250_000, 1, "thua", "C1", default);
        await vi.ChuyenChipAsync(Lieng, B, Ban, +250_000, 1, "thắng", "C2", default);

        var rA = await vi.RutChipVeViAsync(Lieng, A, Ban, "R1", default);
        var rB = await vi.RutChipVeViAsync(Lieng, B, Ban, "R2", default);

        Assert.Equal(50_000, rA.DaRut);
        Assert.Equal(550_000, rB.DaRut);
        Assert.Equal(0, vi.TongChip);                  // 🔴 không một đồng nào kẹt
        Assert.Equal(truoc, TongTien(vi));             // 🔴 tổng không đổi
        Assert.Equal(vi.MacDinh - 250_000, vi.SoDuCua(A));
        Assert.Equal(vi.MacDinh + 250_000, vi.SoDuCua(B));
        _out.WriteLine($"A thua 250k, B thắng 250k — tổng vẫn {truoc:N0}, chip kẹt lại 0");
    }

    [Fact]
    public async Task Roi_ban_khi_da_chay_het_chip_la_duong_BINH_THUONG_khong_phai_loi()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 100_000, "M1", default);
        await vi.ChuyenChipAsync(Lieng, A, Ban, -100_000, 1, "cháy", "C1", default);

        var kq = await vi.RutChipVeViAsync(Lieng, A, Ban, "R1", default);

        Assert.True(kq.Ok);
        Assert.Equal(0, kq.DaRut);
    }

    [Fact]
    public async Task Giao_lai_lenh_rut_thi_KHONG_cong_hai_lan()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);

        await vi.RutChipVeViAsync(Lieng, A, Ban, "R1", default);
        var lan2 = await vi.RutChipVeViAsync(Lieng, A, Ban, "R1", default);

        Assert.True(lan2.DaGhiRoi);
        Assert.Equal(vi.MacDinh, vi.SoDuCua(A));
    }

    // ── Dọn chip kẹt lúc khởi động ────────────────────────────────────────────────────

    /// <summary>
    /// 🔴 Chip nằm trong SQL còn BÀN nằm trong RAM. Tiến trình chết giữa ván thì chip còn nguyên
    /// (đúng thiết kế) nhưng không còn bàn nào để rời, nên không ai gọi rút nữa. Không quét lúc
    /// khởi động thì mỗi lần server chết là một mớ tiền thật bị chôn.
    /// </summary>
    [Fact]
    public async Task Khoi_dong_lai_thi_chip_ket_duoc_TRA_HET_ve_vi()
    {
        var vi = Dung();
        var truoc = TongTien(vi);

        // Hai người đang ngồi, có chip trên bàn… rồi tiến trình chết. Không ai rút.
        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);
        await vi.MuaChipAsync(Lieng, B, Ban, 120_000, "M2", default);
        Assert.Equal(420_000, vi.TongChip);

        // Tiến trình mới lên.
        await new DonChipKet(vi, NullLogger<DonChipKet>.Instance).TraHetChipKetAsync(default);

        Assert.Equal(0, vi.TongChip);
        Assert.Equal(truoc, TongTien(vi));
        Assert.Equal(vi.MacDinh, vi.SoDuCua(A));
        Assert.Equal(vi.MacDinh, vi.SoDuCua(B));
        _out.WriteLine("420.000 chip kẹt đã về ví — không còn dòng nào");
    }

    /// <summary>
    /// Chạy quét hai lần (server khởi động lại hai lần liên tiếp) KHÔNG được cộng tiền hai lần.
    /// Lần hai không còn chip nên không có gì để trả — nhưng bài này vẫn cần, vì nó bắt được
    /// kiểu cài sai "trả theo số ghi nhận lúc đầu" thay vì theo số thật còn lại.
    /// </summary>
    [Fact]
    public async Task Quet_hai_lan_thi_KHONG_cong_tien_hai_lan()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 300_000, "M1", default);

        var don = new DonChipKet(vi, NullLogger<DonChipKet>.Instance);
        await don.TraHetChipKetAsync(default);
        var sauLan1 = vi.SoDuCua(A);
        await don.TraHetChipKetAsync(default);

        Assert.Equal(sauLan1, vi.SoDuCua(A));
        Assert.Equal(vi.MacDinh, vi.SoDuCua(A));
    }

    // ── Game KHÔNG có ví bàn ──────────────────────────────────────────────────────────

    /// <summary>
    /// Cào Rùa chốt trọn mỗi ván. Hỏi "số dư bàn" phải trả VÍ, không phải 0.
    /// 🔴 Trả 0 ở đây là bàn tưởng người chơi không có đồng nào và từ chối cho vào.
    /// </summary>
    [Fact]
    public async Task Game_khong_co_vi_ban_thi_so_du_ban_CHINH_LA_so_du_vi()
    {
        var vi = Dung();
        Assert.Equal(vi.MacDinh, await vi.GetTableBalanceAsync(CaoRua, A, Ban, default));
    }

    [Fact]
    public async Task Game_co_vi_ban_thi_so_du_ban_la_SO_CHIP_chu_khong_phai_vi()
    {
        var vi = Dung();
        await vi.MuaChipAsync(Lieng, A, Ban, 250_000, "M1", default);
        Assert.Equal(250_000, await vi.GetTableBalanceAsync(Lieng, A, Ban, default));
    }

    /// <summary>
    /// 🔴 Game chưa khai PHẢI NÉM, không được lặng lẽ trả false. Thêm một game tố mới mà quên
    /// khai thì nó sẽ chạy như game không chip — tức trừ thẳng vào ví thật giữa ván — và lỗi đó
    /// chỉ lộ ra sau khi đã có người mất tiền.
    /// </summary>
    [Fact]
    public void Game_chua_khai_thi_NEM_chu_khong_doan()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => SqlWallet.CoViBan(99_999));
        Assert.Contains("Chưa khai game", ex.Message);
    }

    // ── Móc trả chip khi nhả ghế ──────────────────────────────────────────────────────

    /// <summary>Bàn tối giản chỉ để soi móc trả chip — không luật, không pha.</summary>
    // ⚠️ Phải ghi đủ đường dẫn: bên trong lớp con của GameTable thì `GameId` trỏ vào THUỘC TÍNH
    // kế thừa chứ không phải lớp hằng cùng tên ở CardGame.Contracts.
    private sealed class BanThu(long rid)
        : CardGame.Server.Table.GameTable(rid, CardGame.Contracts.GameId.LiengGo88, 100, 4)
    {
        protected override object? TinNguoiRoiBan(CardGame.Server.Table.Seat s) => null;
        protected override void OnWake() { }
        protected override void OnSleep() { }
        public override void Tick(DateTime now) { }
    }

    /// <summary>
    /// 🔴 Ghế chỉ được nhả ở ĐÚNG HAI chỗ, và CẢ HAI phải trả chip.
    ///
    /// Đường "bấm thoát" thì hiển nhiên. Đường "rớt mạng quá ân hạn" mới là đường dễ quên, mà
    /// với Liêng thì ghế bị giữ cũng đồng nghĩa chip bị giữ — quên là tiền của người mất mạng
    /// nằm lại trên bàn, và họ KHÔNG có nút nào để đòi.
    /// </summary>
    [Fact]
    public void Ca_HAI_duong_nha_ghe_deu_tra_chip_ve_vi()
    {
        // (a) bấm thoát
        var daTra = new List<long>();
        var ban = new BanThu(1) { TraChipVeVi = daTra.Add };
        ban.TrySit(500_001, "A", null, 0);
        ban.Leave(500_001);
        Assert.Equal([500_001], daTra);

        // (b) rớt mạng quá ân hạn
        var daTra2 = new List<long>();
        var ban2 = new BanThu(2) { TraChipVeVi = daTra2.Add };
        var ghe = ban2.TrySit(500_002, "B", null, 0);
        Assert.NotNull(ghe);
        ghe.DanhDauVang(DateTime.UtcNow.AddMinutes(-5));
        var thuHoi = ban2.ThuHoiGheHetAnHan(DateTime.UtcNow, TimeSpan.FromSeconds(60));

        Assert.Single(thuHoi);
        Assert.Equal([500_002], daTra2);
        _out.WriteLine("cả hai đường nhả ghế đều gọi trả chip — không đường nào bị bỏ sót");
    }

    /// <summary>
    /// Game KHÔNG có ví bàn để móc là <c>null</c>, và nhả ghế phải chạy bình thường chứ không nổ.
    /// </summary>
    [Fact]
    public void Khong_cam_moc_thi_nha_ghe_van_chay_binh_thuong()
    {
        var ban = new BanThu(3);
        ban.TrySit(500_003, "C", null, 0);
        ban.Leave(500_003);
        Assert.Equal(0, ban.SeatedCount);
    }

    // ── Chốt ván game có ví bàn: chip đổi chủ, VÍ KHÔNG ĐỘNG ─────────────────────────

    /// <summary>
    /// 🔴 Bộ ghi sổ phải rẽ đúng đường theo game. Cào Rùa chốt trọn mỗi ván nên tiền đi ví ra
    /// ví; Liêng thì trong ván chỉ có CHIP đổi chủ, ví hoàn toàn không động. Đi nhầm đường là
    /// trừ thẳng ví thật giữa ván trong khi chip vẫn nằm nguyên trên bàn — tiền tính HAI LẦN.
    /// </summary>
    [Fact]
    public async Task Chot_van_game_co_vi_ban_thi_chuyen_CHIP_va_KHONG_dung_vi()
    {
        var vi = new ViGia();
        await vi.MuaChipAsync(Lieng, A, Ban, 500_000, "M1", default);
        await vi.MuaChipAsync(Lieng, B, Ban, 500_000, "M2", default);
        var viA = vi.SoDuCua(A);
        var viB = vi.SoDuCua(B);

        var soCai = new CardGame.Server.SoCai.SoCaiVan(
            vi, new CardGame.Server.Table.TableRegistry(),
            NullLogger<CardGame.Server.SoCai.SoCaiVan>.Instance);

        await soCai.GhiAsync(Lieng, new CardGame.Server.SoCai.SettlementRequest(
            RoundId: 1,
            Thu: [new CardGame.Server.SoCai.MoneyMove(0, A, -100_000, "Lieng thua")],
            Chia: [new CardGame.Server.SoCai.KhoanChia(1, B, 100_000)],
            RakeRate: 0.04), Ban);

        // 🔴 VÍ KHÔNG ĐƯỢC ĐỘNG MỘT ĐỒNG.
        Assert.Equal(viA, vi.SoDuCua(A));
        Assert.Equal(viB, vi.SoDuCua(B));

        // Chip đổi chủ, trừ đúng phần phế 4%.
        Assert.Equal(400_000, vi.ChipCua(A, Ban));
        Assert.Equal(500_000 + 96_000, vi.ChipCua(B, Ban));
        _out.WriteLine("chip 500k/500k → 400k/596k, phế 4.000 ở lại nhà cái, ví KHÔNG đổi");
    }

    /// <summary>Và game KHÔNG có ví bàn thì vẫn phải đi đường ví như cũ.</summary>
    [Fact]
    public async Task Chot_van_game_khong_co_vi_ban_thi_van_di_duong_VI()
    {
        var vi = new ViGia();
        var truoc = vi.SoDuCua(A);

        var soCai = new CardGame.Server.SoCai.SoCaiVan(
            vi, new CardGame.Server.Table.TableRegistry(),
            NullLogger<CardGame.Server.SoCai.SoCaiVan>.Instance);

        await soCai.GhiAsync(CaoRua, new CardGame.Server.SoCai.SettlementRequest(
            RoundId: 1,
            Thu: [new CardGame.Server.SoCai.MoneyMove(0, A, -100_000, "CaoRua thua")],
            Chia: [new CardGame.Server.SoCai.KhoanChia(1, B, 100_000)],
            RakeRate: 0.04), Ban);

        Assert.Equal(truoc - 100_000, vi.SoDuCua(A));
        Assert.Equal(0, vi.TongChip);          // không đụng tới chip
    }
}

using System.Text.Json;
using CardGame.Server.Games.Lieng.State;
using CardGame.Server.Simms;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// BÀN LIÊNG — vòng đời ván và HÌNH DẠNG GÓI GỬI XUỐNG.
///
/// ── VÌ SAO KIỂM HÌNH DẠNG GÓI, KHÔNG CHỈ KIỂM LUẬT ─────────────────────────────────────────
/// Luật đã có bộ kiểm riêng (<c>LiengHandTests</c> 22.100 bộ bài, <c>LiengBettingTests</c> fuzz
/// 20.000 ván). Thứ CHƯA ai kiểm là tầng dây — và đó lại là chỗ client Go88 hỏng IM LẶNG nhất:
/// nó không báo lỗi khi thiếu ô, nó chỉ ném TypeError giữa chừng rồi treo bàn, hoặc lọt qua chốt
/// vì <c>0 != undefined</c> là TRUE trong JavaScript.
///
/// Nên các bài dưới đây đọc THẲNG gói đã dựng và chốt từng ô một.
/// Hợp đồng đầy đủ: <c>docs/GO88-LIENG-GOI-GUI.md</c>.
/// </summary>
public class LiengBanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const long Cuoc = 100;
    private const long A = 800_100_001;
    private const long B = 800_100_002;

    private static SimmsOptions Opt() => new()
    {
        GameId = CardGame.Contracts.GameId.LiengGo88,
        GidGiaoThuc = 5,
    };

    private static SimmsLiengTable DungBan(int soGhe = 5) =>
        new(55, "Lieng#0", Cuoc, soGhe, Opt());

    /// <summary>Đọc một gói ẩn danh thành JSON để soi từng ô như client thật sự thấy.</summary>
    private static JsonElement Doc(object goi) =>
        JsonDocument.Parse(JsonSerializer.Serialize(goi)).RootElement;

    // ── Bộ bàn sảnh ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// 16 bàn rid 55–70 theo đúng quy luật rút từ dữ liệu client.
    /// 🔴 Và KHÔNG chép lỗi gõ của Go88 ở bàn rid 58 (<c>mM = 5000</c> trong khi <c>b = 500</c>).
    /// </summary>
    [Fact]
    public void Bo_ban_sanh_dung_16_ban_va_KHONG_chep_loi_go_cua_Go88()
    {
        var ds = new LiengGame(Opt()).BanSanhMacDinh();
        long[] muc = [100, 500, 1000, 2000, 5000, 10000, 20000, 50000];

        Assert.Equal(16, ds.Count);
        for (var i = 0; i < ds.Count; i++)
        {
            Assert.Equal(55 + i, ds[i].Rid);
            Assert.Equal("Lieng#" + i, ds[i].TenBan);
            Assert.Equal(muc[i / 2], ds[i].Cuoc);
            Assert.Equal(i % 2 == 0 ? 5 : 9, ds[i].SoGhe);
            Assert.True(ds[i].CoDinh);
        }

        // Bàn rid 58 phải theo ĐÚNG quy luật, không theo con số lệch trong dữ liệu gốc.
        var ban58 = ds.Single(x => x.Rid == 58);
        Assert.Equal(500, ban58.Cuoc);
        Assert.Equal(5000, new LiengGame(Opt()).TienToiThieuDeNgoi(ban58.Cuoc));  // 10× cược
        _out.WriteLine("16 bàn khớp quy luật; rid 58 lấy theo quy luật, không theo lỗi gõ");
    }

    [Fact]
    public void Muc_mua_chip_la_10_lan_va_50_lan_muc_cuoc()
    {
        var g = new LiengGame(Opt());
        var ban = (SimmsLiengTable)g.DungBan(new ThamSoBan(55, "Lieng#0", 1000, 5));

        Assert.Equal(10_000, ban.MinBuyIn);
        Assert.Equal(50_000, ban.MaxBuyIn);   // 50 × 1.000
        Assert.Equal(10_000, ban.MuaChipToiThieu);
        Assert.Equal(50_000, ban.MuaChipToiDa);
    }

    /// <summary>
    /// 🔴 Hai ô này &gt; 0 là điều kiện để client dựng nổi bảng chọn mức mua chip. Ba Cây trả 0
    /// và đó là đúng — nó không có ví bàn. Liêng trả 0 là người chơi không mua được chip và
    /// KHÔNG có lỗi nào hiện ra.
    /// </summary>
    [Fact]
    public void Ban_Lieng_PHAI_khai_muc_mua_chip_lon_hon_0()
    {
        var ban = (SimmsLiengTable)new LiengGame(Opt()).DungBan(new ThamSoBan(55, "x", Cuoc, 5));
        Assert.True(ban.MuaChipToiThieu > 0);
        Assert.True(ban.MuaChipToiDa > ban.MuaChipToiThieu);
    }

    // ── Một ván trọn vẹn ──────────────────────────────────────────────────────────────

    /// <summary>Dựng bàn, cho hai người ngồi với chip, chạy tới pha cược.</summary>
    private static SimmsLiengTable BanDangCuoc(long chipA = 5000, long chipB = 5000)
    {
        var ban = DungBan();
        ban.TrySit(A, "AnhA", null, chipA);
        ban.TrySit(B, "AnhB", null, chipB);
        ban.GhiViThat(A, 1_000_000);
        ban.GhiViThat(B, 1_000_000);

        var t = DateTime.UtcNow;
        ban.Nhip(t);                       // Chờ → mời sẵn sàng
        ban.SanSang(A, "AnhA");
        ban.SanSang(B, "AnhB");
        ban.Nhip(t);                       // → đếm ngược
        ban.Nhip(t.AddSeconds(8));         // → chia bài
        return ban;
    }

    [Fact]
    public void Chay_tron_mot_van_thi_TIEN_KHONG_SINH_KHONG_MAT()
    {
        // 🔴 Đo TỔNG TÀI SẢN, không đo mỗi chip trên ghế: lúc đang cược thì một phần tiền nằm
        // trong NỒI chứ không nằm trên ghế, nên so chip-trên-ghế trước và sau là so hai thứ
        // khác nhau. Bản đầu của bài này so như vậy và suýt che mất một lỗi mất tiền thật.
        const long VonMoiNguoi = 5000;
        var truoc = VonMoiNguoi * 2;

        var ban = BanDangCuoc(VonMoiNguoi, VonMoiNguoi);

        // Cả hai đều trong ván sau khi chia bài.
        Assert.Equal(2, ban.Seats.Count(s => !s.IsEmpty && ban.DangTrongVan(s.AccountId)));

        ban.Nhip(DateTime.UtcNow.AddSeconds(11));      // khung mở vòng

        // Ai đang tới lượt thì người đó úp bài ⇒ người còn lại thắng ngay.
        var kq = ban.NguoiChoiHanhDong(A, LiengHanhDong.Up);
        if (!kq.HopLe) kq = ban.NguoiChoiHanhDong(B, LiengHanhDong.Up);
        Assert.True(kq.HopLe, $"úp bài bị từ chối: {kq.TuChoi}");

        var sau = ban.Seats.Where(s => !s.IsEmpty).Sum(s => s.Balance);

        // Tổng chip chỉ hụt đúng phần PHẾ, không hơn.
        var phe = (long)Math.Floor(Cuoc * SimmsLiengTable.PheNhaCai);
        Assert.InRange(truoc - sau, 0, phe + 1);
        _out.WriteLine($"tổng chip {truoc:N0} → {sau:N0}, hụt ≤ phế {phe}");
    }

    // ── Hình dạng gói 702 ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 🔴 <c>fP</c> phải NẰM NGOÀI mảng <c>ps</c>. Client duyệt <c>ps</c> rồi gọi RIÊNG cho
    /// <c>fP</c>; nhét vào cả hai là hai hộp điểm chồng nhau, hai lần tiếng thắng, hai MoneyUI.
    /// </summary>
    [Fact]
    public void Goi_702_co_fP_NGOAI_mang_ps_va_du_o_cho_MOI_nguoi()
    {
        var ban = BanDangCuoc();
        ban.Nhip(DateTime.UtcNow.AddSeconds(11));
        foreach (var acc in new[] { A, B })
        {
            var kq = ban.NguoiChoiHanhDong(acc, LiengHanhDong.Up);
            if (kq.HopLe) break;
        }

        var goi = ban.KetQuaVanVuaXong;
        Assert.NotNull(goi);
        var j = Doc(goi);

        Assert.Equal(702, j.GetProperty("cmd").GetInt32());
        var fP = j.GetProperty("fP");
        var ps = j.GetProperty("ps");

        // fP KHÔNG được xuất hiện lại trong ps.
        var uidFp = fP.GetProperty("uid").GetString();
        foreach (var x in ps.EnumerateArray())
            Assert.NotEqual(uidFp, x.GetProperty("uid").GetString());

        // Mọi người — kể cả người thua — phải đủ các ô hỏng-im-lặng.
        foreach (var x in ps.EnumerateArray().Append(fP))
        {
            foreach (var o in new[] { "uid", "iw", "m", "mX", "rM", "rh", "cs", "cb", "pS" })
                Assert.True(x.TryGetProperty(o, out _), $"thiếu ô {o}");

            // rh phải nằm trong 0..12 — quá 12 là hộp điểm vẽ sprite RỖNG, không báo lỗi.
            Assert.InRange(x.GetProperty("rh").GetInt32(), 0, 12);
        }

        // pots là MẢNG, mỗi nồi có m + uid.
        var pots = j.GetProperty("pots");
        Assert.True(pots.GetArrayLength() >= 1);
        foreach (var n in pots.EnumerateArray())
        {
            Assert.True(n.GetProperty("m").GetInt64() > 0);
            Assert.False(string.IsNullOrEmpty(n.GetProperty("uid").GetString()));
        }

        _out.WriteLine($"702: fP ngoài ps, {ps.GetArrayLength()} người trong ps, {pots.GetArrayLength()} nồi");
    }

    // ── Hình dạng ô mô tả người (cmd 202 / 200) ───────────────────────────────────────

    /// <summary>
    /// 🔴 Ba ô dễ quên nhất, cả ba đều hỏng im lặng:
    ///   · <c>As</c> thiếu ⇒ VÀO BÀN LÀ SẬP (gán thuộc tính lên <c>undefined</c>).
    ///   · <c>rM</c> thiếu ⇒ nút mua chip báo "không đủ tiền" VĨNH VIỄN.
    ///   · <c>pi</c> thiếu ⇒ <c>0 != undefined</c> là TRUE nên bộ lọc "ai đang chơi" mất tác dụng.
    /// </summary>
    [Fact]
    public void Mo_ta_nguoi_co_du_As_rM_pi_va_cac_o_bat_buoc()
    {
        var ban = BanDangCuoc();
        var ghe = ban.Seats.First(s => !s.IsEmpty);
        var j = Doc(ban.MoTaNguoi(ghe, ghe.AccountId));

        foreach (var o in new[] { "uid", "dn", "sit", "m", "As", "rM", "C", "r", "pi", "pS", "cb", "cs", "fc" })
            Assert.True(j.TryGetProperty(o, out _), $"thiếu ô {o}");

        Assert.Equal(JsonValueKind.Object, j.GetProperty("As").ValueKind);   // cái VỎ bắt buộc
        Assert.Equal(1_000_000, j.GetProperty("rM").GetInt64());            // ví THẬT, không phải chip
        Assert.True(j.GetProperty("pi").GetBoolean());
        Assert.Equal(3, j.GetProperty("cs").GetArrayLength());               // chính chủ thấy bài mình
    }

    /// <summary>Người KHÁC không bao giờ được thấy bài của mình — client có sẵn hàm dựng.</summary>
    [Fact]
    public void Nguoi_khac_KHONG_thay_bai_cua_minh()
    {
        var ban = BanDangCuoc();
        var ghe = ban.Seats.First(s => !s.IsEmpty && s.AccountId == A);
        var j = Doc(ban.MoTaNguoi(ghe, choAi: B));      // B nhìn bài của A

        Assert.Equal(0, j.GetProperty("cs").GetArrayLength());
    }

    // ── Lật bài (cmd 709) ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Trần 2 lá PHẢI do server giữ: client có lệch một (<c>&lt;= 2</c> ở một chỗ, <c>&gt;= 2</c>
    /// ở chỗ khác) nên client bị sửa có thể gửi lá thứ ba.
    /// </summary>
    [Fact]
    public void Lat_bai_toi_da_HAI_la_va_chi_la_cua_chinh_minh()
    {
        var ban = BanDangCuoc();
        ban.Nhip(DateTime.UtcNow.AddSeconds(11));

        var jA = Doc(ban.MoTaNguoi(ban.Seats.First(s => s.AccountId == A), A));
        var baiA = jA.GetProperty("cs").EnumerateArray().Select(x => x.GetInt32()).ToArray();

        Assert.True(ban.LatMotLa(A, baiA[0]));
        Assert.False(ban.LatMotLa(A, baiA[0]), "lật lại cùng một lá phải bị chặn");
        Assert.True(ban.LatMotLa(A, baiA[1]));
        Assert.False(ban.LatMotLa(A, baiA[2]), "lá thứ ba phải bị chặn");

        // Lá không phải của mình: lấy một mã chắc chắn không nằm trong bài A.
        var laLa = Enumerable.Range(0, 52).First(x => !baiA.Contains(x));
        Assert.False(ban.LatMotLa(A, laLa), "lá không phải của mình phải bị chặn");
    }

    // ── Khung mở vòng ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// 🔴 Khung <c>701</c> MỞ VÒNG không được mang <c>fP</c>. Chính nhánh không-<c>fP</c> của
    /// client mới gọi <c>flipAllCard()</c> — thứ bật nút lật bài. Gửi kèm <c>fP</c> ngay từ khung
    /// đầu là người chơi KHÔNG BAO GIỜ lật được lá nào, và không có lỗi nào hiện ra.
    /// </summary>
    [Fact]
    public void Khung_mo_vong_KHONG_mang_fP()
    {
        var ban = BanDangCuoc();
        ban.Nhip(DateTime.UtcNow.AddSeconds(11));     // khung mở vòng đã phát

        var moVong = ban.DungGoiChuyenLuot(khoanVuaDi: null);
        Assert.NotNull(moVong);
        var j = Doc(moVong);

        Assert.Equal(701, j.GetProperty("cmd").GetInt32());
        Assert.True(j.TryGetProperty("tP", out var tP), "thiếu tP — nút hành động không bao giờ bật");
        Assert.False(string.IsNullOrEmpty(tP.GetProperty("uid").GetString()));
        Assert.False(j.TryGetProperty("fP", out _), "khung mở vòng KHÔNG được mang fP");

        // Còn khung SAU một hành động thì PHẢI có fP, đủ bốn ô.
        var ghe = ban.Seats.First(s => !s.IsEmpty).Index;
        var sauHanhDong = Doc(ban.DungGoiChuyenLuot(ghe)!);
        Assert.True(sauHanhDong.TryGetProperty("tP", out _));
        var fP = sauHanhDong.GetProperty("fP");
        foreach (var o in new[] { "uid", "cb", "m", "pS" })
            Assert.True(fP.TryGetProperty(o, out _), $"fP thiếu ô {o}");

        _out.WriteLine("701 mở vòng: chỉ tP · 701 sau hành động: tP + fP{uid,cb,m,pS}");
    }
}

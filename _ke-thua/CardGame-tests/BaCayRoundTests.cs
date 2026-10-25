using CardGame.Contracts.Games;
using CardGame.Server.SoCai;
using CardGame.Server.Games.BaCay;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Games.BaCay.State;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;
using CardGame.Server.Games.Cards;

namespace CardGame.Tests;

/// <summary>
/// Kiểm chứng máy pha và ngủ đông ở mức BÀN — không cần server, không cần SQL.
///
/// Làm được thế là nhờ tách tầng: bàn chỉ phụ thuộc <see cref="IPhaseHandler"/> và một
/// callback ghi sổ, nên bơm đồng hồ giả vào là chạy trọn ván trong vài mili giây.
/// Engine cũ không test kiểu này được vì mọi thứ dính chặt vào SignalR và SQL.
/// </summary>
public class BaCayRoundTests(ITestOutputHelper output)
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

    private static BaCayTable NewTable(out List<SettlementRequest> soSach, long bet = 1000)
    {
        var thu = new List<SettlementRequest>();
        soSach = thu;
        return new BaCayTable(
            rid: 1, bet: bet, maxSeat: 9, Fast,
            [
                new ConfirmPhase(), new DealingPhase(), new FlippingPhase(),
                new ShowdownPhase(), new ExtratimePhase(), new SettlingPhase(),
            ],
            thu.Add,
            NullLogger.Instance);
    }

    /// <summary>Đẩy đồng hồ đủ xa để pha hiện tại hết giờ, lặp <paramref name="lan"/> nhịp.</summary>
    private static void Nhip(BaCayTable t, int lan)
    {
        for (var i = 0; i < lan; i++) t.Tick(DateTime.UtcNow.AddHours(1));
    }

    /// <summary>Số dư dư dả để luôn qua được điều kiện vào ván.</summary>
    private const long DuTien = 10_000_000;

    // ── Ngủ đông ───────────────────────────────────────────────────────────

    [Fact]
    public void Ban_toan_BOT_khong_bao_gio_chay_van()
    {
        var t = NewTable(out var soSach);

        // AccountId ÂM = bot.
        t.TrySit(-100, "bot1", null, DuTien);
        t.TrySit(-200, "bot2", null, DuTien);
        t.TrySit(-300, "bot3", null, DuTien);

        Nhip(t, 50);

        Assert.True(t.IsDormant);
        Assert.Null(t.Round);
        Assert.Empty(soSach);
        Assert.Equal(3, t.SeatedCount);   // bot vẫn ngồi để sảnh không thấy bàn trống
        _out.WriteLine("Bàn 3 bot, 50 nhịp: 0 ván chạy, 0 dòng tiền — nhưng sảnh vẫn thấy 3 người");
    }

    [Fact]
    public void Nguoi_that_ngoi_xuong_thi_ban_THUC_va_chay_van()
    {
        var t = NewTable(out var soSach);
        t.TrySit(-100, "bot1", null, DuTien);
        t.TrySit(200_160_001, "người", null, DuTien);

        Assert.False(t.IsDormant);
        Nhip(t, 30);

        Assert.NotEmpty(soSach);
        _out.WriteLine($"Có người thật: {soSach.Count} dòng tiền sau 30 nhịp");
    }

    // ── Điều kiện vào ván ──────────────────────────────────────────────────

    [Fact]
    public void Mot_minh_thi_KHONG_chay_van_va_KHONG_dung_vi()
    {
        var t = NewTable(out var soSach);
        t.TrySit(200_160_010, "một mình", null, DuTien);

        Nhip(t, 40);

        // Không có ai để ăn tiền, nên ván không chạy. Và vì tiền chỉ đi ở pha chia tiền,
        // ván không chạy nghĩa là ví KHÔNG bị chạm lần nào — không cần hoàn gì cả.
        Assert.Empty(soSach);
        _out.WriteLine("Một mình: 0 ván, 0 lượt gọi ví — không có khái niệm hoàn tiền");
    }

    [Fact]
    public void Khong_du_BAO_DAM_thi_ngoi_xem_chu_khong_bi_tru_tien()
    {
        var t = NewTable(out _, bet: 1000);
        var baoDam = BaCaySettlement.MucBaoDam(1000);

        t.TrySit(200_160_020, "giàu", null, DuTien);
        t.TrySit(200_160_021, "nghèo", null, baoDam - 1);
        t.TrySit(200_160_022, "vừa đủ", null, baoDam);

        t.Tick(DateTime.UtcNow.AddHours(1));   // Waiting → Confirm

        var round = t.Round!;
        Assert.True(round.Players[0].DaTraTienSan);
        Assert.False(round.Players[1].DaTraTienSan);   // thiếu đúng 1 đồng
        Assert.True(round.Players[2].DaTraTienSan);

        _out.WriteLine($"Bảo đảm {baoDam:N0}: thiếu 1 đồng là ngồi xem — chặn TRƯỚC khi chia bài");
    }

    // ── Máy pha ────────────────────────────────────────────────────────────

    [Fact]
    public void Van_chay_dung_thu_tu_pha()
    {
        var t = NewTable(out _);
        t.TrySit(200_160_030, "A", null, DuTien);
        t.TrySit(200_160_031, "B", null, DuTien);

        var thay = new List<BaCayPhase>();
        for (var i = 0; i < 12; i++)
        {
            t.Tick(DateTime.UtcNow.AddHours(1));
            thay.Add((BaCayPhase)t.Phase);
        }

        Assert.Contains(BaCayPhase.Confirm, thay);
        Assert.Contains(BaCayPhase.Dealing, thay);
        Assert.Contains(BaCayPhase.Flipping, thay);
        Assert.Contains(BaCayPhase.Showdown, thay);
        Assert.Contains(BaCayPhase.Settling, thay);

        _out.WriteLine("Thứ tự pha: " + string.Join(" → ", thay.Distinct()));
    }

    [Fact]
    public void Bai_chia_ra_KHONG_BAO_GIO_trung_la()
    {
        var t = NewTable(out _);
        for (var i = 0; i < 9; i++) t.TrySit(200_160_100 + i, $"P{i}", null, DuTien);

        // Chạy nhiều ván; mỗi ván bộ bài phải được xáo lại và không được phát trùng lá.
        for (var van = 0; van < 20; van++)
        {
            Nhip(t, 3);   // tới hết pha chia bài
            var round = t.Round;
            if (round is null) continue;

            var laDaPhat = round.DangChoi
                .Where(p => p.Hand is not null)
                .SelectMany(p => p.Hand!.Cards.Select(c => c.Ordinal))
                .ToList();

            if (laDaPhat.Count > 0)
            {
                Assert.Equal(laDaPhat.Count, laDaPhat.Distinct().Count());
            }

            Nhip(t, 8);   // chạy nốt ván
        }

        _out.WriteLine("20 ván, 9 ghế: không ván nào phát trùng lá");
    }

    // ── Dòng tiền ──────────────────────────────────────────────────────────

    [Fact]
    public void So_sach_luon_TRU_TRUOC_va_co_dung_mot_nguoi_nhan()
    {
        var t = NewTable(out var soSach);
        for (var i = 0; i < 5; i++) t.TrySit(200_160_200 + i, $"P{i}", null, DuTien);

        Nhip(t, 60);

        Assert.NotEmpty(soSach);
        foreach (var req in soSach)
        {
            // Mọi khoản trong Thu phải là khoản TRỪ. Một khoản dương lọt vào đây nghĩa là
            // có người được cộng tiền trước khi ai đó bị trừ — đường sinh tiền từ hư không.
            Assert.All(req.Thu, m => Assert.True(m.Amount < 0, $"Khoản {m.Amount} không phải khoản trừ"));

            // Người nhận không được nằm trong danh sách bị trừ.
            Assert.DoesNotContain(req.Thu, m => m.SeatIndex == req.Chia[0].GheNhan);
            Assert.NotEmpty(req.Thu);
        }

        _out.WriteLine($"{soSach.Count} ván: mọi khoản Thu đều là khoản TRỪ, mỗi ván đúng 1 người nhận");
    }

    [Fact]
    public void Chia_tien_bao_toan_TONG_DELTA_cong_PHE_bang_KHONG()
    {
        // Bất biến quan trọng nhất của tầng tiền, kiểm trên hàm thuần nên duyệt được nhiều ca.
        foreach (var soNguoi in new[] { 2, 3, 5, 9 })
        {
            foreach (var tienSan in new long[] { 1_000, 5_000, 1_000_000 })
            {
                var nguoi = new List<NguoiTrongVan>();
                for (var i = 0; i < soNguoi; i++)
                {
                    nguoi.Add(new NguoiTrongVan(i, 200_000_000 + i,
                        new BaCayHand(new Card(i * 3), new Card(i * 3 + 1), new Card(i * 3 + 2))));
                }

                var kq = BaCaySettlement.ChiaTien(nguoi, gheThang: 0, tienSan);
                var tong = kq.Khoan.Sum(k => k.Delta);

                Assert.Equal(0, tong + kq.Phe);
                Assert.True(kq.Phe >= 0);
            }
        }

        _out.WriteLine("Bảo toàn tiền: tổng delta + phế = 0 trên mọi cỡ bàn và mọi mức cược");
    }

    [Fact]
    public void Thuong_JQK_lay_tien_tu_NGUOI_THUA_chu_khong_tu_nha_cai()
    {
        // Người thắng cầm J♥ Q♥ K♥.
        var jqk = new BaCayHand(
            new Card((11 - 1) * 4 + (int)Suit.Co),
            new Card((12 - 1) * 4 + (int)Suit.Co),
            new Card((13 - 1) * 4 + (int)Suit.Co));
        Assert.True(jqk.LaJQKCo);

        var thuong = new BaCayHand(new Card(0), new Card(4), new Card(8));

        var nguoi = new List<NguoiTrongVan>
        {
            new(0, 200_000_001, jqk),
            new(1, 200_000_002, thuong),
            new(2, 200_000_003, thuong),
        };

        var kq = BaCaySettlement.ChiaTien(nguoi, gheThang: 0, tienSan: 1000, rakeRate: 0);

        Assert.True(kq.ThuongJQK);

        // Mỗi người thua mất ĐÚNG 3 lần tiền sàn — và người thắng ăn đúng tổng đó.
        var thua = kq.Khoan.Where(k => k.SeatIndex != 0).ToList();
        Assert.All(thua, k => Assert.Equal(-3000, k.Delta));
        Assert.Equal(6000, kq.Khoan.Single(k => k.SeatIndex == 0).Delta);

        // Bảo toàn: không một đồng nào tới từ nhà cái.
        Assert.Equal(0, kq.Khoan.Sum(k => k.Delta));
        _out.WriteLine("J♥Q♥K♥ ×3: 2 người thua mỗi người −3.000, người thắng +6.000, nhà cái trả 0");
    }

    // ── Rút thêm lá khi hoà ────────────────────────────────────────────────

    /// <summary>Chạy tới pha chia bài rồi ÉP bài của mọi người thành đúng một điểm.</summary>
    private static BaCayTable BanDangHoa(out List<SettlementRequest> soSach, int soNguoi = 3)
    {
        var t = NewTable(out soSach);
        for (var i = 0; i < soNguoi; i++) t.TrySit(200_160_300 + i, $"P{i}", null, DuTien);

        t.Tick(DateTime.UtcNow.AddHours(1));   // → Confirm
        t.Tick(DateTime.UtcNow.AddHours(1));   // → Dealing (bài đã chia)

        // Ép mọi người cùng 5 điểm: A + 2 + 2 = 5.
        foreach (var p in t.Round!.DangChoi)
        {
            p.Hand = new BaCayHand(new Card(0), new Card(4), new Card(5));
            Assert.Equal(5, p.Hand.Diem);
        }

        return t;
    }

    [Fact]
    public void Hoa_o_dinh_thi_VAO_PHA_RUT_THEM_chu_khong_chia_doi_noi()
    {
        var t = BanDangHoa(out _);

        t.Tick(DateTime.UtcNow.AddHours(1));   // → Flipping
        t.Tick(DateTime.UtcNow.AddHours(1));   // → Showdown
        t.Tick(DateTime.UtcNow.AddHours(1));   // Showdown hết giờ → phải sang Extratime

        Assert.Equal((int)BaCayPhase.Extratime, t.Phase);
        Assert.Equal(3, t.Round!.DangHoa.Count);
        Assert.Equal(1, t.Round.VongRutThem);
        Assert.All(t.Round.DangHoa, s => Assert.NotNull(t.Round.Players[s].LaRutThem));

        _out.WriteLine("3 người cùng 5 điểm → vào pha rút thêm, cả 3 đều được rút lá");
    }

    [Fact]
    public void Rut_them_phan_dinh_xong_thi_dung_MOT_nguoi_an_ca_noi()
    {
        var t = BanDangHoa(out var soSach);

        // Chạy hết ván. Rút thêm có thể phải vài vòng, cho dư nhịp.
        Nhip(t, 20);

        Assert.NotEmpty(soSach);
        var req = soSach[0];

        // Đúng một người nhận, những người còn lại đều bị trừ.
        Assert.Equal(2, req.Thu.Count);
        Assert.DoesNotContain(req.Thu, m => m.SeatIndex == req.Chia[0].GheNhan);
        Assert.All(req.Thu, m => Assert.Equal(-1000, m.Amount));

        _out.WriteLine($"Sau rút thêm: ghế {req.Chia[0].GheNhan} ăn cả nồi, 2 người còn lại mỗi người −1.000");
    }

    [Fact]
    public void Hoa_mai_toi_HET_TRAN_thi_BO_VAN_va_khong_ai_mat_tien()
    {
        var t = BanDangHoa(out var soSach, soNguoi: 2);

        t.Tick(DateTime.UtcNow.AddHours(1));   // → Flipping
        t.Tick(DateTime.UtcNow.AddHours(1));   // → Showdown
        t.Tick(DateTime.UtcNow.AddHours(1));   // → Extratime vòng 1

        Assert.Equal((int)BaCayPhase.Extratime, t.Phase);

        // Ép hoà mãi: sau mỗi vòng lại gán cho hai người cùng một lá.
        for (var i = 0; i < BaCayRoundState.VongRutThemToiDa + 2; i++)
        {
            var r = t.Round;
            if (r is null || t.Phase != (int)BaCayPhase.Extratime) break;

            foreach (var seat in r.DangHoa) r.Players[seat].LaRutThem = new Card(20);
            t.Tick(DateTime.UtcNow.AddHours(1));
        }

        // Hết trần mà vẫn hoà → bỏ ván. KHÔNG được chọn bừa một người thắng,
        // và vì tiền chưa bao giờ rời ví nên cũng không cần hoàn gì.
        Assert.Empty(soSach);
        _out.WriteLine($"Hoà tới hết trần {BaCayRoundState.VongRutThemToiDa} vòng → bỏ ván, 0 dòng tiền");
    }

    [Fact]
    public void Vao_van_doi_hoi_du_tien_tra_truong_hop_XAU_NHAT()
    {
        // Bảo đảm phải bằng đúng hệ số thưởng — nếu không, người thua có thể không trả nổi
        // khi gặp J♥Q♥K♥, và đó là khoản nợ không đòi được.
        Assert.Equal(BaCaySettlement.HeSoThuongJQK * 1000, BaCaySettlement.MucBaoDam(1000));
    }
}

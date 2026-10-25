using CardGame.Server.Games.BaCay.Rules;
using Xunit;
using Xunit.Abstractions;
using CardGame.Server.Games.Cards;

namespace CardGame.Tests;

/// <summary>
/// Luật chấm bài Cào Rùa, kiểm bằng <b>duyệt cạn toàn bộ 22.100 bộ ba lá</b>.
///
/// Duyệt cạn chứ không lấy mẫu: bộ bài chỉ có 22.100 tổ hợp, chạy hết mất vài chục mili giây,
/// và đây là thứ trực tiếp quyết định tiền. Lấy mẫu ngẫu nhiên ở chỗ này là tự nguyện không
/// biết về những ô mình chưa chạm.
/// </summary>
public class BaCayHandTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static IEnumerable<BaCayHand> MoiBoBaLa()
    {
        for (var i = 0; i < 52; i++)
            for (var j = i + 1; j < 52; j++)
                for (var k = j + 1; k < 52; k++)
                    yield return new BaCayHand(new Card(i), new Card(j), new Card(k));
    }

    private static Card La(int rank, Suit suit) => new((rank - 1) * 4 + (int)suit);

    // ── Chấm điểm ──────────────────────────────────────────────────────────

    [Theory]
    // 10, J, Q, K = 0 điểm; A = 1 điểm.
    [InlineData(10, 11, 12, 0)]            // 0+0+0 = 0 (nhưng là 10+J+Q nên KHÔNG Ba Tây)
    [InlineData(1, 1, 1, 3)]               // A+A+A = 3
    [InlineData(9, 9, 9, 7)]               // 27 → 7
    [InlineData(9, 10, 13, 9)]             // 9+0+0 = 9, điểm cao nhất
    [InlineData(5, 5, 10, 0)]              // 10 → 0, điểm bét
    [InlineData(2, 3, 4, 9)]
    public void Cham_diem_dung_luat_Go88(int r1, int r2, int r3, int diemMongDoi)
    {
        var h = new BaCayHand(La(r1, Suit.Bich), La(r2, Suit.Tep), La(r3, Suit.Ro));
        Assert.Equal(diemMongDoi, h.Diem);
    }

    [Fact]
    public void Diem_luon_nam_trong_0_den_9_va_0_la_BET_khong_phai_10()
    {
        // ⚠ Đây là chỗ khác biến thể cũ: bản cũ quy tổng 0 thành 10 và coi 10 là cao nhất.
        // Cào Rùa KHÔNG thế — 0 là "bù", thua tất.
        var thay = new HashSet<int>();
        foreach (var h in MoiBoBaLa()) { Assert.InRange(h.Diem, 0, 9); thay.Add(h.Diem); }

        Assert.Equal(10, thay.Count);      // đủ mặt 0..9

        var bu = new BaCayHand(La(10, Suit.Bich), La(11, Suit.Tep), La(12, Suit.Ro));
        var chin = new BaCayHand(La(9, Suit.Bich), La(10, Suit.Tep), La(13, Suit.Ro));
        Assert.True(BaCayHand.Compare(chin, bu) > 0);
        _out.WriteLine("0 điểm là bét bảng, 9 là đỉnh — đúng luật Cào Rùa, khác hẳn bản cũ");
    }

    // ── Ba Tây ─────────────────────────────────────────────────────────────

    [Fact]
    public void Ba_Tay_dung_bang_220_bo_va_luon_thang_moi_diem()
    {
        var baTay = MoiBoBaLa().Where(h => h.Rank == HandRank.BaTay).ToList();

        // 12 lá tây (J,Q,K × 4 chất) chọn 3 = C(12,3) = 220.
        Assert.Equal(220, baTay.Count);

        // Ba Tây phải thắng MỌI bài thường, kể cả 9 điểm.
        var chinNut = new BaCayHand(La(9, Suit.Bich), La(10, Suit.Tep), La(13, Suit.Ro));
        Assert.Equal(9, chinNut.Diem);
        foreach (var h in baTay) Assert.True(BaCayHand.Compare(h, chinNut) > 0);

        _out.WriteLine($"Ba Tây: {baTay.Count} bộ, thắng cả 9 nút");
    }

    [Fact]
    public void Ba_Tay_gap_nhau_thi_HOA_de_con_rut_them_la()
    {
        var a = new BaCayHand(La(11, Suit.Bich), La(12, Suit.Bich), La(13, Suit.Bich));
        var b = new BaCayHand(La(11, Suit.Tep), La(12, Suit.Tep), La(13, Suit.Tep));

        // Hoà ở đây KHÔNG phải chia đôi — nó là tín hiệu "phải rút thêm lá".
        Assert.Equal(0, BaCayHand.Compare(a, b));
    }

    // ── Thưởng J♥ Q♥ K♥ ────────────────────────────────────────────────────

    [Fact]
    public void JQK_Co_chi_co_DUNG_MOT_bo_trong_ca_bo_bai()
    {
        var thuong = MoiBoBaLa().Where(h => h.LaJQKCo).ToList();

        Assert.Single(thuong);
        Assert.Equal(HandRank.BaTay, thuong[0].Rank);

        var tyLe = 1.0 / 22_100;
        _out.WriteLine($"J♥Q♥K♥: đúng 1/22.100 bộ = {tyLe:P4} — hiếm tới mức không thể là nguồn rò tiền");
    }

    [Fact]
    public void Ba_Tay_khac_chat_thi_KHONG_duoc_tinh_thuong()
    {
        // Đủ ba lá tây nhưng không đủ ba lá cơ → vẫn Ba Tây, KHÔNG thưởng.
        var h = new BaCayHand(La(11, Suit.Co), La(12, Suit.Co), La(13, Suit.Bich));
        Assert.Equal(HandRank.BaTay, h.Rank);
        Assert.False(h.LaJQKCo);
    }

    // ── Lá rút thêm khi hoà ────────────────────────────────────────────────

    [Fact]
    public void La_rut_them_xep_dung_K_Q_J_10_nho_hon_A_nho_hon_2_den_9()
    {
        // Luật Go88 ghi: K = Q = J = 10 < A < 2 < … < 9.
        foreach (var r in new[] { 10, 11, 12, 13 })
        {
            Assert.Equal(0, BaCayHand.DiemLaRutThem(La(r, Suit.Bich)));
        }

        Assert.Equal(1, BaCayHand.DiemLaRutThem(La(1, Suit.Bich)));
        for (var r = 2; r <= 9; r++)
        {
            Assert.Equal(r, BaCayHand.DiemLaRutThem(La(r, Suit.Bich)));
        }

        // Bốn lá 10/J/Q/K bằng nhau tuyệt đối, và đều thua Át.
        Assert.True(BaCayHand.DiemLaRutThem(La(1, Suit.Bich)) > BaCayHand.DiemLaRutThem(La(13, Suit.Co)));
        _out.WriteLine("Lá rút thêm xếp theo ĐIỂM của lá — không phải một luật thứ hai cần nhớ riêng");
    }

    [Fact]
    public void Chat_bai_KHONG_bao_gio_anh_huong_ket_qua()
    {
        // Cào Rùa không có vảy, không có Át Rô — chất chỉ để vẽ.
        // Đổi chất mà đổi kết quả là dấu hiệu luật cũ còn sót lại.
        foreach (var r1 in new[] { 1, 5, 9, 11 })
        {
            foreach (var r2 in new[] { 2, 7, 13 })
            {
                var a = new BaCayHand(La(r1, Suit.Bich), La(r2, Suit.Bich), La(3, Suit.Bich));
                var b = new BaCayHand(La(r1, Suit.Co), La(r2, Suit.Ro), La(3, Suit.Tep));
                Assert.Equal(a.Diem, b.Diem);
                Assert.Equal(a.Rank, b.Rank);
                Assert.Equal(0, BaCayHand.Compare(a, b));
            }
        }
    }

    // ── Bất biến của phép so ───────────────────────────────────────────────

    [Fact]
    public void Phep_so_nhat_quan_tren_toan_bo_22100_bo()
    {
        var tatCa = MoiBoBaLa().ToList();
        Assert.Equal(22_100, tatCa.Count);

        // Đối xứng ngược: so xuôi và so ngược phải trái dấu nhau.
        // Lấy mẫu thưa vì 22.100² là 488 triệu cặp — quá nhiều cho một bài kiểm đơn vị.
        for (var i = 0; i < tatCa.Count; i += 37)
        {
            for (var j = 0; j < tatCa.Count; j += 53)
            {
                var xuoi = BaCayHand.Compare(tatCa[i], tatCa[j]);
                var nguoc = BaCayHand.Compare(tatCa[j], tatCa[i]);
                Assert.Equal(Math.Sign(xuoi), -Math.Sign(nguoc));
            }
        }

        var soBaTay = tatCa.Count(h => h.Rank == HandRank.BaTay);
        _out.WriteLine($"Duyệt cạn {tatCa.Count:N0} bộ: {soBaTay} Ba Tây, 1 bộ J♥Q♥K♥, điểm luôn 0..9");
    }
}

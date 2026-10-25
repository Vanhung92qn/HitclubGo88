using CardGame.Server.Games.Cards;
using CardGame.Server.Games.MauBinh.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// BỘ CHẤM CHI MẬU BINH — đối chiếu từng ván với CHÍNH bộ chấm của client.
///
/// ── VÌ SAO ĐỐI CHIẾU, KHÔNG VIẾT LẠI KỲ VỌNG ────────────────────────────────────────────
/// Nhãn "Cù lũ / Thùng / Sảnh…" trên màn hình do CLIENT tự chấm
/// (<c>MauBinhCheckCard.getMark</c>, gọi ở <c>MauBinhController.js:1568</c>), còn mũi tên
/// thắng/thua do SERVER gửi. Hai bên chấm lệch nhau là màn hình TỰ MÂU THUẪN — nhãn ghi
/// "Cù lũ" mà mũi tên lại thua một "Thùng" — và không có lỗi nào bắn ra.
///
/// Viết kỳ vọng bằng tay trong test thì bản test sẽ sai theo đúng cách bản C# sai. Nên tệp
/// dữ liệu <c>du-lieu/maubinh-mark.txt</c> được sinh bằng cách CHẠY THẲNG tệp JS của client
/// (<c>tools/sinh-mark-maubinh.js</c>). Cùng kỷ luật đã dùng cho bộ sinh nước đi TLMN.
///
/// Sinh lại khi client đổi: <c>node tools/sinh-mark-maubinh.js 200000</c>
/// </summary>
public class MauBinhChiTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static string DuongDuLieu()
    {
        var d = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && d is not null; i++)
        {
            var t = Path.Combine(d, "du-lieu", "maubinh-mark.txt");
            if (File.Exists(t)) return t;
            d = Path.GetDirectoryName(d);
        }
        // Chạy từ thư mục project lúc phát triển.
        return Path.Combine("du-lieu", "maubinh-mark.txt");
    }

    [Fact]
    public void Trung_khit_bo_cham_bai_cua_client()
    {
        var tep = DuongDuLieu();
        Assert.True(File.Exists(tep),
            $"Chưa có {tep}. Sinh bằng: node tools/sinh-mark-maubinh.js 200000");

        var lech = new List<string>();
        var soVan = 0;
        var theoHang = new Dictionary<HangChi, int>();

        foreach (var dong in File.ReadLines(tep))
        {
            if (string.IsNullOrWhiteSpace(dong)) continue;
            var p = dong.Split('|');
            var bai = p[0].Split(',').Select(x => new Card(int.Parse(x))).ToArray();
            var mongDoi = int.Parse(p[1]);

            var thucTe = MauBinhChi.Mark(bai);
            soVan++;

            var h = MauBinhChi.Hang(thucTe);
            theoHang[h] = theoHang.GetValueOrDefault(h) + 1;

            if (thucTe != mongDoi && lech.Count < 20)
                lech.Add($"{p[0]}  [{string.Join(' ', bai)}]  client={mongDoi} ta={thucTe}");
        }

        _out.WriteLine($"  đã đối chiếu {soVan:N0} ván");
        foreach (var (h, n) in theoHang.OrderByDescending(x => x.Value))
            _out.WriteLine($"    {h,-14} {n,7:N0}");

        // 🔴 Phủ đủ mọi hạng. Thiếu một hạng nghĩa là bộ dữ liệu không chạm tới nhánh đó, và
        // bài kiểm này "xanh" mà không hề kiểm nhánh ấy — đúng kiểu phép kiểm tự biến mình
        // thành đồ trang trí.
        foreach (HangChi h in Enum.GetValues<HangChi>())
            Assert.True(theoHang.GetValueOrDefault(h) > 0, $"bộ dữ liệu KHÔNG có ván nào hạng {h}");

        Assert.True(lech.Count == 0,
            $"{lech.Count} ván chấm lệch client:\n  " + string.Join("\n  ", lech));
    }

    /// <summary>
    /// 🔴 Chốt riêng cái KỲ QUẶC của client, để không ai "sửa cho đúng luật" rồi làm server
    /// cãi nhau với nhãn trên màn hình: thùng phá sảnh <c>A-2-3-4-5</c> ra <b>558</b> — TPS
    /// LỚN NHẤT — trong khi cùng bộ đó ở dạng sảnh thường lại là sảnh NHỎ NHẤT (277).
    /// </summary>
    [Fact]
    public void Giu_nguyen_cho_ky_quac_cua_client_ve_TPS_At_thap()
    {
        Card L(int rank, int suit) => new((rank - 1) * 4 + suit);

        var tpsAtThap = new[] { L(1, 0), L(2, 0), L(3, 0), L(4, 0), L(5, 0) };
        var tpsCao = new[] { L(10, 0), L(11, 0), L(12, 0), L(13, 0), L(1, 0) };
        var sanhAtThap = new[] { L(1, 0), L(2, 1), L(3, 0), L(4, 0), L(5, 0) };
        var sanhCao = new[] { L(10, 0), L(11, 1), L(12, 0), L(13, 0), L(1, 0) };

        Assert.Equal(558, MauBinhChi.Mark(tpsAtThap));   // 544 + 14 — kỳ quặc, cố ý giữ
        Assert.Equal(558, MauBinhChi.Mark(tpsCao));
        Assert.Equal(277, MauBinhChi.Mark(sanhAtThap));  // sảnh nhỏ nhất
        Assert.Equal(286, MauBinhChi.Mark(sanhCao));     // sảnh lớn nhất
    }

    /// <summary>
    /// So chi: bằng mark thì so lá lẻ, hoà tuyệt đối trả 0.
    /// Lấy thẳng ván THẬT trong bản bắt gói làm mẫu — xem docs/GO88-MAUBINH-HOP-DONG.md §2.
    /// </summary>
    [Fact]
    public void So_chi_khop_van_that_tren_day()
    {
        Card[] C(params int[] o) => o.Select(x => new Card(x)).ToArray();

        // gamedev6886 vs hjsio9e, gói 602 đầu tiên. sc thật: [-1, -1, +1]
        var aChi0 = C(46, 30, 18, 10, 6);     // Q♦ 8♦ 5♦ 3♦ 2♦ — Thùng
        var aChi1 = C(16, 9, 5, 23, 20);      // 5♠ 3♣ 2♣ 6♥ 6♠ — đôi 6
        var aChi2 = C(3, 51, 37);             // A♥ K♥ 10♣
        var bChi0 = C(29, 28, 14, 13, 12);    // 8♣ 8♠ 4♦ 4♣ 4♠ — Cù lũ
        var bChi1 = C(26, 17, 7, 39, 38);     // 7♦ 5♣ 2♥ 10♥ 10♦ — đôi 10
        var bChi2 = C(0, 47, 40);             // A♠ Q♥ J♠

        Assert.Equal(HangChi.Thung, MauBinhChi.Hang(MauBinhChi.Mark(aChi0)));
        Assert.Equal(HangChi.CuLu, MauBinhChi.Hang(MauBinhChi.Mark(bChi0)));

        Assert.True(MauBinhChi.SoSanh(aChi0, bChi0) < 0, "chi dưới: Thùng phải thua Cù lũ");
        Assert.True(MauBinhChi.SoSanh(aChi1, bChi1) < 0, "chi giữa: đôi 6 phải thua đôi 10");
        Assert.True(MauBinhChi.SoSanh(aChi2, bChi2) > 0, "chi trên: A-K phải thắng A-Q");
    }

    [Fact]
    public void Hoa_tuyet_doi_tra_0()
    {
        Card L(int rank, int suit) => new((rank - 1) * 4 + suit);
        var a = new[] { L(5, 0), L(5, 1), L(9, 2) };
        var b = new[] { L(5, 2), L(5, 3), L(9, 0) };
        Assert.Equal(0, MauBinhChi.SoSanh(a, b));
    }
}

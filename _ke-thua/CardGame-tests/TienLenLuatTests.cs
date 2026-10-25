using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// LUẬT TIẾN LÊN — đối chiếu từng ca với CHÍNH bộ luật của client Go88.
///
/// ── VÌ SAO PHẢI ĐỐI CHIẾU VỚI CLIENT ────────────────────────────────────────────────────
/// Client Go88 KHOÁ CỨNG nước đi chứ không chỉ gợi ý: nó bôi xám TOÀN BỘ bài trên tay, chỉ mở
/// những lá nằm trong một nước hợp lệ, TỰ BỎ CHỌN mọi lá còn xám và ẨN nút Đánh nếu không còn
/// nước nào (<c>TLMNRemakeController.js:820-838</c>).
/// ⇒ Luật backend lệch một nhánh là người chơi <b>BẤM KHÔNG ĐƯỢC</b>, và không một lỗi nào bắn ra.
///
/// Bộ luật cũ ở <c>BettingGame.BotBrain</c> từng đối chiếu 4,3 triệu nước — nhưng với ENGINE
/// CŨ, mà engine cũ mã hoá lá lệch 13 bậc so với Go88. Phép kiểm đó không nói gì về client.
///
/// Dữ liệu sinh bằng: <c>node tools/sinh-luat-tlmn.js 300000</c>
/// </summary>
public class TienLenLuatTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    /// <summary>Tên loại của client → loại của ta.</summary>
    private static readonly Dictionary<string, TienLenBo> Doi = new()
    {
        ["KHONG"] = TienLenBo.Khong,
        ["SINGLE"] = TienLenBo.La,
        ["PAIRS"] = TienLenBo.Doi,
        ["THREE_OF_A_KIND"] = TienLenBo.Ba,
        ["FOUR_OF_A_KIND"] = TienLenBo.TuQuy,
        ["STRAIGHT"] = TienLenBo.Sanh,
        ["THREE_PAIRS_STRAIGHT"] = TienLenBo.BaDoiThong,
        ["FOUR_PAIRS_STRAGHT"] = TienLenBo.BonDoiThong,
    };

    private static string DuongDuLieu()
    {
        var d = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && d is not null; i++)
        {
            var t = Path.Combine(d, "du-lieu", "tlmn-phanloai.txt");
            if (File.Exists(t)) return t;
            d = Path.GetDirectoryName(d);
        }
        return Path.Combine("du-lieu", "tlmn-phanloai.txt");
    }

    [Fact]
    public void Phan_loai_trung_khit_client_Go88()
    {
        var tep = DuongDuLieu();
        Assert.True(File.Exists(tep), $"Chưa có {tep}. Sinh bằng: node tools/sinh-luat-tlmn.js 300000");

        var lech = new List<string>();
        var coY = 0;
        var soCa = 0;
        var theoLoai = new Dictionary<TienLenBo, int>();

        foreach (var dong in File.ReadLines(tep))
        {
            if (string.IsNullOrWhiteSpace(dong)) continue;
            var p = dong.Split('|');
            var bai = p[0].Split(',').Select(x => new Card(int.Parse(x))).ToArray();

            Assert.True(Doi.TryGetValue(p[1], out var mongDoi), $"loại lạ từ client: {p[1]}");
            var thucTe = TienLenLuat.PhanLoai(bai);
            soCa++;
            theoLoai[thucTe] = theoLoai.GetValueOrDefault(thucTe) + 1;

            if (thucTe == mongDoi) continue;

            // ── KHÔNG CÒN CHỖ NÀO ĐƯỢC PHÉP LỆCH ──────────────────────────────────────
            // Trước 2026-09-23 chỗ này có một ngoại lệ: client NHẬN đôi thông chứa đôi 2
            // (K-K-A-A-2-2) vì chốt loại heo của nó là MÃ CHẾT — `return` bên trong `forEach`
            // không làm gì cả. Backend từ chối theo quyết định của chủ dự án, nên bài kiểm
            // phải chừa ra đúng 3 ca đó.
            //
            // Nay CLIENT ĐÃ ĐƯỢC VÁ (TLMNRemakeCardsTypeHelper.js — đổi `forEach` thành vòng
            // lặp thật), nên hai bên khớp tuyệt đối và ngoại lệ biến mất. Giữ biến đếm để nếu
            // ai đó lỡ hoàn nguyên bản vá client thì bài này ĐỎ ngay, chứ không lặng lẽ lệch.
            var coHeo = bai.Any(TienLenLuat.LaHeo);
            var clientNhanDoiThong = mongDoi is TienLenBo.BaDoiThong or TienLenBo.BonDoiThong;
            if (coHeo && clientNhanDoiThong && thucTe == TienLenBo.Khong) { coY++; continue; }

            if (lech.Count < 20)
                lech.Add($"{p[0]}  [{string.Join(' ', bai)}]  client={p[1]} ta={thucTe}");
        }

        _out.WriteLine($"  đã đối chiếu {soCa:N0} ca");
        foreach (var (b, n) in theoLoai.OrderByDescending(x => x.Value))
            _out.WriteLine($"    {b,-14} {n,8:N0}");
        _out.WriteLine($"  ca client và ta bất đồng: {coY} (phải bằng 0 — client đã được vá)");

        // 🔴 Phủ đủ mọi loại. Thiếu một loại nghĩa là nhánh đó không hề được kiểm mà bài vẫn
        // xanh — đúng kiểu phép kiểm tự biến mình thành đồ trang trí.
        foreach (TienLenBo b in Enum.GetValues<TienLenBo>())
            Assert.True(theoLoai.GetValueOrDefault(b) > 0, $"bộ dữ liệu KHÔNG có ca nào loại {b}");

        // 🔴 Sau khi vá client thì KHÔNG còn ca nào được phép bất đồng. Khác 0 nghĩa là bản vá
        // client đã bị hoàn nguyên (hoặc bộ dữ liệu sinh từ client chưa vá) — và hậu quả thật
        // là người chơi bấm được một bộ mà server từ chối.
        Assert.True(coY == 0,
            $"{coY} ca client nhận mà ta từ chối — bản vá TLMNRemakeCardsTypeHelper.js còn nguyên không? " +
            "Sinh lại dữ liệu: node tools/sinh-luat-tlmn.js 300000");

        Assert.True(lech.Count == 0, $"{lech.Count} ca phân loại lệch client:\n  " + string.Join("\n  ", lech));
    }

    // ── So bài ─────────────────────────────────────────────────────────────────────────

    private static NuocDi N(params int[] o) => TienLenLuat.Doc([.. o.Select(x => new Card(x))]);

    /// <summary>code Go88 của lá theo bậc TLMN (3..15) và chất (0 bích .. 3 cơ).</summary>
    private static int C(int bac, int chat)
    {
        var rank = bac == 14 ? 1 : bac == 15 ? 2 : bac;
        return (rank - 1) * 4 + chat;
    }

    /// <summary>
    /// 🔴 BA DỊ THƯỜNG CÓ THẬT, cả engine cũ lẫn client Go88 đều vậy. Khoá lại để không ai
    /// "sửa cho hợp lý" rồi làm server lệch client.
    /// </summary>
    [Fact]
    public void Ba_di_thuong_cua_luat_chat()
    {
        var heoLe = N(C(15, 3));                                        // 2♥
        var doiHeo = N(C(15, 2), C(15, 3));                             // 2♦ 2♥
        var baDoiThong = N(C(3, 0), C(3, 1), C(4, 0), C(4, 1), C(5, 0), C(5, 1));
        var bonDoiThong = N(C(3, 0), C(3, 1), C(4, 0), C(4, 1), C(5, 0), C(5, 1), C(6, 0), C(6, 1));
        var tuQuy = N(C(13, 0), C(13, 1), C(13, 2), C(13, 3));          // tứ quý K

        Assert.Equal(TienLenBo.BaDoiThong, baDoiThong.Bo);
        Assert.Equal(TienLenBo.BonDoiThong, bonDoiThong.Bo);
        Assert.Equal(TienLenBo.TuQuy, tuQuy.Bo);

        // 1. Ba đôi thông chặt được HEO LẺ nhưng KHÔNG chặt được ĐÔI HEO.
        Assert.True(TienLenLuat.ChatDuoc(baDoiThong, heoLe), "3 đôi thông phải chặt được heo lẻ");
        Assert.False(TienLenLuat.ChatDuoc(baDoiThong, doiHeo), "3 đôi thông KHÔNG được chặt đôi heo");

        // 2. Tứ quý KHÔNG chặt được bốn đôi thông.
        Assert.False(TienLenLuat.ChatDuoc(tuQuy, bonDoiThong), "tứ quý KHÔNG được chặt 4 đôi thông");

        // 3. Bốn đôi thông chặt được tứ quý (chiều ngược lại).
        Assert.True(TienLenLuat.ChatDuoc(bonDoiThong, tuQuy), "4 đôi thông phải chặt được tứ quý");

        // Kèm: tứ quý chặt được cả heo lẻ lẫn đôi heo.
        Assert.True(TienLenLuat.ChatDuoc(tuQuy, heoLe));
        Assert.True(TienLenLuat.ChatDuoc(tuQuy, doiHeo));
    }

    /// <summary>
    /// 🔴 Át và heo nằm ở ordinal NHỎ NHẤT (0–3 và 4–7) vì mã hoá của ta trùng Go88. So
    /// <c>Card.Ordinal</c> thô cho kết quả NGƯỢC — đây là bài khoá chống việc đó.
    /// </summary>
    [Fact]
    public void Heo_va_At_manh_nhat_du_ordinal_nho_nhat()
    {
        var ba = N(C(3, 3));      // 3♥  — ordinal lớn
        var at = N(C(14, 0));     // A♠  — ordinal 0
        var heo = N(C(15, 0));    // 2♠  — ordinal 4

        Assert.True(new Card(C(3, 3)).Ordinal > new Card(C(15, 0)).Ordinal, "tiền đề: ordinal của 3♥ lớn hơn 2♠");

        Assert.True(TienLenLuat.ChatDuoc(at, ba), "A phải chặt được 3");
        Assert.True(TienLenLuat.ChatDuoc(heo, at), "2 phải chặt được A");
        Assert.False(TienLenLuat.ChatDuoc(ba, heo), "3 KHÔNG được chặt 2");
    }

    /// <summary>Sảnh và đôi thông phải CÙNG ĐỘ DÀI mới chặt được nhau.</summary>
    [Fact]
    public void Sanh_phai_cung_do_dai()
    {
        var sanh3 = N(C(3, 0), C(4, 0), C(5, 0));
        var sanh4Cao = N(C(6, 0), C(7, 0), C(8, 0), C(9, 0));
        var sanh3Cao = N(C(6, 0), C(7, 0), C(8, 0));

        Assert.False(TienLenLuat.ChatDuoc(sanh4Cao, sanh3), "sảnh 4 lá KHÔNG chặt được sảnh 3 lá");
        Assert.True(TienLenLuat.ChatDuoc(sanh3Cao, sanh3), "sảnh 3 lá cao hơn phải chặt được");
    }

    /// <summary>Sảnh và đôi thông KHÔNG được chứa heo.</summary>
    [Fact]
    public void Sanh_va_doi_thong_khong_chua_heo()
    {
        Assert.Equal(TienLenBo.Khong, TienLenLuat.PhanLoai([.. new[] { C(13, 0), C(14, 0), C(15, 0) }.Select(x => new Card(x))]));
        Assert.Equal(TienLenBo.Khong, TienLenLuat.PhanLoai(
            [.. new[] { C(13, 0), C(13, 1), C(14, 0), C(14, 1), C(15, 0), C(15, 1) }.Select(x => new Card(x))]));
    }

    /// <summary>
    /// 5 và 6 đôi thông KHÔNG phải bộ chặt — client không có kiểu nào nhận chúng, và luật chủ
    /// dự án xếp chúng vào ĂN TRẮNG. Bộ luật cũ ở BotBrain xếp chúng trên cả tứ quý; bê nguyên
    /// sang là bot đánh ra một bộ client không nhận và cả bàn đứng im.
    /// </summary>
    [Fact]
    public void Nam_va_sau_doi_thong_KHONG_phai_bo_danh_duoc()
    {
        var namDoi = new List<int>();
        for (var b = 3; b <= 7; b++) { namDoi.Add(C(b, 0)); namDoi.Add(C(b, 1)); }
        var sauDoi = new List<int>(namDoi) { C(8, 0), C(8, 1) };

        Assert.Equal(TienLenBo.Khong, TienLenLuat.PhanLoai([.. namDoi.Select(x => new Card(x))]));
        Assert.Equal(TienLenBo.Khong, TienLenLuat.PhanLoai([.. sauDoi.Select(x => new Card(x))]));
    }
}

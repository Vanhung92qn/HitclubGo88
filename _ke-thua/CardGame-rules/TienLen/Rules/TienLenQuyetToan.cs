using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.TienLen.Rules;

/// <summary>Kết quả tiền của một người sau một ván.</summary>
public sealed class KetQuaTien
{
    public required int Ghe { get; init; }

    /// <summary>Thứ hạng — ô <c>wI</c> trên dây. 1 = về nhất.</summary>
    public required int ThuHang { get; init; }

    /// <summary>Bài CÒN LẠI trên tay lúc chốt ván.</summary>
    public required IReadOnlyList<Card> ConLai { get; init; }

    /// <summary>Có bị chấm THỐI không — quyết định client bật hiệu ứng.</summary>
    public bool Thoi { get; init; }

    /// <summary>Cóng: không ra được lá nào cả ván (còn đủ 13 lá).</summary>
    public bool Cong { get; init; }

    /// <summary>Tiền biến động — ô <c>mX</c>. Đã trừ phế nếu thắng.</summary>
    public long MX { get; set; }
}

/// <summary>
/// Quyết toán một ván Tiến Lên Miền Nam.
///
/// ── NGUỒN CỦA TỪNG HỆ SỐ — ĐỪNG ĐỌC NHẦM CÁI NÀO ĐÃ ĐO CÁI NÀO CHƯA ─────────────────────
/// Bắt gói live 11 ván thật trên bàn <c>b = 2.000</c> (tệp
/// <c>C:\Go88Capture\captures\tlmn-vaban-20260923-204031.jsonl</c>, ngoài repo vì chứa uid):
///
/// <code>
///   ✅ ĐO ĐƯỢC                                       số ván
///      thua thường      1×  cược                       6
///      cóng             2×  cược                       3   (-5000 = 2× + heo đen 0,5×)
///      thối heo ĐỎ      1×  mỗi con                    2   (-6000 = 2× + 1×)
///      thối heo ĐEN     0,5× mỗi con                   2   (-4000 = 1× + 2×0,5×)
///      phế nhà cái      2%                             5 mốc
///
///   📋 LUẬT NHÀ, CHƯA ĐO (theo bảng luật chủ dự án cung cấp)
///      thối tứ quý          3×
///      thối ba đôi thông    1,5×
///      thối bốn đôi thông   3×
/// </code>
///
/// 🔴 Ba hệ số cuối KHÔNG phải đoán bừa: bảng luật của chủ dự án đã khớp dây ở <b>toàn bộ 5/5
/// điểm đo được</b>, nên nó là nguồn đã được kiểm chứng chứ không phải lời đồn. Dù vậy vẫn để
/// riêng nhãn 📋 — để sau này ai đọc cũng biết chỗ nào chắc, không ai tưởng nhầm là đã đo.
///
/// ── KHÔNG PHÂN BIỆT VỀ NHÌ / BA / BÉT ───────────────────────────────────────────────────
/// Khác Phỏm, luật TLMN của chủ dự án không có bảng thứ hạng. Mỗi người thua trả phần CỦA
/// CHÍNH MÌNH (nền + thối), người về nhất gom đủ rồi trừ phế. Bàn 3–4 người suy rộng tự nhiên
/// từ đó và vẫn bảo toàn. (Bàn 3–4 người ở Go88 lúc bắt gói không có ai vào nên chưa đo được.)
/// </summary>
public static class TienLenQuyetToan
{
    /// <summary>✅ Đo được: 2% trên 5 mốc (4000→3920 · 2000→1960 · 5000→4900 · 6000→5880).</summary>
    public const double PheNhaCai = 0.02;

    /// <summary>Số lá chia mỗi người. Giữ đủ từng ấy lá lúc chốt ván = CÓNG.</summary>
    public const int SoLaChia = 13;

    // Hệ số thối, tính theo LẦN TIỀN CƯỢC. Nhân 2 rồi chia 2 ở cuối để tránh số thực —
    // 0,5× và 1,5× là những chỗ số thực dễ sinh sai số một đơn vị.
    private const int NenThuong = 2;      // 1×   (đã nhân 2)
    private const int NenCong = 4;        // 2×
    private const int ThoiHeoDo = 2;      // 1×
    private const int ThoiHeoDen = 1;     // 0,5×
    private const int ThoiTuQuy = 6;      // 3×
    private const int ThoiBaDoiThong = 3; // 1,5×
    private const int ThoiBonDoiThong = 6;// 3×

    /// <summary>
    /// Có bị chấm THỐI không — <b>chép đúng <c>checkThoi</c> của client</b>
    /// (<c>TLMNRemakeController.js:1443-1453</c>): còn heo, HOẶC còn tứ quý, HOẶC còn ba đôi
    /// thông.
    ///
    /// 🔴 PHẢI TRÙNG CLIENT. Client tự chấm cờ này để bật hiệu ứng "THỐI" trên màn hình; nếu
    /// backend tính tiền thối ở những ván client không bật hiệu ứng (hoặc ngược lại) thì màn
    /// hình và số tiền nói hai chuyện khác nhau mà không có lỗi nào.
    ///
    /// ⚠️ Chú ý <c>hasDoiThong</c> của client chấm theo BẬC và KHÔNG loại heo
    /// (<c>TienLenUtil.js:30-49</c>) — khác luật ra bài của ta. Vô hại: hễ còn heo thì nhánh
    /// đầu đã trả <c>true</c> rồi.
    /// </summary>
    public static bool CoThoi(IReadOnlyList<Card> conLai)
    {
        if (conLai.Any(TienLenLuat.LaHeo)) return true;

        var dem = DemTheoBac(conLai);
        if (dem.Values.Any(n => n >= 4)) return true;
        return SoDoiThongDaiNhat(dem) >= 3;
    }

    /// <summary>Tiền thối, tính bằng NỬA lần cược (nhân đôi để khỏi dùng số thực).</summary>
    private static int ThoiNuaLan(IReadOnlyList<Card> conLai)
    {
        var tong = 0;

        foreach (var c in conLai.Where(TienLenLuat.LaHeo))
            tong += c.Suit is Suit.Ro or Suit.Co ? ThoiHeoDo : ThoiHeoDen;

        var dem = DemTheoBac(conLai);
        tong += dem.Values.Count(n => n >= 4) * ThoiTuQuy;

        // 📋 Luật nhà: lấy bộ đôi thông DÀI NHẤT, không cộng dồn cả 3 lẫn 4 đôi thông.
        var doiThong = SoDoiThongDaiNhat(dem);
        if (doiThong >= 4) tong += ThoiBonDoiThong;
        else if (doiThong == 3) tong += ThoiBaDoiThong;

        return tong;
    }

    private static Dictionary<int, int> DemTheoBac(IReadOnlyList<Card> bai)
    {
        var d = new Dictionary<int, int>();
        foreach (var c in bai)
        {
            var b = TienLenLuat.Bac(c);
            d[b] = d.GetValueOrDefault(b) + 1;
        }
        return d;
    }

    /// <summary>
    /// Chuỗi đôi liên tiếp DÀI NHẤT (theo bậc). Chép cách chấm của client: chỉ xét bậc nào có
    /// ≥ 2 lá, KHÔNG loại heo.
    /// </summary>
    private static int SoDoiThongDaiNhat(Dictionary<int, int> dem)
    {
        var doi = dem.Where(x => x.Value >= 2).Select(x => x.Key).OrderBy(x => x).ToArray();
        int dai = 0, hienTai = 0;
        for (var i = 0; i < doi.Length; i++)
        {
            hienTai = i > 0 && doi[i] == doi[i - 1] + 1 ? hienTai + 1 : 1;
            if (hienTai > dai) dai = hienTai;
        }
        return dai;
    }

    /// <summary>
    /// Quyết toán. <paramref name="nguoi"/> gồm mọi người trong ván, kèm bài CÒN LẠI và thứ hạng.
    /// </summary>
    public static KetQuaTien[] Tinh(IReadOnlyList<(int Ghe, int ThuHang, IReadOnlyList<Card> ConLai)> nguoi, long cuoc)
    {
        if (nguoi.Count < 2) throw new ArgumentException("Tiến Lên cần ít nhất 2 người", nameof(nguoi));

        var kq = new KetQuaTien[nguoi.Count];
        long tongThu = 0;
        var iThang = -1;

        for (var i = 0; i < nguoi.Count; i++)
        {
            var (ghe, hang, conLai) = nguoi[i];
            var cong = conLai.Count == SoLaChia;

            kq[i] = new KetQuaTien
            {
                Ghe = ghe,
                ThuHang = hang,
                ConLai = conLai,
                Thoi = CoThoi(conLai),
                Cong = cong,
            };

            if (hang == 1) { iThang = i; continue; }

            var nuaLan = (cong ? NenCong : NenThuong) + ThoiNuaLan(conLai);
            var mat = nuaLan * cuoc / 2;
            kq[i].MX = -mat;
            tongThu += mat;
        }

        if (iThang < 0) throw new InvalidOperationException("Ván không có ai về nhất (wI = 1)");

        // 🔴 Phế CHỈ thu trên bên thắng — đã đo: người thua trả số chẵn (-4000, -2000, -6000),
        // người thắng nhận số đã trừ 2% (3920, 1960, 5880).
        kq[iThang].MX = tongThu - (long)Math.Floor(tongThu * PheNhaCai);

        return kq;
    }
}

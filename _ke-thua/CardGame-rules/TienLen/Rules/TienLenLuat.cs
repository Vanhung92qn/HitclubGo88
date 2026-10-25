using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.TienLen.Rules;

/// <summary>
/// Loại bộ bài Tiến Lên Miền Nam.
///
/// 🔴 CHỈ ĐÚNG BẢY loại này. Client Go88 không có kiểu nào cho <b>5 đôi thông</b> và
/// <b>6 đôi thông</b> — <c>getCardType</c> trả <c>undefined</c> và nút Đánh báo "Bài đánh
/// không hợp lệ" (<c>TLMNRemakeConstant.js:127-135</c> dừng ở <c>FOUR_PAIRS_STRAGHT = 7</c>).
/// Ở Go88 chúng là <b>bài tới trắng</b> lúc chia, không phải bộ chặt — khớp luật chủ dự án
/// cung cấp ("Ăn trắng: … 6 đôi thông &gt; 5 đôi thông &gt; 4 đôi thông có 3 bích &gt; …").
///
/// Bộ luật cũ ở <c>BettingGame.BotBrain</c> CÓ hai loại đó và xếp chúng trên cả tứ quý. Bê
/// nguyên sang là bot đánh ra một bộ mà client không nhận: cả bàn bị bôi xám hết bài, nút
/// Đánh bị ẩn, không ai đi được và không có lỗi nào bắn ra.
/// </summary>
public enum TienLenBo
{
    Khong = 0,
    La = 1,
    Doi = 2,
    Ba = 3,

    /// <summary>Tứ quý — bộ CHẶT.</summary>
    TuQuy = 4,

    /// <summary>Sảnh ≥ 3 lá liên tiếp, KHÔNG chứa heo.</summary>
    Sanh = 5,

    /// <summary>Ba đôi thông — bộ CHẶT.</summary>
    BaDoiThong = 6,

    /// <summary>Bốn đôi thông — bộ CHẶT.</summary>
    BonDoiThong = 7,
}

/// <summary>Một nước đi đã phân loại xong.</summary>
public readonly record struct NuocDi(TienLenBo Bo, int SoLa, int KhoaCaoNhat)
{
    public static readonly NuocDi BanTrong = new(TienLenBo.Khong, 0, 0);
    public bool HopLe => Bo != TienLenBo.Khong;
}

/// <summary>
/// Luật Tiến Lên Miền Nam — <b>bản dùng chung cho backend và bot</b>.
///
/// ── NGUỒN, VÀ MỨC ĐỘ CHẮC CHẮN CỦA TỪNG PHẦN ────────────────────────────────────────────
/// <list type="bullet">
/// <item><b><see cref="ChatDuoc"/></b> bê nguyên ngữ nghĩa từ
///   <c>BettingGame.BotBrain/TienLen/TienLenRules.cs:92-126</c>, và đã được ĐO trùng khít với
///   chính bộ luật của client Go88 trên <b>764.324 ca</b> (phủ đủ 49 cặp loại bộ), 0 lệch.</item>
/// <item><b><see cref="PhanLoai"/></b> VIẾT MỚI — bộ cũ không có hàm phân loại nào
///   (<c>TienLenMove.Create</c> nhận loại bộ làm tham số). Chép đúng thứ tự thử của
///   <c>TLMNRemakeRecommendCardsHelper.getCardType</c>.</item>
/// <item><b>Mã hoá lá</b> VIẾT MỚI — xem <see cref="Bac"/>.</item>
/// </list>
///
/// ── BA DỊ THƯỜNG CÓ THẬT, cả hai bên đều vậy, ĐỪNG "SỬA" ────────────────────────────────
/// <list type="number">
/// <item>Ba đôi thông chặt được <b>heo lẻ</b> nhưng <b>KHÔNG</b> chặt được <b>đôi heo</b>.</item>
/// <item>Tứ quý <b>không</b> chặt được bốn đôi thông.</item>
/// <item>Bốn đôi thông <b>không</b> bị tứ quý chặt.</item>
/// </list>
/// </summary>
public static class TienLenLuat
{
    /// <summary>Lowest rank on the Tien Len scale — the three.</summary>
    public const int BacThapNhat = 3;

    public const int BacAt = 14;
    public const int BacHeo = 15;

    /// <summary>
    /// Bậc của lá theo thang TIẾN LÊN: <c>3 &lt; 4 &lt; … &lt; K &lt; A(14) &lt; 2(15)</c>.
    ///
    /// 🔴 BA THANG SỐ KHÁC NHAU, ĐỪNG GỘP:
    /// <list type="bullet">
    /// <item><see cref="Card.Rank"/> — 1..13 với Át = 1. Thang MÃ HOÁ, dùng để đọc/ghi lá.</item>
    /// <item><see cref="Card.Value"/> — điểm cộng của Ba Cây (10/J/Q/K đều = 10).</item>
    /// <item>Bậc này — thang ĐỘ LỚN của Tiến Lên.</item>
    /// </list>
    ///
    /// 🔴 VÀ ĐỪNG SO <see cref="Card.Ordinal"/> THÔ. Mã hoá của ta trùng khít Go88
    /// (<c>ordinal = (rank-1)*4 + suit</c> ⇔ <c>N = floor(code/4)+1</c>), nghĩa là Át nằm ở
    /// ordinal 0–3 và heo ở 4–7 — tức HAI LÁ MẠNH NHẤT lại có ordinal NHỎ NHẤT. So ordinal thô
    /// cho kết quả NGƯỢC.
    /// Bộ luật cũ so ordinal thô được vì engine cũ mã hoá khác hẳn (<c>rank = ordinal/4 + 3</c>,
    /// 3 bích = 0). Cùng một số nguyên là hai lá khác nhau ở hai hệ — lệch đúng 13 bậc.
    /// </summary>
    public static int Bac(Card c) => c.Rank switch
    {
        1 => BacAt,
        2 => BacHeo,
        _ => c.Rank,
    };

    /// <summary>
    /// Khoá so sánh tổng: bậc trước, chất sau. Chất <c>bích &lt; chuồn &lt; rô &lt; cơ</c> —
    /// khớp client (<c>GameCardSprite.js:184</c> <c>S = code%4 + 1</c>, nhãn ở <c>:218-220</c>).
    /// </summary>
    public static int Khoa(Card c) => Bac(c) * 4 + (int)c.Suit;

    public static bool LaHeo(Card c) => c.Rank == 2;

    /// <summary>Bộ CHẶT — chặt được heo / bộ khác loại.</summary>
    public static bool LaBoChat(TienLenBo b) =>
        b is TienLenBo.TuQuy or TienLenBo.BaDoiThong or TienLenBo.BonDoiThong;

    /// <summary>
    /// Thứ hạng giữa các bộ chặt: <c>3 đôi thông (1) &lt; tứ quý (2) &lt; 4 đôi thông (3)</c>.
    /// </summary>
    public static int HangBoChat(TienLenBo b) => b switch
    {
        TienLenBo.BaDoiThong => 1,
        TienLenBo.TuQuy => 2,
        TienLenBo.BonDoiThong => 3,
        _ => 0,
    };

    // ── Phân loại ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Phân loại một tập lá. Trả <see cref="TienLenBo.Khong"/> nếu không phải bộ hợp lệ.
    ///
    /// Thứ tự thử chép đúng <c>getCardType</c> của client
    /// (<c>TLMNRemakeRecommendCardsHelper.js:91-95</c>):
    /// <c>1 lá → đôi → ba → tứ quý → 3 đôi thông → sảnh → 4 đôi thông</c>.
    /// </summary>
    public static TienLenBo PhanLoai(IReadOnlyList<Card> bai)
    {
        if (bai is null || bai.Count == 0) return TienLenBo.Khong;

        // Sắp theo bậc rồi chất — client cũng sắp trước khi thử (`n.sortList`).
        var b = bai.OrderBy(Khoa).ToArray();

        if (b.Length == 1) return TienLenBo.La;
        if (b.Length == 2 && Bac(b[0]) == Bac(b[1])) return TienLenBo.Doi;
        if (b.Length == 3 && CungBac(b)) return TienLenBo.Ba;
        if (b.Length == 4 && CungBac(b)) return TienLenBo.TuQuy;
        if (LaDoiThong(b, 3)) return TienLenBo.BaDoiThong;
        if (LaSanh(b)) return TienLenBo.Sanh;
        if (LaDoiThong(b, 4)) return TienLenBo.BonDoiThong;

        return TienLenBo.Khong;
    }

    /// <summary>Phân loại rồi gói thành nước đi. Lá cao nhất tính theo <see cref="Khoa"/>.</summary>
    public static NuocDi Doc(IReadOnlyList<Card> bai)
    {
        var bo = PhanLoai(bai);
        return bo == TienLenBo.Khong
            ? NuocDi.BanTrong
            : new NuocDi(bo, bai.Count, bai.Max(Khoa));
    }

    private static bool CungBac(Card[] b)
    {
        for (var i = 1; i < b.Length; i++) if (Bac(b[i]) != Bac(b[0])) return false;
        return true;
    }

    /// <summary>Sảnh: ≥ 3 lá, bậc liên tiếp, KHÔNG lá nào là heo.</summary>
    private static bool LaSanh(Card[] b)
    {
        if (b.Length < 3) return false;
        for (var i = 0; i < b.Length - 1; i++)
        {
            if (LaHeo(b[i]) || LaHeo(b[i + 1])) return false;
            if (Bac(b[i]) + 1 != Bac(b[i + 1])) return false;
        }
        return true;
    }

    /// <summary>
    /// Đôi thông <paramref name="soDoi"/> đôi: đủ số lá, từng cặp cùng bậc, mỗi cặp hơn cặp
    /// trước đúng 1, và KHÔNG cặp nào là đôi heo.
    ///
    /// 🔴 CHỐT LOẠI HEO Ở ĐÂY LÀ CỐ Ý LỆCH CLIENT, chủ dự án đã quyết.
    /// Chốt loại heo của client là MÃ CHẾT: <c>t.forEach(function(t){ if (15 == t.N) return false; })</c>
    /// — <c>return</c> bên trong <c>forEach</c> không làm gì cả
    /// (<c>TLMNRemakeCardsTypeHelper.js:56-60</c> và <c>:62-68</c>). Nên client CHO ra đầu vòng
    /// bằng <c>K-K-A-A-2-2</c>.
    /// Nếu nhận thì <c>Q-Q-K-K-A-A-2-2</c> là bốn đôi thông CAO NHẤT có thể — không bộ nào chặt
    /// được, thành bài bất khả chiến bại. Engine cũ cấm hẳn
    /// (<c>BettingGame.TienLenMienNam/Models/CardHelper.cs:224-227</c>), luật dân gian cũng cấm.
    /// ⇒ Kèm theo quyết định này là một BẢN VÁ CLIENT (sửa chốt chết thành lọc thật), nếu không
    /// người chơi bấm được mà server từ chối.
    /// </summary>
    private static bool LaDoiThong(Card[] b, int soDoi)
    {
        if (b.Length != soDoi * 2) return false;

        for (var i = 0; i < soDoi; i++)
        {
            var x = b[i * 2];
            var y = b[i * 2 + 1];
            if (Bac(x) != Bac(y)) return false;
            if (LaHeo(x)) return false;                       // không đôi heo
            if (i > 0 && Bac(x) != Bac(b[(i - 1) * 2]) + 1) return false;
        }
        return true;
    }

    // ── So bài ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="nuoc"/> có chặn được <paramref name="tren"/> không.
    ///
    /// Bê nguyên ngữ nghĩa từ <c>BotBrain/TienLen/TienLenRules.cs:92-126</c>, đã ĐO trùng khít
    /// bộ luật client Go88 trên 764.324 ca.
    /// </summary>
    public static bool ChatDuoc(NuocDi nuoc, NuocDi tren)
    {
        if (!nuoc.HopLe) return false;
        if (tren.Bo == TienLenBo.Khong) return true;          // bàn trống — ra gì cũng được

        // Cùng loại: phải cùng độ dài (sảnh / đôi thông), rồi so lá cao nhất.
        if (nuoc.Bo == tren.Bo)
            return nuoc.SoLa == tren.SoLa && nuoc.KhoaCaoNhat > tren.KhoaCaoNhat;

        // Khác loại: chỉ bộ CHẶT mới nói chuyện được.
        if (!LaBoChat(nuoc.Bo)) return false;

        var trenLaHeoDon = tren.Bo == TienLenBo.La && tren.KhoaCaoNhat / 4 == BacHeo;
        var trenLaDoiHeo = tren.Bo == TienLenBo.Doi && tren.KhoaCaoNhat / 4 == BacHeo;

        // 🔴 DỊ THƯỜNG 1: ba đôi thông chặt được HEO LẺ nhưng KHÔNG chặt được ĐÔI HEO.
        // Cả engine cũ lẫn client Go88 đều vậy — client không có nhánh nào cho cặp đó
        // (TLMNRemakeRecommendCardsHelper.js:78-84 chỉ gọi getHigherPairs/Fours/FourPairs).
        if (nuoc.Bo == TienLenBo.BaDoiThong) return trenLaHeoDon;

        if (trenLaHeoDon || trenLaDoiHeo) return true;

        // Bộ chặt gặp bộ chặt.
        // 🔴 DỊ THƯỜNG 2 & 3 nằm trong bảng hạng: tứ quý (2) KHÔNG chặt được bốn đôi thông (3),
        // và ngược lại bốn đôi thông KHÔNG bị tứ quý chặt.
        if (!LaBoChat(tren.Bo)) return false;

        var a = HangBoChat(nuoc.Bo);
        var c = HangBoChat(tren.Bo);
        return a != c ? a > c : nuoc.KhoaCaoNhat > tren.KhoaCaoNhat;
    }
}

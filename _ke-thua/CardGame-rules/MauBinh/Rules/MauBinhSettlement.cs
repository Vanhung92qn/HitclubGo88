using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.MauBinh.Rules;

/// <summary>Bài 13 lá của một người, đã cắt thành ba chi.</summary>
/// <param name="ChiDuoi">5 lá, chi 0 — phải MẠNH nhất.</param>
/// <param name="ChiGiua">5 lá, chi 1.</param>
/// <param name="ChiTren">3 lá, chi 2 — phải YẾU nhất.</param>
public sealed record BaiXep(IReadOnlyList<Card> ChiDuoi, IReadOnlyList<Card> ChiGiua, IReadOnlyList<Card> ChiTren)
{
    public IReadOnlyList<Card> Chi(int i) => i switch
    {
        0 => ChiDuoi,
        1 => ChiGiua,
        _ => ChiTren,
    };

    /// <summary>13 lá theo đúng thứ tự đi trên dây (ô <c>cs</c>): dưới, giữa, trên.</summary>
    public IEnumerable<Card> TatCa => ChiDuoi.Concat(ChiGiua).Concat(ChiTren);

    /// <summary>
    /// Cắt 13 lá từ dây thành ba chi. <c>cs[0..4]</c> dưới · <c>cs[5..9]</c> giữa · <c>cs[10..12]</c> trên
    /// — đã kiểm bằng ván thật, xem docs/GO88-MAUBINH-HOP-DONG.md §2.
    /// </summary>
    public static BaiXep Tu13La(IReadOnlyList<Card> cs) => cs.Count != 13
        ? throw new ArgumentException($"Mậu Binh cần đúng 13 lá, nhận {cs.Count}", nameof(cs))
        : new BaiXep([.. cs.Take(5)], [.. cs.Skip(5).Take(5)], [.. cs.Skip(10).Take(3)]);

    /// <summary>
    /// Xếp SAI thứ tự (binh lủng): chi dưới phải ≥ chi giữa ≥ chi trên.
    ///
    /// 🔴 Server PHẢI tự kiểm, không tin client. Client có chặn nút "Xếp xong" khi lủng, nhưng
    /// client sửa được — mà binh lủng là trạng thái ĐỀN GẤP ĐÔI, tức kẻ gian có thể tự khai
    /// lủng để... không, ngược lại: hắn gửi bài lủng mà server không phát hiện thì hắn được
    /// xếp bộ mạnh lên chi trên, ăn hết cả ba chi.
    /// </summary>
    public bool Lung =>
        MauBinhChi.SoSanh(ChiDuoi, ChiGiua) < 0 ||
        MauBinhChi.SoSanh(ChiGiua, ChiTren) < 0;
}

/// <summary>Kết quả của một người sau khi quyết toán.</summary>
public sealed class KetQuaNguoi
{
    public required int Ghe { get; init; }

    /// <summary>Điểm từng chi với từng đối thủ: <c>Sc[chi][chỉ-số-đối-thủ]</c>. Ô <c>gr</c> trên dây.</summary>
    public required int[][] Sc { get; init; }

    public int Psh { get; set; }
    public int Psl { get; set; }
    public int Rp { get; set; }

    /// <summary>Tổng điểm — ô <c>tp</c>. <c>= Σ Sc + Psh + Psl + Rp</c>.</summary>
    public int Tp { get; set; }

    /// <summary>Tiền biến động — ô <c>mX</c>. Đã trừ phế nếu thắng.</summary>
    public long MX { get; set; }

    public bool Lung { get; init; }
}

/// <summary>
/// Quyết toán một ván Mậu Binh.
///
/// ── 🔴 LUẬT TIỀN NÀY ĐO ĐƯỢC TRÊN DÂY, KHÔNG SUY ────────────────────────────────────────
/// Bản bắt gói <c>go88-tk2-20260919-204529.jsonl</c> có 5 ván thật (2, 3 và 4 người). Mọi
/// công thức dưới đây đã khớp từng con số — xem bảng đối chiếu ở
/// <c>docs/GO88-MAUBINH-HOP-DONG.md</c> §5.
///
/// <code>
///   tp = Σ(mọi sc) + psh + psl + rp
///   mX = tp × cược, bên THẮNG bị trừ phế 2% (bên thua trả ĐỦ)
/// </code>
///
/// Bất biến bảo toàn: <b>Σ tp của cả bàn luôn = 0</b> (đã kiểm trên cả 5 ván thật).
/// </summary>
public static class MauBinhSettlement
{
    /// <summary>Phế nhà cái. Đo trên 7 mẫu: 100→98 · 300→294 · 2400→2352 — đúng 2%.</summary>
    public const double PheNhaCai = 0.02;

    /// <summary>Số chi của một ván — dùng cho mức phạt sập hầm / sập làng.</summary>
    public const int SoChi = 3;

    /// <summary>Sập hầm: thắng cả 3 chi trước một nhà ⇒ nhà đó phạt thêm 1 lần tổng số chi.</summary>
    public const int PhatSapHam = 1 * SoChi;

    /// <summary>Sập làng: thắng cả 3 chi trước MỌI nhà ⇒ thêm 2 lần nữa, CỘNG DỒN với sập hầm.</summary>
    public const int PhatSapLang = 2 * SoChi;

    /// <summary>
    /// Thưởng theo chi — thay hẳn ±1 của chi đó, với MỌI nhà.
    /// Nguồn: bảng luật chủ dự án cung cấp. ✅ Cù lũ chi giữa = 4 đã ĐO ĐƯỢC (`sc: 4,4,4`).
    /// </summary>
    public static int ThuongTheoChi(int chi, HangChi hang) => (chi, hang) switch
    {
        (2, HangChi.Xam) => 6,              // Xám ở chi TRÊN
        (1, HangChi.CuLu) => 4,             // Cù lũ ở chi GIỮA  ✅ đo được
        (0, HangChi.TuQuy) => 8,
        (1, HangChi.TuQuy) => 16,
        (0, HangChi.ThungPhaSanh) => 10,
        (1, HangChi.ThungPhaSanh) => 20,
        _ => 0,
    };

    /// <summary>
    /// Quyết toán. <paramref name="bai"/> theo thứ tự ghế đang trong ván.
    /// </summary>
    public static KetQuaNguoi[] Tinh(IReadOnlyList<(int Ghe, BaiXep Bai)> bai, long cuoc)
    {
        var n = bai.Count;
        if (n < 2) throw new ArgumentException("Mậu Binh cần ít nhất 2 người", nameof(bai));

        var kq = new KetQuaNguoi[n];
        for (var i = 0; i < n; i++)
        {
            var sc = new int[SoChi][];
            for (var c = 0; c < SoChi; c++) sc[c] = new int[n - 1];
            kq[i] = new KetQuaNguoi { Ghe = bai[i].Ghe, Sc = sc, Lung = bai[i].Bai.Lung };
        }

        // ── 1) So từng cặp, từng chi ────────────────────────────────────────────────────
        //
        // Tính MỘT LẦN cho mỗi cặp rồi gán đối xứng. Tính hai lần (mỗi bên một lần) là mở
        // đường cho sc[i][j] != -sc[j][i], tức bàn không còn bảo toàn tiền — và kiểu lệch ấy
        // chỉ lộ ra ở những ván hiếm.
        for (var i = 0; i < n; i++)
        for (var j = i + 1; j < n; j++)
        {
            for (var c = 0; c < SoChi; c++)
            {
                var d = DiemChi(bai[i].Bai, bai[j].Bai, c);
                kq[i].Sc[c][ChiSoDoiThu(i, j, n)] = d;
                kq[j].Sc[c][ChiSoDoiThu(j, i, n)] = -d;
            }
        }

        // ── 2) Sập hầm / sập làng ───────────────────────────────────────────────────────
        for (var i = 0; i < n; i++)
        {
            var quetSach = 0;
            for (var j = 0; j < n; j++)
            {
                if (j == i) continue;
                var k = ChiSoDoiThu(i, j, n);
                var thangCa3 = true;
                for (var c = 0; c < SoChi; c++) if (kq[i].Sc[c][k] <= 0) { thangCa3 = false; break; }
                if (!thangCa3) continue;

                quetSach++;
                kq[i].Psh += PhatSapHam;
                kq[j].Psh -= PhatSapHam;
            }

            // Sập làng: quét sạch MỌI nhà. Cộng dồn với sập hầm, không thay thế — đã đo:
            // ván 3 người, memay psh=+6 VÀ psl=+12.
            if (quetSach != n - 1) continue;
            for (var j = 0; j < n; j++)
            {
                if (j == i) continue;
                kq[i].Psl += PhatSapLang;
                kq[j].Psl -= PhatSapLang;
            }
        }

        // ── 3) tp và mX ─────────────────────────────────────────────────────────────────
        foreach (var x in kq)
        {
            var tong = 0;
            foreach (var hang in x.Sc) foreach (var v in hang) tong += v;
            x.Tp = tong + x.Psh + x.Psl + x.Rp;

            var tho = x.Tp * cuoc;
            // 🔴 Phế CHỈ thu trên bên thắng. Bên thua trả ĐỦ — đã đo: tp=-1 ⇒ mX=-100 chẵn.
            x.MX = tho > 0 ? tho - (long)Math.Floor(tho * PheNhaCai) : tho;
        }

        return kq;
    }

    /// <summary>
    /// Chỉ số của <paramref name="j"/> trong mảng đối thủ của <paramref name="i"/>.
    /// Mảng <c>gr[chi]</c> liệt kê mọi người TRỪ chính mình, giữ nguyên thứ tự ghế.
    /// </summary>
    private static int ChiSoDoiThu(int i, int j, int n) => j < i ? j : j - 1;

    /// <summary>
    /// Điểm chi <paramref name="c"/> của <paramref name="a"/> so với <paramref name="b"/>.
    ///
    /// Thứ tự xét:
    ///   1. Binh lủng — thua mọi chi, ĐỀN GẤP ĐÔI.
    ///   2. Thưởng theo chi — thay hẳn ±1.
    ///   3. So bình thường.
    ///
    /// 🟡 Hai chỗ CHƯA ĐO ĐƯỢC, đang chọn cách dưới đây vì nó giữ được bảo toàn tiền
    /// (<c>sc[i][j] == -sc[j][i]</c>) và không mâu thuẫn nhãn:
    ///   · Hai nhà cùng có thưởng ở cùng một chi ⇒ so mark, ai thắng thì ăn theo mức thưởng
    ///     CỦA CHÍNH MÌNH.
    ///   · Binh lủng vẫn tính vào sập hầm / sập làng của đối thủ (họ đã thắng cả 3 chi).
    /// </summary>
    private static int DiemChi(BaiXep a, BaiXep b, int c)
    {
        // 1. Binh lủng — đền gấp đôi mỗi chi. Cả hai cùng lủng thì hoà.
        if (a.Lung && b.Lung) return 0;
        if (a.Lung) return -2;
        if (b.Lung) return 2;

        var ca = a.Chi(c);
        var cb = b.Chi(c);
        var ma = MauBinhChi.Mark(ca);
        var mb = MauBinhChi.Mark(cb);

        // 2. Thưởng theo chi.
        var ta = ThuongTheoChi(c, MauBinhChi.Hang(ma));
        var tb = ThuongTheoChi(c, MauBinhChi.Hang(mb));
        if (ta > 0 || tb > 0)
        {
            if (ta > 0 && tb == 0) return ta;
            if (tb > 0 && ta == 0) return -tb;
            var so = MauBinhChi.SoSanh(ca, cb);
            return so > 0 ? ta : so < 0 ? -tb : 0;
        }

        // 3. So bình thường.
        return Math.Sign(MauBinhChi.SoSanh(ca, cb));
    }
}

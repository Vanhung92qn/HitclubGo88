using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.MauBinh.Rules;

/// <summary>
/// Tự xếp 13 lá thành ba chi HỢP LỆ.
///
/// ── DÙNG Ở HAI CHỖ ──────────────────────────────────────────────────────────────────────
///   1. Người chơi hết 60 giây mà chưa bấm "Xếp xong".
///   2. Bot (khi cắm bot cho Mậu Binh).
///
/// 🔴 VÌ SAO KHÔNG ĐỂ NGƯỜI HẾT GIỜ THÀNH BINH LỦNG: binh lủng là ĐỀN GẤP ĐÔI mỗi chi. Phạt
/// gấp đôi một người chỉ vì mạng lag hay họ rời máy một phút là lấy tiền thật của họ cho một
/// lỗi không phải của họ. Go88 cũng có nút "Tự sắp xếp" cho người chơi, nên tự xếp là hành vi
/// đã có sẵn trong game chứ không phải ta bịa thêm.
///
/// ── CÁCH LÀM: DUYỆT HẾT, KHÔNG THAM LAM ─────────────────────────────────────────────────
/// Số cách chia 13 lá thành 5+5+3 là <c>C(13,5) × C(8,5) = 1.287 × 56 = 72.072</c> — duyệt hết
/// chỉ vài mili giây, chạy đúng một lần lúc chốt ván. Cách tham lam (xếp giảm dần rồi cắt) thì
/// nhanh hơn nhưng hay ra bài lủng, mà "lủng" ở đây tốn tiền thật của người chơi.
/// </summary>
public static class MauBinhTuXep
{
    /// <summary>
    /// Xếp tốt nhất tìm được: trong các cách HỢP LỆ, chọn cách mạnh nhất theo thứ tự
    /// chi dưới → chi giữa → chi trên.
    /// </summary>
    public static BaiXep Xep(IReadOnlyList<Card> bai13)
    {
        if (bai13.Count != 13)
            throw new ArgumentException($"Cần đúng 13 lá, nhận {bai13.Count}", nameof(bai13));

        BaiXep? tot = null;
        (int d, int g, int t) diemTot = (-1, -1, -1);

        var chon5 = ToHop(13, 5);
        foreach (var a in chon5)
        {
            var conLai8 = new List<Card>(8);
            for (var i = 0; i < 13; i++) if (!a.Contains(i)) conLai8.Add(bai13[i]);

            var duoi = new List<Card>(5);
            foreach (var i in a) duoi.Add(bai13[i]);
            var markDuoi = MauBinhChi.Mark(duoi);

            // Cắt sớm: chi dưới đã yếu hơn cách tốt nhất thì mọi cách chia phần còn lại đều thua.
            if (markDuoi < diemTot.d) continue;

            foreach (var b in ToHop(8, 5))
            {
                var giua = new List<Card>(5);
                foreach (var i in b) giua.Add(conLai8[i]);
                var tren = new List<Card>(3);
                for (var i = 0; i < 8; i++) if (!b.Contains(i)) tren.Add(conLai8[i]);

                var markGiua = MauBinhChi.Mark(giua);
                var markTren = MauBinhChi.Mark(tren);

                // Hợp lệ: dưới ≥ giữa ≥ trên.
                if (MauBinhChi.SoSanh(duoi, giua) < 0) continue;
                if (MauBinhChi.SoSanh(giua, tren) < 0) continue;

                var diem = (markDuoi, markGiua, markTren);
                if (tot is not null && !ManhHon(diem, diemTot)) continue;

                diemTot = diem;
                tot = new BaiXep([.. duoi], [.. giua], [.. tren]);
            }
        }

        // 🔴 Không bao giờ được trả null. Mọi bộ 13 lá đều có ít nhất một cách xếp hợp lệ
        // (xếp giảm dần rồi cắt 5/5/3 luôn thoả dưới ≥ giữa ≥ trên khi toàn mậu thầu), nhưng
        // nếu một ngày nào đó logic đổi thì thà ném còn hơn trả bài lủng cho người chơi.
        return tot ?? throw new InvalidOperationException(
            "Không tìm được cách xếp hợp lệ cho 13 lá — luật chấm chi đã đổi?");
    }

    private static bool ManhHon((int d, int g, int t) a, (int d, int g, int t) b) =>
        a.d != b.d ? a.d > b.d : a.g != b.g ? a.g > b.g : a.t > b.t;

    // Bảng tổ hợp dựng một lần — `Xep` bị gọi cho từng người hết giờ, và dựng lại 1.287 mảng
    // mỗi lần là rác không cần thiết.
    private static readonly Dictionary<(int, int), int[][]> _cache = [];
    private static readonly Lock _khoa = new();

    private static int[][] ToHop(int n, int k)
    {
        lock (_khoa)
        {
            if (_cache.TryGetValue((n, k), out var co)) return co;

            var ra = new List<int[]>();
            var chon = new int[k];
            void Duyet(int bd, int con)
            {
                if (con == 0) { ra.Add((int[])chon.Clone()); return; }
                for (var i = bd; i <= n - con; i++) { chon[k - con] = i; Duyet(i + 1, con - 1); }
            }
            Duyet(0, k);

            var mang = ra.ToArray();
            _cache[(n, k)] = mang;
            return mang;
        }
    }
}

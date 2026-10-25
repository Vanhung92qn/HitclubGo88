using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.MauBinh.Rules;

/// <summary>Hạng một chi, suy từ <see cref="MauBinhChi.Mark"/>. Dùng cho nhãn và cho luật thưởng.</summary>
public enum HangChi
{
    MauThau = 0,
    Doi = 1,
    Thu = 2,
    Xam = 3,
    Sanh = 4,
    Thung = 5,
    CuLu = 6,
    TuQuy = 7,
    ThungPhaSanh = 8,
}

/// <summary>
/// Chấm MỘT chi của Mậu Binh ra một số nguyên "mark".
///
/// ── 🔴 VÌ SAO PHẢI CHÉP ĐÚNG TỪNG NHÁNH CỦA CLIENT ──────────────────────────────────────
/// Nhãn "Cù lũ / Thùng / Sảnh…" hiện trên từng chi KHÔNG do server gửi — client tự chấm lại
/// bài server gửi bằng <c>MauBinhCheckCard.getMark</c>
/// (<c>assets/cardroom/scripts/MauBinhCheckCard.js</c>, gọi ở <c>MauBinhController.js:1568</c>).
/// Server chỉ gửi mũi tên thắng/thua (<c>sc</c>). Nên nếu hai bên chấm lệch nhau thì màn hình
/// tự mâu thuẫn: nhãn ghi "Cù lũ" mà mũi tên lại thua một "Thùng". Không có lỗi nào bắn ra.
///
/// Vì vậy tệp này chép ĐÚNG thuật toán của client, kể cả mấy chỗ kỳ quặc — xem
/// <see cref="ThungPhaSanhMark"/>. Sửa cho "hợp lý hơn" là tự tạo ra lệch.
///
/// ── THANG ĐIỂM ──────────────────────────────────────────────────────────────────────────
/// <code>
///   mark = base + N của lá quyết định        N: 2..14, Át = 14
///
///   base    0  Mậu thầu        272  Sảnh   (277 và 286 là hai ngoại lệ)
///          68  Đôi             340  Thùng
///         136  Thú (2 đôi)     408  Cù lũ
///         204  Xám             476  Tứ quý
///                              544  Thùng phá sảnh
/// </code>
/// Hợp đồng đầy đủ: <c>docs/GO88-MAUBINH-HOP-DONG.md</c>.
/// </summary>
public static class MauBinhChi
{
    public const int BaseDoi = 68;
    public const int BaseThu = 136;
    public const int BaseXam = 204;
    public const int BaseSanh = 272;
    public const int BaseThung = 340;
    public const int BaseCuLu = 408;
    public const int BaseTuQuy = 476;
    public const int BaseTps = 544;

    /// <summary>
    /// Thang <c>N</c> của client: 2..14, <b>Át = 14</b>.
    /// 🔴 KHÁC <see cref="Card.Rank"/> (Át = 1) và KHÁC <see cref="Card.Value"/> (điểm cộng).
    /// Ba thang số cho ba việc — gộp là sai ở cả ba đầu.
    /// </summary>
    public static int N(Card c) => c.Rank == 1 ? 14 : c.Rank;

    /// <summary>Chấm một chi. 3 lá (chi trên) hay 5 lá (chi dưới/giữa) đều nhận.</summary>
    public static int Mark(IReadOnlyList<Card> chi)
    {
        var n = new int[chi.Count];
        var s = new int[chi.Count];
        for (var i = 0; i < chi.Count; i++) { n[i] = N(chi[i]); s[i] = (int)chi[i].Suit; }
        Array.Sort(n, s);            // tăng dần theo N — đúng `sortVector` của client

        var m = ThungPhaSanhMark(n, s);
        if (m > 0) return m;
        m = TuQuyMark(n);
        if (m > 0) return m;
        m = CuLuMark(n);
        if (m > 0) return m;
        m = ThungMark(n, s);
        if (m > 0) return m;
        m = SanhMark(n);
        if (m > 0) return m;
        m = XamMark(n);
        if (m > 0) return m;
        m = ThuMark(n);
        if (m > 0) return m;
        return DoiMark(n);
    }

    public static HangChi Hang(int mark) => mark switch
    {
        > BaseTps => HangChi.ThungPhaSanh,
        > BaseTuQuy => HangChi.TuQuy,
        > BaseCuLu => HangChi.CuLu,
        > BaseThung => HangChi.Thung,
        > BaseSanh => HangChi.Sanh,
        > BaseXam => HangChi.Xam,
        > BaseThu => HangChi.Thu,
        > BaseDoi => HangChi.Doi,
        _ => HangChi.MauThau,
    };

    /// <summary>
    /// So hai chi. Dương = <paramref name="a"/> thắng, 0 = hoà tuyệt đối.
    ///
    /// 🟡 Bước so LÁ LẺ là QUYẾT ĐỊNH CỦA TA, chưa đo được trên dây: bản bắt gói không có ván
    /// nào hoà mark. Chế độ chơi thử trong client (<c>MauBinhO.soSanhDiem</c>) chỉ so mark rồi
    /// trả 0 khi bằng — nhưng đó là máy chủ GIẢ cho phần hướng dẫn.
    /// Chọn so lá lẻ vì nó KHÔNG THỂ mâu thuẫn nhãn: bằng mark ⇒ cùng nhãn, chỉ khác mũi tên.
    /// Cách so giống hệt <c>soSanhMauThau</c>: N giảm dần, so tới khi khác.
    /// </summary>
    public static int SoSanh(IReadOnlyList<Card> a, IReadOnlyList<Card> b)
    {
        var ma = Mark(a);
        var mb = Mark(b);
        if (ma != mb) return ma.CompareTo(mb);

        var na = a.Select(N).OrderDescending().ToArray();
        var nb = b.Select(N).OrderDescending().ToArray();
        for (var i = 0; i < Math.Min(na.Length, nb.Length); i++)
            if (na[i] != nb[i]) return na[i].CompareTo(nb[i]);

        return 0;
    }

    // ── Các bộ, chép đúng thứ tự và cách quét của client ────────────────────────────────

    /// <summary>Đôi: quét TĂNG DẦN, lấy đôi ĐẦU TIÊN gặp (tức đôi THẤP nhất).</summary>
    private static int DoiMark(int[] n)
    {
        for (var i = 0; i < n.Length - 1; i++)
            if (n[i] == n[i + 1]) return BaseDoi + n[i];
        return 0;
    }

    /// <summary>Thú (2 đôi): cần &gt; 3 lá. Lấy N của đôi CAO hơn (phần tử thứ 4 khi gom tăng dần).</summary>
    private static int ThuMark(int[] n)
    {
        if (n.Length <= 3) return 0;

        var doi = new List<int>();
        for (var i = 0; i < n.Length - 1; i++)
        {
            var d = 0;
            for (var j = i + 1; j < n.Length && n[i] == n[j]; j++) d++;
            if (d == 1) { doi.Add(n[i]); doi.Add(n[i + 1]); i++; }
        }
        return doi.Count == 4 ? BaseThu + doi[3] : 0;
    }

    private static int XamMark(int[] n)
    {
        for (var i = 0; i < n.Length - 1; i++)
        {
            var d = 0;
            for (var j = i + 1; j < n.Length && n[i] == n[j]; j++) d++;
            if (d == 2) return BaseXam + n[i];
        }
        return 0;
    }

    /// <summary>
    /// Sảnh. Hai ngoại lệ khớp luật "Át đứng cả hai đầu":
    /// <c>A-2-3-4-5</c> là sảnh NHỎ NHẤT ⇒ <b>277</b>; <c>10-J-Q-K-A</c> LỚN NHẤT ⇒ <b>286</b>.
    /// </summary>
    private static int SanhMark(int[] n)
    {
        if (n.Length < 5) return 0;

        var coAt = n.Contains(14);
        int lien = 0, dinh = 0, sauKhoang = 0;

        for (var i = 0; i < n.Length - 1; i++)
        {
            var c = n[i + 1] - n[i];
            if (c > 1) { lien = 0; dinh = 0; sauKhoang = n[i + 1]; }
            else if (c == 1)
            {
                lien++; dinh = n[i];
                if (i == n.Length - 2) { lien++; dinh = n[i + 1]; }
            }

            // A-2-3-4-5: đã xếp tăng dần thành [2,3,4,5,14] nên chuỗi 2-3-4-5 dừng ở đây.
            if (coAt && ((lien == 3 && dinh == 4) || (lien == 4 && dinh == 5))) return 277;
            if (lien == 5) break;
        }

        if (lien != 5) return 0;
        if (coAt && sauKhoang == 2) return 277;
        if (coAt && sauKhoang == 10) return 286;
        return BaseSanh + dinh;
    }

    /// <summary>Thùng: 5 lá cùng chất ⇒ <c>340 + N cao nhất</c>.</summary>
    private static int ThungMark(int[] n, int[] s)
    {
        if (n.Length < 5) return 0;
        for (var i = 1; i < s.Length; i++) if (s[i] != s[0]) return 0;
        return BaseThung + n[^1];
    }

    /// <summary>Cù lũ: tìm bộ ba TRƯỚC (quét tăng dần), bỏ ra, phần còn lại phải có một đôi.</summary>
    private static int CuLuMark(int[] n)
    {
        if (n.Length < 5) return 0;

        var viTri = -1;
        var cua = 0;
        for (var i = 0; i < n.Length - 1; i++)
        {
            var d = 0;
            for (var j = i + 1; j < n.Length && n[i] == n[j]; j++) d++;
            if (d == 2) { viTri = i; cua = n[i]; break; }
        }
        if (viTri < 0) return 0;

        var con = n.Take(viTri).Concat(n.Skip(viTri + 3)).ToArray();
        for (var i = 0; i < con.Length - 1; i++)
            if (con[i] == con[i + 1]) return BaseCuLu + cua;
        return 0;
    }

    private static int TuQuyMark(int[] n)
    {
        if (n.Length < 4) return 0;
        for (var i = 0; i < n.Length - 1; i++)
        {
            var d = 0;
            for (var j = i + 1; j < n.Length && n[i] == n[j]; j++) d++;
            if (d == 3) return BaseTuQuy + n[i];
        }
        return 0;
    }

    /// <summary>
    /// Thùng phá sảnh = vừa Thùng vừa Sảnh, mark = <c>544 + N lá cao nhất</c>.
    ///
    /// 🔴 CHÉP NGUYÊN MỘT CHỖ KỲ QUẶC CỦA CLIENT: ở đây nó lấy thẳng <c>e[4].N</c> (lá cao nhất
    /// sau khi xếp tăng dần) mà KHÔNG áp ngoại lệ Át-thấp của Sảnh. Hệ quả: thùng phá sảnh
    /// <c>A-2-3-4-5</c> ra <b>558</b> — tức thành TPS LỚN NHẤT, trong khi cùng bộ đó ở dạng sảnh
    /// thường lại là sảnh NHỎ NHẤT (277).
    /// Đây là lỗi luật của Go88, nhưng client chấm nhãn theo đúng nó. Sửa cho "đúng luật" là
    /// server và client cãi nhau — nên giữ y nguyên, và ghi lại ở đây để không ai "sửa giúp".
    /// </summary>
    private static int ThungPhaSanhMark(int[] n, int[] s)
    {
        if (n.Length < 5) return 0;
        return ThungMark(n, s) > 0 && SanhMark(n) > 0 ? BaseTps + n[^1] : 0;
    }
}

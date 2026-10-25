using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.Lieng.Rules;

/// <summary>
/// Loại bài Liêng. 🔴 Giá trị ở đây LÀ MÃ ĐI TRÊN DÂY (<c>rh</c> trong <c>cmd 702</c>), không
/// phải số nội bộ tự đặt — <c>LiengScoreUI.setScore</c> rẽ nhánh thẳng theo nó.
///
/// ⚠️ <c>rh</c> quá 12 là HỎNG IM LẶNG: atlas có sprite <c>BoDoi_win/BoDoi_lose</c> nhưng không
/// script nào tham chiếu, nên gửi 13 thì <c>setScore</c> rơi hết mọi nhánh và vẽ sprite rỗng —
/// không lỗi, không log, chỉ là chỗ đó trống trơn.
/// </summary>
public enum LoaiBaiLieng
{
    /// <summary>Bài thường — <c>rh</c> chính là điểm 0..9.</summary>
    Diem = 0,

    /// <summary>Ba lá đều J/Q/K nhưng KHÔNG phải J-Q-K và không phải Sáp ⇒ luôn có đúng một đôi.</summary>
    Anh = 10,

    /// <summary>Ba lá liên tiếp, không cần cùng chất.</summary>
    Lieng = 11,

    /// <summary>
    /// Ba lá <b>CÙNG QUÂN</b> (cùng mặt bài) — ví dụ 7♠ 7♦ 7♥.
    ///
    /// 🔴 KHÔNG phải "cùng chất". Hợp đồng bản đầu ghi "ba lá cùng nước", câu đó đọc ra thành
    /// cùng chất và đủ để ai đó viết lại luật sai. Mã client không hề đụng tới chất ở khối chấm
    /// bài: <c>if (n[0] == n[1] &amp;&amp; n[0] == n[2])</c> với <c>n</c> là MẶT bài 1..13.
    /// </summary>
    Sap = 12,
}

/// <summary>
/// Bộ ba lá và kết quả chấm, theo luật <b>Liêng</b>.
/// Bất biến — chấm một lần lúc dựng.
///
/// ── NGUỒN LUẬT ──────────────────────────────────────────────────────────────────────────────
/// Ảnh luật Go88 đóng trong client (<c>assets/resources/Help/luatCHoiBaiLieng.png</c>) và mã
/// chấm bài của client (<c>LiengController.js:779-816</c>). Hai nguồn này MÂU THUẪN nhau ở đúng
/// một chỗ — xem <see cref="LaLieng"/>.
///
/// ── HAI THANG SỐ, ĐỪNG GỘP ──────────────────────────────────────────────────────────────────
/// Liêng dùng SONG SONG hai thang hoàn toàn khác nhau cho quân bài:
///
///   · <b>Thang ĐIỂM</b>   — A = 1 · 2..9 = mặt · 10/J/Q/K = 0.  Dùng để cộng ra điểm 0..9.
///   · <b>Thang ĐỘ LỚN</b> — A &gt; K &gt; Q &gt; J &gt; 10 &gt; … &gt; 2.  Dùng để so bài.
///
/// Cùng một lá Át vừa đáng 1 điểm vừa là lá to nhất bàn. Gộp hai thang là sai ở cả hai đầu.
///
/// ── KHÔNG DÙNG <see cref="Card.Compare"/> ───────────────────────────────────────────────────
/// 🔴 <see cref="Card.Compare"/> nằm ở lớp DÙNG CHUNG nhưng cài luật RIÊNG của Ba Cây
/// ("Át Rô thắng tất"). Ảnh luật Liêng không hề có luật đó. Gọi nhầm vào đó là sai âm thầm:
/// không lỗi biên dịch, không ngoại lệ, chỉ là thỉnh thoảng trả sai người thắng.
/// Tệp này vì vậy tự tính độ lớn bằng <see cref="DoLon"/>, không mượn.
/// </summary>
public sealed class LiengHand
{
    public IReadOnlyList<Card> Cards { get; }

    /// <summary>Mã loại bài ĐI TRÊN DÂY: 0..9 = điểm, 10 = Ảnh, 11 = Liêng, 12 = Sáp.</summary>
    public int Rh { get; }

    public LoaiBaiLieng Loai => Rh >= 10 ? (LoaiBaiLieng)Rh : LoaiBaiLieng.Diem;

    /// <summary>Điểm 0..9. Chỉ có nghĩa khi <see cref="Loai"/> là <see cref="LoaiBaiLieng.Diem"/>.</summary>
    public int Diem { get; }

    /// <summary>
    /// Khoá so bài TRONG CÙNG một loại, theo thang ĐỘ LỚN. Ba số, so lần lượt.
    /// Với Liêng thì ô đầu là lá đỉnh của chuỗi; với Sáp là quân của bộ ba; với Ảnh và bài
    /// thường là ba lá xếp giảm dần.
    /// </summary>
    private readonly int[] _khoa;

    /// <summary>
    /// Lá phân định thắng thua ở bậc cuối: lá có CHẤT cao nhất trong bài, trùng chất thì lấy lá
    /// to hơn. Xem <see cref="Compare"/>.
    ///
    /// 🔴 Đây là thứ làm cho Liêng KHÔNG BAO GIỜ HOÀ, và lý do đáng ghi lại: bậc cuối so bằng
    /// (chất, độ lớn) của lá này, mà cặp (chất, độ lớn) xác định DUY NHẤT một lá bài. Hai bài
    /// hoà nhau tức có cùng lá phân định, tức dùng chung một lá — chuyện không thể xảy ra giữa
    /// hai người cùng một ván. Không cần kiểm thêm điều kiện gì.
    ///
    /// Cũng tiện cho log/hiển thị: "thắng nhờ 9♦".
    /// </summary>
    public Card LaPhanDinh { get; }

    public LiengHand(Card a, Card b, Card c)
    {
        Cards = [a, b, c];

        // ── Điểm ────────────────────────────────────────────────────────────────────────
        // Chép đúng cách client cộng: CHỈ cộng lá có mặt < 10, rồi lấy dư 10.
        // (Cộng cả 10/J/Q/K với giá trị 10 cũng ra cùng kết quả vì 10 ≡ 0 (mod 10), nhưng
        //  viết đúng như client thì sau này ai đối chiếu cũng thấy ngay là khớp.)
        var r = new[] { a.Rank, b.Rank, c.Rank };
        var tong = 0;
        foreach (var x in r) if (x < 10) tong += x;
        Diem = tong % 10;

        // ── Loại bài ────────────────────────────────────────────────────────────────────
        // 🔴 THỨ TỰ KIỂM LÀ MỘT PHẦN CỦA LUẬT, không phải tuỳ ý sắp cho gọn.
        // Client kiểm: Sáp → (ba lá khác nhau ⇒ thử Liêng) → (có đôi ⇒ thử Ảnh).
        // Hệ quả không hiển nhiên: J-Q-K rơi vào nhánh LIÊNG chứ không phải Ảnh, vì nhánh
        // "ba lá khác nhau" được xét trước. Nhánh Ảnh vì thế chỉ với tới bài có ĐÚNG MỘT ĐÔI
        // toàn J/Q/K (J-J-Q, K-K-J…). Ảnh luật Go88 tự viết nhập nhằng chỗ này; mã client mới
        // là thứ vẽ lên màn hình người chơi, nên lấy theo mã.
        var sapXep = (int[])r.Clone();
        Array.Sort(sapXep);

        var laSap = r[0] == r[1] && r[0] == r[2];
        var baLaKhacNhau = r[0] != r[1] && r[0] != r[2] && r[1] != r[2];

        if (laSap)
        {
            Rh = (int)LoaiBaiLieng.Sap;
            _khoa = [DoLon(r[0]), 0, 0];
        }
        else if (baLaKhacNhau && LaLieng(sapXep, out var dinhChuoi))
        {
            Rh = (int)LoaiBaiLieng.Lieng;
            _khoa = [dinhChuoi, 0, 0];
        }
        else if (!baLaKhacNhau && r[0] > 10 && r[1] > 10 && r[2] > 10)
        {
            Rh = (int)LoaiBaiLieng.Anh;
            _khoa = KhoaGiamDan(r);
        }
        else
        {
            Rh = Diem;

            // 🔴 BÀI THƯỜNG KHÔNG SO ĐỘ LỚN. Bằng điểm là đi THẲNG xuống so chất — ảnh luật chỉ
            // có đúng một câu cho trường hợp này: "Khi 2 đối thủ bằng điểm thì so sánh quân bài
            // có chất cao nhất." Không có bước so ba lá nào ở giữa.
            //
            // Bản đầu của tệp này lỡ thêm bước đó vào, và nó đổi người thắng ở rất nhiều ván:
            // 5♦3♠K♣ và 6♦2♠Q♣ cùng 8 điểm, luật đúng cho 6♦ thắng (rô to hơn), còn bước thừa
            // kia lại cho K♣ thắng vì K > Q. Thang độ lớn chỉ dùng khi hai bài CÙNG LOẠI ĐẶC
            // BIỆT (hai Sáp, hai Liêng, hai Ảnh).
            _khoa = [0, 0, 0];
        }

        // ── Lá phân định cuối cùng ──────────────────────────────────────────────────────
        // Ảnh luật: "Khi 2 đối thủ bằng điểm thì so sánh quân bài có chất cao nhất" và
        // "2 lá lớn nhất cùng chất thì so độ lớn". Nên: xếp bài của mình theo (chất mạnh dần,
        // rồi độ lớn), lấy lá đầu.
        LaPhanDinh = Cards
            .OrderByDescending(x => ChatManh(x.Suit))
            .ThenByDescending(x => DoLon(x.Rank))
            .First();
    }

    /// <summary>
    /// Ba lá liên tiếp hay không, và nếu có thì ĐỈNH của chuỗi theo thang độ lớn.
    /// <paramref name="tang"/> là ba mặt bài đã sắp TĂNG DẦN theo mặt thô (A = 1).
    ///
    /// ── 🔴 CHỖ DUY NHẤT TA CỐ Ý KHÁC MÃ CLIENT GO88 ─────────────────────────────────────
    /// Client Go88 chỉ nhận chuỗi liên tiếp trên mặt thô, mà ở Liêng nó giữ A = 1
    /// (<c>GameCardSprite.decodeCard</c>: <c>if (1 === this.N &amp;&amp; e != GAME.LIENG) this.N = 14</c>).
    /// Nên với client: <b>A-2-3 là Liêng, còn Q-K-A chỉ là 1 điểm</b>.
    ///
    /// Nhưng chính ảnh luật của Go88 lại ghi thứ tự <b>A &gt; K &gt; Q &gt; J &gt; 10 &gt; … &gt; 2</b>.
    /// Theo thứ tự đó thì Q-K-A mới là chuỗi, còn A-2-3 thì không. Tức Go88 tự mâu thuẫn với
    /// chính mình, và bản dựng này phải chọn một.
    ///
    /// <b>Chủ dự án đã chốt: A đứng được CẢ HAI ĐẦU</b> — theo luật Liêng phổ thông:
    /// <c>A-2-3</c> là Liêng NHỎ NHẤT, <c>Q-K-A</c> là Liêng TO NHẤT.
    ///
    /// ⚠️ HỆ QUẢ PHẢI XỬ Ở CLIENT, ĐỪNG QUÊN: client tự chấm bài của CHÍNH người chơi lúc họ
    /// lật (<c>LiengController.js:844</c> gọi <c>setScore</c> — cùng bộ vẽ với nhãn server gửi
    /// ở <c>:1122</c>). Không vá client thì người cầm Q-K-A thấy hiện "1 điểm" lúc lật, rồi
    /// lúc chốt ván mới đổi thành "Liêng" — bài mình bị chấm lại trước mắt.
    /// Bản vá: thêm nhánh nhận <c>[1,12,13]</c> ở <c>LiengController.js</c> ~dòng 806.
    /// </summary>
    private static bool LaLieng(int[] tang, out int dinhChuoi)
    {
        // Q-K-A: mặt thô sắp tăng dần ra [1, 12, 13]. Đỉnh là Át ⇒ 14, chuỗi lớn nhất.
        if (tang[0] == 1 && tang[1] == 12 && tang[2] == 13)
        {
            dinhChuoi = DoLon(1);
            return true;
        }

        // Chuỗi thường. A chỉ có thể nằm ở ĐÁY (A-2-3), vì A-K-Q đã bắt ở trên.
        if (tang[2] - tang[1] == 1 && tang[1] - tang[0] == 1)
        {
            dinhChuoi = tang[2];   // A-2-3 ⇒ 3, thấp nhất trong mọi chuỗi. Đúng ý "Liêng nhỏ nhất".
            return true;
        }

        dinhChuoi = 0;
        return false;
    }

    /// <summary>Thang ĐỘ LỚN: A = 14, K = 13 … 2 = 2. KHÁC thang điểm (nơi A = 1).</summary>
    public static int DoLon(int rank) => rank == 1 ? 14 : rank;

    /// <summary>
    /// Sức mạnh chất: <b>rô &gt; cơ &gt; chuồn &gt; bích</b>.
    ///
    /// 🔴 KHÔNG đơn điệu theo mã chất. Mã là <c>Bich=0, Tep=1, Ro=2, Co=3</c> nên thứ tự mạnh
    /// thật là <b>2 &gt; 3 &gt; 1 &gt; 0</b>. Sắp theo mã thô là sai, và sai lặng lẽ — nó chỉ
    /// đổi người thắng ở những ván bằng điểm.
    /// </summary>
    public static int ChatManh(Suit s) => s switch
    {
        Suit.Ro => 3,
        Suit.Co => 2,
        Suit.Tep => 1,
        _ => 0,   // Bích
    };

    private static int[] KhoaGiamDan(int[] rank)
    {
        var k = rank.Select(DoLon).ToArray();
        Array.Sort(k);
        Array.Reverse(k);
        return k;
    }

    /// <summary>
    /// So hai bài. &gt;0 nếu <paramref name="x"/> thắng, &lt;0 nếu thua.
    ///
    /// 🔴 <b>KHÔNG BAO GIỜ TRẢ 0.</b> Liêng không có hoà — ảnh luật bảo phân định bằng chất, và
    /// hai người không thể cầm cùng một lá, nên bậc cuối luôn tách được. Ba Cây thì ngược lại
    /// (hoà ⇒ rút thêm lá); đừng bê cách xử của nó sang.
    ///
    /// Thứ bậc:
    ///   1. <see cref="Rh"/> — gộp cả loại bài lẫn điểm, nên Sáp(12) &gt; Liêng(11) &gt; Ảnh(10)
    ///      &gt; 9 điểm &gt; … &gt; 0 điểm. Điểm 0 ("bù") là THẤP NHẤT, không phải 10.
    ///   2. Trong cùng loại: khoá độ lớn (đỉnh chuỗi / quân của Sáp / ba lá giảm dần).
    ///   3. Lá có chất cao nhất: so chất trước, cùng chất thì so độ lớn.
    /// </summary>
    public static int Compare(LiengHand x, LiengHand y)
    {
        if (x.Rh != y.Rh) return x.Rh.CompareTo(y.Rh);

        for (var i = 0; i < 3; i++)
        {
            var d = x._khoa[i].CompareTo(y._khoa[i]);
            if (d != 0) return d;
        }

        var cx = x.LaPhanDinh;
        var cy = y.LaPhanDinh;
        var dc = ChatManh(cx.Suit).CompareTo(ChatManh(cy.Suit));
        if (dc != 0) return dc;

        // Cùng chất ⇒ so độ lớn. Không thể bằng: hai người không cầm cùng một lá.
        return DoLon(cx.Rank).CompareTo(DoLon(cy.Rank));
    }

    public override string ToString()
    {
        var ten = Loai switch
        {
            LoaiBaiLieng.Sap => "Sáp",
            LoaiBaiLieng.Lieng => "Liêng",
            LoaiBaiLieng.Anh => "Ảnh",
            _ => $"{Diem} điểm",
        };
        return $"{string.Join(" ", Cards)} = {ten}";
    }
}

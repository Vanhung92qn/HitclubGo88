using CardGame.Server.Games.Cards;
using CardGame.Server.Games.Lieng.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// LUẬT LIÊNG — chấm bài và so bài.
///
/// ── VÌ SAO BỘ BÀI KIỂM NÀY NẶNG HƠN BÌNH THƯỜNG ─────────────────────────────────────────────
/// Luật Liêng lấy từ HAI nguồn MÂU THUẪN nhau: ảnh luật Go88 ghi thứ tự A &gt; K &gt; Q &gt; …,
/// còn mã client Go88 lại giữ A = 1 khi dò chuỗi. Ta chọn luật phổ thông (A đứng cả hai đầu),
/// tức CỐ Ý lệch client ở đúng một chỗ.
///
/// "Cố ý lệch đúng một chỗ" là loại khẳng định rất dễ trôi thành "lệch lung tung mà không ai
/// biết". Nên bài kiểm xương sống ở đây không kiểm vài ca tiêu biểu — nó duyệt CẢ 22.100 bộ ba
/// lá và bắt mọi khác biệt phải đúng là Q-K-A.
/// </summary>
public class LiengHandTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    // ── Tiện ích dựng bài ─────────────────────────────────────────────────────────────

    /// <summary>rank 1..13 (A=1), chất theo <see cref="Suit"/>. Mã hoá y như trên dây.</summary>
    private static Card La(int rank, Suit chat) => new((rank - 1) * 4 + (int)chat);

    private static LiengHand Bai(params (int Rank, Suit Chat)[] la) =>
        new(La(la[0].Rank, la[0].Chat), La(la[1].Rank, la[1].Chat), La(la[2].Rank, la[2].Chat));

    private static IEnumerable<(Card, Card, Card)> MoiBoBaLa()
    {
        for (var i = 0; i < 52; i++)
            for (var j = i + 1; j < 52; j++)
                for (var k = j + 1; k < 52; k++)
                    yield return (new Card(i), new Card(j), new Card(k));
    }

    /// <summary>
    /// Thuật toán chấm bài của client Go88, CHÉP NGUYÊN VĂN từ
    /// <c>LiengController.js:779-816</c>. Giữ cả cấu trúc if/else lồng nhau cho dễ đối chiếu —
    /// đây là bản đối chứng, KHÔNG phải chỗ để viết cho đẹp.
    /// </summary>
    private static int ChamNhuClient(Card a, Card b, Card c)
    {
        // o.N — ở Liêng thì Át KHÔNG được nâng lên 14 (GameCardSprite.decodeCard).
        int[] n = [a.Rank, b.Rank, c.Rank];

        var totalScore = 0;
        foreach (var x in n) if (x < 10) totalScore += x;
        totalScore %= 10;

        if (n[0] == n[1] && n[0] == n[2])
        {
            totalScore = 12;
        }
        else if (n[0] != n[1] && n[0] != n[2] && n[1] != n[2])
        {
            var s = (int[])n.Clone();
            Array.Sort(s);
            if (s[2] - s[1] == 1 && s[1] - s[0] == 1) totalScore = 11;
        }
        else
        {
            if (n[0] > 10 && n[1] > 10 && n[2] > 10) totalScore = 10;
        }

        return totalScore;
    }

    // ── 🔴 BÀI XƯƠNG SỐNG ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Duyệt cả 22.100 bộ ba lá. Bản của ta phải trùng client Ở MỌI BỘ, trừ đúng họ Q-K-A.
    ///
    /// Bài này bắt được thứ mà bài kiểm theo ca tiêu biểu không bao giờ bắt được: một nhánh
    /// viết lệch làm sai vài chục bộ hiếm. Nếu ai đó sau này "sửa cho gọn" phần chấm loại bài,
    /// con số 64 ở đây sẽ nhảy ngay.
    /// </summary>
    [Fact]
    public void Cham_bai_TRUNG_client_o_moi_bo_tru_dung_ho_Q_K_A()
    {
        var soKhac = 0;
        var soBo = 0;

        foreach (var (a, b, c) in MoiBoBaLa())
        {
            soBo++;
            var cua_ta = new LiengHand(a, b, c).Rh;
            var cua_client = ChamNhuClient(a, b, c);
            if (cua_ta == cua_client) continue;

            soKhac++;

            // Mọi khác biệt PHẢI là Q-K-A, không được có loại khác lọt vào.
            int[] mat = [a.Rank, b.Rank, c.Rank];
            Array.Sort(mat);
            Assert.True(
                mat is [1, 12, 13],
                $"Lệch ngoài dự kiến ở {a} {b} {c}: ta={cua_ta} client={cua_client}");
            Assert.Equal(11, cua_ta);        // ta chấm là Liêng
            Assert.Equal(1, cua_client);     // client chấm là 1 điểm (A=1, Q=K=0)
        }

        Assert.Equal(22_100, soBo);
        Assert.Equal(4 * 4 * 4, soKhac);     // đúng 64 bộ Q-K-A (mỗi lá 4 chất)
        _out.WriteLine($"{soBo:N0} bộ ba lá · lệch client đúng {soKhac} bộ, tất cả đều là Q-K-A");
    }

    /// <summary>
    /// 🔴 LIÊNG KHÔNG CÓ HOÀ. Ảnh luật phân định bằng chất, và hai người không thể cầm cùng một
    /// lá — nên <c>Compare</c> không bao giờ được trả 0 với hai bài rời nhau.
    ///
    /// Kiểm ĐẦY ĐỦ chứ không lấy mẫu: hai bài chỉ có thể hoà nếu cùng <c>Rh</c> VÀ cùng khoá độ
    /// lớn, mà hai thứ đó cộng lại thì xác định luôn bộ MẶT bài. Nên duyệt hết trong từng họ
    /// "cùng bộ mặt" là đã phủ kín mọi khả năng hoà.
    /// </summary>
    [Fact]
    public void KHONG_BAO_GIO_hoa_giua_hai_bai_roi_nhau()
    {
        // Nhóm theo Rh — và PHẢI là Rh chứ không phải bộ mặt bài.
        //
        // ⚠️ Bản đầu của bài kiểm này nhóm theo bộ mặt, lập luận rằng "cùng Rh và cùng khoá độ
        // lớn thì tất cùng bộ mặt". Lập luận đó ĐÚNG lúc bài thường còn so độ lớn — rồi luật
        // đổi (bài thường bằng điểm đi thẳng xuống so chất), và cách nhóm cũ lặng lẽ bỏ sót
        // đúng cái họ đông nhất: hai bài cùng điểm mà khác bộ mặt. Bài kiểm vẫn xanh, chỉ là
        // nó không còn kiểm thứ nó ghi trên nhãn.
        //
        // Nhóm theo Rh thì phủ kín: hai bài Rh khác nhau không thể hoà.
        var tatCa = MoiBoBaLa()
            .Select(x => (Bai: new LiengHand(x.Item1, x.Item2, x.Item3),
                          Mask: (1UL << x.Item1.Ordinal) | (1UL << x.Item2.Ordinal) | (1UL << x.Item3.Ordinal)))
            .ToArray();

        var theoRh = tatCa.GroupBy(x => x.Bai.Rh).ToArray();
        var soCap = 0L;

        foreach (var nhom in theoRh)
        {
            var ds = nhom.ToArray();
            for (var i = 0; i < ds.Length; i++)
                for (var j = i + 1; j < ds.Length; j++)
                {
                    // Chỉ xét hai bài RỜI NHAU — cùng một ván thì không ai trùng lá với ai.
                    if ((ds[i].Mask & ds[j].Mask) != 0) continue;
                    soCap++;
                    if (LiengHand.Compare(ds[i].Bai, ds[j].Bai) == 0)
                        Assert.Fail($"HOÀ: {ds[i].Bai} vs {ds[j].Bai}");
                }
        }

        Assert.Equal(22_100, tatCa.Length);
        _out.WriteLine($"{theoRh.Length} nhóm Rh · {soCap:N0} cặp bài rời nhau · không cặp nào hoà");
    }

    /// <summary>
    /// Bài trên chạy tốn; bài này chốt LÝ DO nó luôn đúng, để người sau khỏi phải chạy lại mới
    /// tin: bậc phân định cuối là cặp (chất, độ lớn) của <see cref="LiengHand.LaPhanDinh"/>, mà
    /// cặp đó xác định DUY NHẤT một lá bài. Hoà ⇒ cùng lá phân định ⇒ dùng chung lá ⇒ không rời nhau.
    /// </summary>
    [Fact]
    public void La_phan_dinh_luon_la_mot_trong_ba_la_va_xac_dinh_duy_nhat()
    {
        var thay = new Dictionary<(int Chat, int DoLon), int>();
        foreach (var (a, b, c) in MoiBoBaLa())
        {
            var bai = new LiengHand(a, b, c);
            Assert.Contains(bai.LaPhanDinh, bai.Cards);

            var khoa = (LiengHand.ChatManh(bai.LaPhanDinh.Suit), LiengHand.DoLon(bai.LaPhanDinh.Rank));
            if (thay.TryGetValue(khoa, out var ord))
                Assert.Equal(ord, bai.LaPhanDinh.Ordinal);   // cùng khoá ⇒ BẮT BUỘC cùng lá
            else
                thay[khoa] = bai.LaPhanDinh.Ordinal;
        }
        _out.WriteLine($"{thay.Count} cặp (chất, độ lớn) khác nhau — mỗi cặp ứng đúng một lá bài");
    }

    // ── Thứ bậc loại bài ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(5, 5, 5, 12, "Sáp")]
    [InlineData(4, 5, 6, 11, "Liêng thường")]
    [InlineData(1, 2, 3, 11, "A-2-3 — A ở đáy")]
    [InlineData(12, 13, 1, 11, "Q-K-A — A ở đỉnh, KHÁC client Go88")]
    [InlineData(11, 12, 13, 11, "J-Q-K vào nhánh Liêng chứ KHÔNG phải Ảnh")]
    [InlineData(11, 11, 12, 10, "Ảnh — đúng một đôi toàn quân Tây")]
    [InlineData(13, 13, 11, 10, "Ảnh")]
    [InlineData(10, 11, 12, 11, "10-J-Q vẫn là chuỗi")]
    [InlineData(2, 3, 5, 0, "2+3+5 = 10 → 0 điểm (bù)")]
    [InlineData(9, 9, 8, 6, "9+9+8 = 26 → 6 điểm")]
    [InlineData(13, 12, 9, 9, "K,Q không điểm; còn 9")]
    public void Cham_dung_loai_bai(int r1, int r2, int r3, int rhMongDoi, string vi)
    {
        // Chất cố ý khác nhau để chắc rằng loại bài không phụ thuộc chất.
        var bai = Bai((r1, Suit.Bich), (r2, Suit.Co), (r3, Suit.Ro));
        Assert.Equal(rhMongDoi, bai.Rh);
        _out.WriteLine($"{bai}  ← {vi}");
    }

    /// <summary>
    /// 🔴 Q-K-A KHÔNG được là Ảnh dù cả ba đều là quân Tây — nhánh chuỗi bắt trước.
    /// Cũng là chỗ dễ viết ngược nhất nếu ai đó sắp lại thứ tự kiểm cho "gọn".
    /// </summary>
    [Fact]
    public void Q_K_A_la_LIENG_chu_khong_phai_Anh()
    {
        var bai = Bai((12, Suit.Bich), (13, Suit.Co), (1, Suit.Ro));
        Assert.Equal(LoaiBaiLieng.Lieng, bai.Loai);
    }

    [Fact]
    public void Sap_hon_Lieng_hon_Anh_hon_moi_diem()
    {
        var sap = Bai((2, Suit.Bich), (2, Suit.Co), (2, Suit.Ro));       // Sáp bé nhất
        var lieng = Bai((1, Suit.Bich), (2, Suit.Tep), (3, Suit.Bich));  // Liêng bé nhất
        var anh = Bai((11, Suit.Bich), (11, Suit.Co), (12, Suit.Ro));
        var chinDiem = Bai((9, Suit.Ro), (13, Suit.Ro), (10, Suit.Co));  // 9 điểm — cao nhất

        Assert.True(LiengHand.Compare(sap, lieng) > 0);
        Assert.True(LiengHand.Compare(lieng, anh) > 0);
        Assert.True(LiengHand.Compare(anh, chinDiem) > 0);
    }

    /// <summary>Điểm 0 ("bù") là THẤP NHẤT, không phải 10. Cào Rùa cũng vậy — đừng đảo.</summary>
    [Fact]
    public void Diem_0_la_thap_nhat()
    {
        var bu = Bai((2, Suit.Bich), (3, Suit.Co), (5, Suit.Ro));        // = 0
        var mot = Bai((1, Suit.Bich), (13, Suit.Co), (10, Suit.Ro));     // = 1
        Assert.True(LiengHand.Compare(mot, bu) > 0);
    }

    // ── So trong cùng loại ────────────────────────────────────────────────────────────

    [Fact]
    public void Hai_Sap_so_bang_quan_cua_bo_ba_A_cao_nhat()
    {
        var sapA = Bai((1, Suit.Bich), (1, Suit.Tep), (1, Suit.Ro));
        var sapK = Bai((13, Suit.Bich), (13, Suit.Tep), (13, Suit.Ro));
        var sap2 = Bai((2, Suit.Bich), (2, Suit.Tep), (2, Suit.Ro));

        Assert.True(LiengHand.Compare(sapA, sapK) > 0);
        Assert.True(LiengHand.Compare(sapK, sap2) > 0);
    }

    /// <summary>
    /// 🔴 Đây là hệ quả trực tiếp của quyết định "A đứng cả hai đầu":
    /// Q-K-A là chuỗi TO NHẤT, A-2-3 là chuỗi NHỎ NHẤT, và A-2-3 thua cả 2-3-4.
    /// </summary>
    [Fact]
    public void Thu_tu_cac_chuoi_Lieng_tu_Q_K_A_xuong_A_2_3()
    {
        var chuoi = new[]
        {
            Bai((12, Suit.Bich), (13, Suit.Tep), (1, Suit.Ro)),   // Q-K-A  — to nhất
            Bai((11, Suit.Bich), (12, Suit.Tep), (13, Suit.Ro)),  // J-Q-K
            Bai((10, Suit.Bich), (11, Suit.Tep), (12, Suit.Ro)),  // 10-J-Q
            Bai((2, Suit.Bich), (3, Suit.Tep), (4, Suit.Ro)),     // 2-3-4
            Bai((1, Suit.Bich), (2, Suit.Tep), (3, Suit.Ro)),     // A-2-3  — nhỏ nhất
        };

        for (var i = 0; i + 1 < chuoi.Length; i++)
            Assert.True(LiengHand.Compare(chuoi[i], chuoi[i + 1]) > 0,
                $"{chuoi[i]} phải hơn {chuoi[i + 1]}");

        _out.WriteLine("Q-K-A > J-Q-K > 10-J-Q > 2-3-4 > A-2-3");
    }

    [Fact]
    public void Hai_Anh_so_bang_do_lon_giam_dan()
    {
        var kkq = Bai((13, Suit.Bich), (13, Suit.Tep), (12, Suit.Ro));
        var kqq = Bai((13, Suit.Co), (12, Suit.Bich), (12, Suit.Tep));
        var jjq = Bai((11, Suit.Bich), (11, Suit.Tep), (12, Suit.Co));

        Assert.True(LiengHand.Compare(kkq, kqq) > 0);   // K,K,Q hơn K,Q,Q
        Assert.True(LiengHand.Compare(kqq, jjq) > 0);   // K,Q,Q hơn Q,J,J
    }

    // ── So chất ───────────────────────────────────────────────────────────────────────

    /// <summary>Thứ tự chất: rô &gt; cơ &gt; chuồn &gt; bích. KHÔNG theo mã chất thô (0..3).</summary>
    [Theory]
    [InlineData(Suit.Ro, Suit.Co)]
    [InlineData(Suit.Co, Suit.Tep)]
    [InlineData(Suit.Tep, Suit.Bich)]
    public void Chat_manh_theo_thu_tu_ro_co_chuon_bich(Suit manh, Suit yeu)
    {
        Assert.True(LiengHand.ChatManh(manh) > LiengHand.ChatManh(yeu));
    }

    /// <summary>
    /// Bằng điểm ⇒ so lá có chất cao nhất của MỖI NGƯỜI.
    /// Ví dụ trong câu hỏi đã chốt: 5♦3♠K♣ gặp 9♥2♦J♠ — cả hai đều có lá rô, so độ lớn 5 &gt; 2.
    /// </summary>
    [Fact]
    public void Bang_diem_thi_so_la_co_chat_cao_nhat()
    {
        var a = Bai((5, Suit.Ro), (3, Suit.Bich), (13, Suit.Tep));     // 8 điểm, lá rô = 5♦
        var b = Bai((6, Suit.Ro), (2, Suit.Bich), (12, Suit.Tep));     // 8 điểm, lá rô = 6♦
        Assert.Equal(a.Rh, b.Rh);
        Assert.True(LiengHand.Compare(b, a) > 0, "cùng rô thì 6♦ hơn 5♦");

        // Khác chất: ai có chất cao hơn thì thắng, BẤT KỂ lá đó to hay nhỏ.
        var coRoNho = Bai((2, Suit.Ro), (6, Suit.Bich), (13, Suit.Bich));   // 8 điểm, lá rô = 2♦
        var coCoTo = Bai((8, Suit.Co), (13, Suit.Bich), (12, Suit.Bich));   // 8 điểm, lá cơ = 8♥
        Assert.Equal(coRoNho.Rh, coCoTo.Rh);
        Assert.True(LiengHand.Compare(coRoNho, coCoTo) > 0, "rô thắng cơ dù lá rô nhỏ hơn");
    }

    /// <summary>
    /// 🔴 BÀI THƯỜNG BẰNG ĐIỂM THÌ KHÔNG SO ĐỘ LỚN BA LÁ — đi thẳng xuống so chất.
    ///
    /// Bản đầu của <c>LiengHand</c> lỡ chèn một bước so độ lớn vào giữa, và nó đổi người thắng
    /// ở rất nhiều ván. Bài này giữ cho bước thừa đó không quay lại: K♣ to hơn Q♣ nhưng THUA,
    /// vì bên kia cầm lá rô lớn hơn.
    /// </summary>
    [Fact]
    public void Bai_thuong_bang_diem_KHONG_so_do_lon_truoc()
    {
        var coKBich = Bai((5, Suit.Ro), (3, Suit.Bich), (13, Suit.Tep));   // 8 điểm, lá to nhất K♣
        var coQBich = Bai((6, Suit.Ro), (2, Suit.Bich), (12, Suit.Tep));   // 8 điểm, lá to nhất Q♣

        Assert.True(LiengHand.Compare(coQBich, coKBich) > 0,
            "6♦ hơn 5♦ ⇒ bên có Q♣ thắng, dù bên kia có K♣");
        _out.WriteLine($"{coQBich} thắng {coKBich} — phân định bằng 6♦ vs 5♦, K♣ không cứu được");
    }

    /// <summary>
    /// Trong một bài có HAI lá cùng chất cao nhất thì lấy lá TO HƠN làm đại diện.
    /// Đọc từ câu "2 lá lớn nhất cùng chất thì so độ lớn".
    /// </summary>
    [Fact]
    public void Co_hai_la_cung_chat_cao_nhat_thi_lay_la_to_hon()
    {
        var x = Bai((3, Suit.Ro), (9, Suit.Ro), (13, Suit.Bich));        // 3+9 = 12 → 2 điểm
        var y = Bai((4, Suit.Ro), (8, Suit.Bich), (12, Suit.Tep));       // 4+8 = 12 → 2 điểm

        Assert.Equal(La(9, Suit.Ro), x.LaPhanDinh);   // hai lá rô ⇒ lấy lá TO hơn
        Assert.Equal(La(4, Suit.Ro), y.LaPhanDinh);
        Assert.Equal(x.Rh, y.Rh);
        Assert.True(LiengHand.Compare(x, y) > 0, "9♦ đại diện phải hơn 4♦");
    }

    // ── Bẫy đã biết ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// 🔴 <c>rh</c> phải luôn nằm trong 0..12. Quá 12 thì <c>LiengScoreUI.setScore</c> rơi hết
    /// mọi nhánh và vẽ sprite RỖNG — không lỗi, không log, chỉ là ô đó trống.
    /// </summary>
    [Fact]
    public void Rh_luon_nam_trong_0_den_12()
    {
        foreach (var (a, b, c) in MoiBoBaLa())
        {
            var rh = new LiengHand(a, b, c).Rh;
            Assert.InRange(rh, 0, 12);
        }
    }

    /// <summary>
    /// 🔴 Liêng KHÔNG có luật "Át Rô thắng tất" — đó là luật riêng của Ba Cây, cài sẵn trong
    /// <see cref="Card.Compare"/> ở lớp DÙNG CHUNG. Bài này chốt rằng luật Liêng không lỡ mượn
    /// nó: một bài có A♦ mà điểm thấp vẫn phải thua bài điểm cao.
    /// </summary>
    [Fact]
    public void KHONG_co_luat_At_Ro_thang_tat_cua_Ba_Cay()
    {
        // ⚠️ Chọn bài cẩn thận: A♦ K♠ Q♠ KHÔNG dùng được vì nó chính là Q-K-A, tức một con
        // Liêng — bản nháp của bài kiểm này đã sập đúng bẫy đó. Lấy A♦ với hai lá rời rạc.
        var coAtRo = Bai((1, Suit.Ro), (13, Suit.Bich), (10, Suit.Tep));     // 1 điểm
        var chinDiem = Bai((9, Suit.Bich), (12, Suit.Bich), (10, Suit.Co));  // 9 điểm
        Assert.Equal(1, coAtRo.Rh);
        Assert.Equal(9, chinDiem.Rh);

        Assert.True(LiengHand.Compare(chinDiem, coAtRo) > 0, "Át Rô KHÔNG cứu được bài 1 điểm");

        // Và để chắc bài kiểm này có răng: Card.Compare (luật Ba Cây) thì ngược lại hẳn.
        Assert.True(Card.Compare(La(1, Suit.Ro), La(9, Suit.Bich)) > 0);
    }

    /// <summary>
    /// Thuật toán chấm bài của client SAU KHI VÁ (bản Roy88), chép từ
    /// <c>C:/ClientCaoRua/assets/cardgame/scripts/LiengController.js</c>.
    /// Khác bản Go88 đúng một nhánh: nhận thêm <c>[1,12,13]</c> là Liêng.
    /// </summary>
    private static int ChamNhuClientDaVa(Card a, Card b, Card c)
    {
        int[] n = [a.Rank, b.Rank, c.Rank];

        var totalScore = 0;
        foreach (var x in n) if (x < 10) totalScore += x;
        totalScore %= 10;

        if (n[0] == n[1] && n[0] == n[2])
        {
            totalScore = 12;
        }
        else if (n[0] != n[1] && n[0] != n[2] && n[1] != n[2])
        {
            var s = (int[])n.Clone();
            Array.Sort(s);
            if (s[2] - s[1] == 1 && s[1] - s[0] == 1) totalScore = 11;
            else if (s[0] == 1 && s[1] == 12 && s[2] == 13) totalScore = 11;   // 🔴 bản vá
        }
        else
        {
            if (n[0] > 10 && n[1] > 10 && n[2] > 10) totalScore = 10;
        }

        return totalScore;
    }

    /// <summary>
    /// 🔴 BÀI CHỐT BẢN VÁ CLIENT: sau khi vá, server và client phải khớp Ở MỌI BỘ — lệch 0.
    ///
    /// Bài <see cref="Cham_bai_TRUNG_client_o_moi_bo_tru_dung_ho_Q_K_A"/> đo khoảng cách với bản
    /// Go88 GỐC (đúng 64 bộ). Bài này đo khoảng cách với bản Roy88 ĐÃ VÁ, và con số phải là 0.
    ///
    /// Hai bài đi thành cặp: một cái chốt "ta cố ý lệch đúng chỗ nào", một cái chốt "bản vá đã
    /// bịt hết chỗ đó". Thiếu bài này thì bản vá client có thể thiếu hoặc quá tay mà không ai biết.
    /// </summary>
    [Fact]
    public void Sau_ban_va_client_thi_server_va_client_KHOP_MOI_BO()
    {
        var lech = 0;
        foreach (var (a, b, c) in MoiBoBaLa())
        {
            var cua_ta = new LiengHand(a, b, c).Rh;
            var cua_client = ChamNhuClientDaVa(a, b, c);
            if (cua_ta != cua_client)
            {
                lech++;
                Assert.Fail($"Lệch ở {a} {b} {c}: server={cua_ta} client(đã vá)={cua_client}");
            }
        }
        Assert.Equal(0, lech);
        _out.WriteLine("22.100 bộ ba lá — server và client đã vá khớp HOÀN TOÀN, lệch 0");
    }
}

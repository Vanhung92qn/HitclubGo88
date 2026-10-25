using CardGame.Server.Games.Cards;
namespace CardGame.Server.Games.BaCay.Rules;

/// <summary>
/// Hạng bài Cào Rùa. Chỉ có hai — đây là chủ đích, không phải làm thiếu.
///
/// 🔴 Biến thể cũ có thêm Sáp, Vảy, Mười Át Rô kèm hệ số nhân ×3 ×4. Chúng biến mất theo
/// chuông, và đó là HỆ QUẢ TẤT YẾU chứ không phải một quyết định riêng: hệ số nhân sinh ra
/// để nhân <b>khoản cược đặt với chuông</b>. Không còn chuông thì không còn chỗ nào để nhân,
/// nên giữ lại Sáp/Vảy sẽ ra một bộ luật không nhất quán.
/// </summary>
public enum HandRank
{
    /// <summary>Bài thường — so bằng điểm 0..9.</summary>
    Thuong = 0,

    /// <summary>Ba Tây: cả ba lá đều là J, Q hoặc K. Thắng luôn, không cần tính điểm.</summary>
    BaTay = 1,
}

/// <summary>
/// Bộ ba lá và kết quả chấm điểm, theo luật <b>Cào Rùa</b> của Go88.
/// Bất biến — chấm một lần lúc dựng.
///
/// Luật lấy nguyên từ ảnh luật chơi Go88 đóng gói trong client
/// (<c>assets/resources/Help/luatCHoiBaCay.png</c>):
///
/// • 10, J, Q, K = 0 điểm; A = 1 điểm; còn lại tính theo mặt.
/// • Tổng 3 lá lấy hàng đơn vị: 19 → 9, 30 → 0.
/// • <b>Ba Tây &gt; 9 &gt; 8 &gt; … &gt; 0</b> — chú ý 0 (bù) là THẤP NHẤT.
/// • Hoà ở đỉnh thì rút thêm lá, xem <see cref="DiemLaRutThem"/>.
///
/// ⚠ Khác biến thể cũ ở một chỗ dễ sót: bản cũ quy tổng 0 thành 10 nên 10 là điểm cao nhất.
/// Cào Rùa KHÔNG làm thế — 0 là bù, thua tất.
/// </summary>
public sealed class BaCayHand
{
    public IReadOnlyList<Card> Cards { get; }

    /// <summary>Điểm 0..9. Vô nghĩa khi <see cref="Rank"/> là <see cref="HandRank.BaTay"/>.</summary>
    public int Diem { get; }

    public HandRank Rank { get; }

    /// <summary>
    /// Đúng bộ J♥ Q♥ K♥ — thưởng ×3 tiền sàn (luật Go88).
    ///
    /// Chỉ có ĐÚNG MỘT tổ hợp trong 22.100 bộ ba lá, tức khoảng 0,0045%. Hiếm tới mức nó là
    /// phần thưởng kể chuyện được, không phải nguồn rò tiền.
    /// </summary>
    public bool LaJQKCo { get; }

    public BaCayHand(Card a, Card b, Card c)
    {
        Cards = [a, b, c];

        Diem = (a.Value + b.Value + c.Value) % 10;
        Rank = LaChatTay(a) && LaChatTay(b) && LaChatTay(c) ? HandRank.BaTay : HandRank.Thuong;

        LaJQKCo = a.Suit == Suit.Co && b.Suit == Suit.Co && c.Suit == Suit.Co
                  && Rank == HandRank.BaTay;
    }

    /// <summary>J, Q, K — ba lá "chất tây". Đủ ba lá loại này là Ba Tây.</summary>
    private static bool LaChatTay(Card x) => x.Rank is 11 or 12 or 13;

    /// <summary>
    /// So hai bài. Trả &gt;0 nếu <paramref name="x"/> thắng, &lt;0 nếu thua, <b>0 nếu hoà</b>.
    ///
    /// Hoà ở đây KHÔNG phải chia đôi — nó có nghĩa "phải rút thêm lá để phân định"
    /// (xem <see cref="DiemLaRutThem"/>). Cào Rùa không có bước so lá lớn nhất như bản cũ:
    /// bằng điểm là bằng điểm, và luật chính thức bảo rút thêm.
    /// </summary>
    public static int Compare(BaCayHand x, BaCayHand y)
    {
        if (x.Rank != y.Rank) return x.Rank > y.Rank ? 1 : -1;
        if (x.Rank == HandRank.BaTay) return 0;          // cùng Ba Tây → rút thêm
        return x.Diem.CompareTo(y.Diem);
    }

    /// <summary>
    /// Độ lớn của lá rút thêm khi hoà: <c>K = Q = J = 10 &lt; A &lt; 2 &lt; … &lt; 9</c>.
    ///
    /// Nhìn kỹ thì đây chính là ĐIỂM của lá bài: bốn lá 10/J/Q/K đều 0 điểm nên bằng nhau và
    /// bét bảng, A được 1, còn lại tính theo mặt. Không phải luật thứ hai cần nhớ riêng.
    /// </summary>
    public static int DiemLaRutThem(Card x) => x.Value % 10;

    public override string ToString() =>
        Rank == HandRank.BaTay
            ? $"{string.Join(" ", Cards)} = Ba Tây{(LaJQKCo ? " (J♥Q♥K♥)" : "")}"
            : $"{string.Join(" ", Cards)} = {Diem} điểm";
}

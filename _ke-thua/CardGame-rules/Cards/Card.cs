namespace CardGame.Server.Games.Cards;

// 🔴 Lá bài, chất và bộ bài KHÔNG thuộc riêng Ba Cây — chúng là nguyên liệu chung của cả họ
// game bài. Trước đây chúng nằm trong `Games.BaCay.Rules`, nên game thứ hai (Liêng) muốn dùng
// thì phải viết `using CardGame.Server.Games.BaCay.Rules;` ở đầu mỗi tệp — một lời nói dối về
// chỗ thuộc về, và nó sẽ nhân lên theo từng game mới (Poker, TLMN, Mậu Binh, Phỏm…).
//
// ⚠️ Mã hoá `ordinal = (rank-1)*4 + suit` là thứ ĐI TRÊN DÂY, đã đối chiếu khớp với client
// Go88 cho CẢ Ba Cây lẫn Liêng. Đừng đổi.

/// <summary>Chất bài. Thứ tự chỉ dùng để mã hoá, KHÔNG quyết định ai lớn hơn ai.</summary>
public enum Suit
{
    Bich = 0,   // ♠
    Tep = 1,    // ♣
    Ro = 2,     // ♦
    Co = 3,     // ♥
}

/// <summary>
/// Một lá bài, mã hoá gọn thành một số 0..51.
///
/// <c>ordinal = (rank - 1) * 4 + suit</c> với rank 1..13 (A=1 … K=13), suit 0..3.
/// Cố ý KHÔNG bê nguyên cách mã hoá của engine cũ (ở đó <c>AT_RO = 27</c> với công thức
/// khác) — mã mới tự nhất quán, còn LUẬT thì giữ y nguyên.
/// </summary>
public readonly record struct Card(int Ordinal)
{
    public const int DeckSize = 52;

    /// <summary>1 = Át, 11/12/13 = J/Q/K.</summary>
    public int Rank => Ordinal / 4 + 1;

    public Suit Suit => (Suit)(Ordinal % 4);

    /// <summary>
    /// Điểm dùng để cộng. Át = 1; 10, J, Q, K đều = 10.
    /// (Cộng xong lấy dư cho 10 nên bốn lá này tương đương nhau.)
    /// </summary>
    public int Value => Rank > 10 ? 10 : Rank;

    /// <summary>
    /// Át Rô — lá MẠNH NHẤT tuyệt đối khi so lá đơn, trên cả K.
    /// Đây là luật riêng của Ba Cây, engine cũ xử ở <c>Card.CompareTo</c>.
    /// </summary>
    public bool IsAtRo => Rank == 1 && Suit == Suit.Ro;

    /// <summary>So hai lá. Át Rô luôn thắng; còn lại so theo rank, chất không tính.</summary>
    public static int Compare(Card a, Card b)
    {
        if (a.IsAtRo || b.IsAtRo) return a.IsAtRo ? (b.IsAtRo ? 0 : 1) : -1;
        return a.Rank.CompareTo(b.Rank);
    }

    public override string ToString()
    {
        var r = Rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => Rank.ToString() };
        var s = Suit switch { Suit.Bich => "♠", Suit.Tep => "♣", Suit.Ro => "♦", _ => "♥" };
        return r + s;
    }
}

/// <summary>
/// Bộ bài 52 lá, xáo bằng Fisher–Yates với nguồn ngẫu nhiên MẬT MÃ.
///
/// 🔒 Dùng <see cref="System.Security.Cryptography.RandomNumberGenerator"/> chứ không phải
/// <see cref="Random"/>: <see cref="Random"/> có hạt giống đoán được, mà kết quả chia bài là
/// thứ trực tiếp quyết định tiền. Đây là bất biến bảo mật, không phải tối ưu.
/// </summary>
public sealed class Deck
{
    private readonly Card[] _cards = [.. Enumerable.Range(0, Card.DeckSize).Select(i => new Card(i))];
    private int _next;

    public int Remaining => Card.DeckSize - _next;

    public void Shuffle()
    {
        // Fisher–Yates: mỗi hoán vị có xác suất bằng nhau.
        for (var i = _cards.Length - 1; i > 0; i--)
        {
            var j = System.Security.Cryptography.RandomNumberGenerator.GetInt32(i + 1);
            (_cards[i], _cards[j]) = (_cards[j], _cards[i]);
        }
        _next = 0;
    }

    public Card Draw()
    {
        if (_next >= _cards.Length) throw new InvalidOperationException("Bộ bài đã hết lá");
        return _cards[_next++];
    }
}

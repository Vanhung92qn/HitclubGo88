using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;

namespace CardGame.Server.Games.TienLen.State;

/// <summary>Một người trong ván Tiến Lên.</summary>
public sealed class TienLenNguoiVan
{
    public required int Ghe { get; init; }
    public required long AccountId { get; init; }

    /// <summary>Bài còn trên tay. Rỗng = đã hết bài (về đích).</summary>
    public required List<Card> Bai { get; init; }

    /// <summary>Thứ hạng về đích — ô <c>wI</c>. 0 = chưa về.</summary>
    public int ThuHang { get; set; }

    /// <summary>Đã bỏ lượt trong VÒNG hiện tại. Xoá sạch mỗi khi mở vòng mới.</summary>
    public bool DaBoLuot { get; set; }

    /// <summary>
    /// The last combo this player put on the table, as ordinals. Empty until they play.
    ///
    /// 🔴 Needed by the END-OF-ROUND frame, not by the rules. Measured on real Go88 traffic:
    /// in <c>cmd 252</c>, a player whose hand is empty carries <c>dCs</c> — the cards they went
    /// out with — while a player still holding cards carries no <c>dCs</c> field at all. The
    /// client relies on that exact split:
    /// <code>
    ///   var r = ps[o].dCs, l = ps[o].cs;
    ///   if (0 == l.length &amp;&amp; r.length > 0 &amp;&amp; …)   // replays their final move
    /// </code>
    /// For someone still holding cards <c>l.length == 0</c> is false and <c>&amp;&amp;</c>
    /// short-circuits, so the missing <c>dCs</c> is never touched. For someone who went out it
    /// IS touched — and if the server left it off, that is a TypeError in the middle of the
    /// end-of-round animation.
    ///
    /// The table cannot reconstruct this after the fact: <c>LaTrenBan</c> only ever holds the
    /// most recent play on the table, so in a 3 or 4 seat round the players who went out earlier
    /// would have nothing to report. Each player has to remember their own last move.
    /// </summary>
    public List<int> LastPlayed { get; } = [];

    public bool ConBai => Bai.Count > 0;

    /// <summary>Còn phải chơi: còn bài VÀ chưa bỏ lượt vòng này.</summary>
    public bool ConChoi => ConBai && !DaBoLuot;
}

/// <summary>
/// Trạng thái một ván Tiến Lên Miền Nam.
///
/// ── VÌ SAO MÁY QUẢN LƯỢT NẰM Ở ĐÂY, KHÔNG NẰM Ở LỚP BÀN ─────────────────────────────────
/// Đây là bài học rút từ Liêng: toàn bộ máy quản lượt của Liêng nằm trong tầng LUẬT THUẦN
/// (<c>LiengBetting</c>/<c>LiengRoundState</c>), và chính vì vậy mới kiểm được 20.000 ván
/// ngoài tuyến. Kéo lượt lên lớp bàn là mất khả năng đó — muốn kiểm phải dựng cả tầng mạng.
///
/// Nên lớp này KHÔNG biết gì về socket, về gói tin, về ví.
/// </summary>
public sealed class TienLenRoundState
{
    public required long RoundId { get; init; }

    /// <summary>Theo GHẾ.</summary>
    public Dictionary<int, TienLenNguoiVan> Players { get; } = [];

    /// <summary>
    /// Bài đang trên bàn. <see cref="TienLenBo.Khong"/> = VÒNG TỰ DO (ra gì cũng được).
    /// </summary>
    public NuocDi TrenBan { get; set; } = NuocDi.BanTrong;

    /// <summary>Lá của bộ đang trên bàn — để gửi lại cho người vào giữa ván (ô <c>ldc</c>).</summary>
    public List<Card> LaTrenBan { get; } = [];

    /// <summary>
    /// Every card played by anyone this round, in order, as ordinals.
    ///
    /// Unlike <see cref="LaTrenBan"/> this is never cleared by <see cref="MoVongMoi"/> — it is the
    /// round's memory, not the current trick. It exists so a bot can count: once all four twos
    /// have appeared an ace is the best card left, and holding one back for a threat that can no
    /// longer come is simply a lost trick.
    ///
    /// 🔒 Public information. Every one of these cards was laid face up in front of the whole
    /// table; an attentive human knows the same set.
    /// </summary>
    public List<int> DaDanhCaVan { get; } = [];

    /// <summary>
    /// Every refusal this round: seat, and what was on the table when they declined it.
    ///
    /// Kept for the whole round, not per trick, and that is the point — a hand only ever shrinks,
    /// so a player who passed on a pair of eights in the first trick still has no pair above
    /// eight in the last. It is the most reliable read available, and it costs nothing to record
    /// because every player watched it happen.
    /// </summary>
    public List<(int Ghe, int Bo, int SoLa, int KhoaCaoNhat)> LichSuBoLuot { get; } = [];

    /// <summary>Ghế đã ra bộ đang trên bàn. Lượt quay về đúng ghế này ⇒ MỞ VÒNG MỚI.</summary>
    public int GheRaBai { get; set; } = -1;

    /// <summary>Ghế đang tới lượt. <c>null</c> = ván đã xong.</summary>
    public int? LuotCua { get; set; }

    /// <summary>Số người đã về đích — dùng cấp <see cref="TienLenNguoiVan.ThuHang"/>.</summary>
    public int SoNguoiDaVe { get; set; }

    public bool DaChot { get; set; }

    public TienLenNguoiVan? Nguoi(int ghe) => Players.GetValueOrDefault(ghe);

    /// <summary>Những người còn bài trên tay.</summary>
    public IEnumerable<TienLenNguoiVan> ConBai => Players.Values.Where(p => p.ConBai);

    /// <summary>
    /// Ghế kế tiếp còn phải chơi, đi theo chiều tăng dần của số ghế.
    /// Trả <c>null</c> nếu không còn ai.
    ///
    /// ⚠️ Client vẽ theo <c>tP</c> server gửi chứ không tự suy, nên chiều đi ở đây là chiều
    /// DUY NHẤT — không cần khớp với cách client xếp ghế trên màn hình.
    /// </summary>
    public int? GheKeTiep(int tu)
    {
        var n = Players.Count == 0 ? 0 : Players.Keys.Max() + 1;
        for (var b = 1; b <= n; b++)
        {
            var g = (tu + b) % n;
            if (Nguoi(g) is { ConChoi: true }) return g;
        }
        return null;
    }

    /// <summary>
    /// Mở vòng mới: dọn bàn, xoá mọi cờ bỏ lượt.
    ///
    /// 🔴 Client TỰ nhận ra vòng mới bằng cách đếm số người bỏ lượt
    /// (<c>TLMNRemakeController.js:1040-1049</c> <c>addBoLuotPlayer</c> → <c>setNewRound</c>
    /// khi <c>listBoLuotPlayer.length &gt;= numplayersPlaying - 1</c>) — server KHÔNG gửi
    /// khung riêng nào báo vòng mới. Nghĩa là server và client phải đếm GIỐNG NHAU, nếu không
    /// client tưởng còn bài trên bàn trong khi server đã dọn.
    /// </summary>
    public void MoVongMoi(int gheMo)
    {
        TrenBan = NuocDi.BanTrong;
        LaTrenBan.Clear();
        GheRaBai = -1;
        foreach (var p in Players.Values) p.DaBoLuot = false;
        LuotCua = Nguoi(gheMo) is { ConChoi: true } ? gheMo : GheKeTiep(gheMo);
    }
}

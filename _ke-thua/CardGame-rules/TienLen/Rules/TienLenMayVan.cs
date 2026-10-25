using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.State;

namespace CardGame.Server.Games.TienLen.Rules;

/// <summary>Vì sao một nước đi bị từ chối. Client hiện popup qua <c>cmd 1</c>.</summary>
public enum TienLenTuChoi
{
    Khong = 0,
    KhongPhaiLuot,
    VanDaXong,
    KhongCoLaDo,
    BoBaiKhongHopLe,
    KhongChatDuoc,
    KhongDuocBoLuotVongTuDo,
}

/// <summary>
/// Kết quả một hành động.
///
/// <para><paramref name="PlayedCards"/> — the cards this action put on the table, or <c>null</c>
/// when the action was a pass. 🔴 THE RULES LAYER STATES THIS; THE TABLE LAYER MUST NOT INFER IT.</para>
///
/// <para>
/// Why it exists: <c>SimmsTienLenTable.HetGioLuot</c> used to work out "played or passed" by
/// snapshotting <c>van.LaTrenBan</c> before and after the call and comparing. That comparison
/// cannot tell two different events apart — cards were added, versus the table was WIPED because
/// the pass closed the round (<c>TienLenRoundState.MoVongMoi</c> clears <c>LaTrenBan</c>). A pass
/// that closes the round therefore looked like "played", and the server sent
/// <c>cmd 251 {pS: 1, dCs: []}</c> — "this player just played zero cards".
/// </para>
///
/// <para>
/// The client (faithful Go88 code) then builds an EMPTY combo on the table, so
/// <c>getCardType([])</c> returns undefined, nothing in the hand can beat it, every card is
/// greyed out and the PLAY button is hidden. The player could only sit and wait for the turn to
/// time out. On a 2-seat table every single bot pass closes the round, so it happened every turn.
/// </para>
///
/// <para>
/// Measured against real Go88 traffic (<c>tlmn-vaban-20260923-204031.jsonl</c>): all 59 pass
/// frames carry <c>pS: 2</c> and NO <c>dCs</c> field whatsoever, and not one frame pairs
/// <c>pS: 1</c> with an empty <c>dCs</c>. That is the contract.
/// </para>
/// </summary>
public readonly record struct TienLenKetQua(
    bool HopLe,
    TienLenTuChoi TuChoi,
    bool VeDich,
    bool MoVongMoi,
    IReadOnlyList<int>? PlayedCards = null)
{
    /// <summary>True when this action put cards on the table; false when it was a pass.</summary>
    public bool DidPlay => PlayedCards is not null;

    public static TienLenKetQua Chan(TienLenTuChoi vi) => new(false, vi, false, false);

    public static TienLenKetQua Xong(bool veDich, bool moVongMoi) =>
        new(true, TienLenTuChoi.Khong, veDich, moVongMoi);
}

/// <summary>
/// Máy vận hành một ván Tiến Lên — <b>hàm thuần, không I/O, không socket, không ví</b>.
///
/// Nhờ thuần nên kiểm được hàng vạn ván ngoài tuyến. Đây là ranh giới đã rút ra từ Liêng:
/// toàn bộ máy quản lượt nằm ở tầng luật, lớp bàn chỉ lo dựng gói và đồng hồ.
/// </summary>
public static class TienLenMayVan
{
    /// <summary>
    /// Đánh bài. <paramref name="maLa"/> là mã lá client gửi ở ô <c>cs</c> của cmd 253.
    /// </summary>
    public static TienLenKetQua DanhBai(TienLenRoundState van, int ghe, IReadOnlyList<int> maLa)
    {
        if (van.DaChot) return TienLenKetQua.Chan(TienLenTuChoi.VanDaXong);
        if (van.LuotCua != ghe) return TienLenKetQua.Chan(TienLenTuChoi.KhongPhaiLuot);

        var p = van.Nguoi(ghe);
        if (p is null || !p.ConBai) return TienLenKetQua.Chan(TienLenTuChoi.VanDaXong);

        // 🔴 KIỂM BÀI CÓ THẬT TRÊN TAY — không tin client. Thiếu chốt này thì client bị sửa
        // gửi lên bốn con Át là xong ván.
        var bai = new List<Card>();
        var conLai = new List<Card>(p.Bai);
        foreach (var m in maLa)
        {
            var i = conLai.FindIndex(c => c.Ordinal == m);
            if (i < 0) return TienLenKetQua.Chan(TienLenTuChoi.KhongCoLaDo);
            bai.Add(conLai[i]);
            conLai.RemoveAt(i);
        }
        if (bai.Count == 0) return TienLenKetQua.Chan(TienLenTuChoi.KhongCoLaDo);

        var nuoc = TienLenLuat.Doc(bai);
        if (!nuoc.HopLe) return TienLenKetQua.Chan(TienLenTuChoi.BoBaiKhongHopLe);
        if (!TienLenLuat.ChatDuoc(nuoc, van.TrenBan)) return TienLenKetQua.Chan(TienLenTuChoi.KhongChatDuoc);

        // ── Nhận nước ──────────────────────────────────────────────────────────────────
        p.Bai.Clear();
        p.Bai.AddRange(conLai);

        van.TrenBan = nuoc;
        van.LaTrenBan.Clear();
        van.LaTrenBan.AddRange(bai);
        van.GheRaBai = ghe;

        var veDich = p.Bai.Count == 0;
        if (veDich) p.ThuHang = ++van.SoNguoiDaVe;

        // Snapshot the cards HERE, before ChuyenLuot runs. It may call MoVongMoi, which clears
        // van.LaTrenBan — read it afterwards and the played cards are gone. That is exactly the
        // trap the table layer fell into; see TienLenKetQua.PlayedCards.
        var played = bai.Select(c => c.Ordinal).ToArray();

        // Remember it on the player too — the end-of-round frame needs each player's OWN last
        // move, which the table cannot recover from LaTrenBan. See TienLenNguoiVan.LastPlayed.
        p.LastPlayed.Clear();
        p.LastPlayed.AddRange(played);

        // Round-long memory, never cleared by MoVongMoi — see TienLenRoundState.DaDanhCaVan.
        van.DaDanhCaVan.AddRange(played);

        return ChuyenLuot(van, ghe, veDich) with { PlayedCards = played };
    }

    /// <summary>Bỏ lượt (cmd 254).</summary>
    public static TienLenKetQua BoLuot(TienLenRoundState van, int ghe)
    {
        if (van.DaChot) return TienLenKetQua.Chan(TienLenTuChoi.VanDaXong);
        if (van.LuotCua != ghe) return TienLenKetQua.Chan(TienLenTuChoi.KhongPhaiLuot);

        // 🔴 Vòng tự do KHÔNG được bỏ lượt: bàn trống thì buộc phải ra bài, không thì ván treo
        // vĩnh viễn vì không ai chịu đi đầu.
        if (van.TrenBan.Bo == TienLenBo.Khong)
            return TienLenKetQua.Chan(TienLenTuChoi.KhongDuocBoLuotVongTuDo);

        var p = van.Nguoi(ghe);
        if (p is null || !p.ConBai) return TienLenKetQua.Chan(TienLenTuChoi.VanDaXong);

        p.DaBoLuot = true;

        // Record what they refused. They hold nothing of this shape above it for the rest of the
        // round — see TienLenRoundState.LichSuBoLuot.
        van.LichSuBoLuot.Add((ghe, (int)van.TrenBan.Bo, van.TrenBan.SoLa, van.TrenBan.KhoaCaoNhat));
        return ChuyenLuot(van, ghe, veDich: false);
    }

    /// <summary>
    /// Hết giờ lượt. <b>Chủ dự án đã chốt: coi như BỎ LƯỢT.</b>
    ///
    /// Ở vòng tự do không bỏ lượt được nên phải tự đánh — chọn lá BÉ NHẤT, đúng nghĩa "đi cho
    /// có" và ít phá thế bài nhất.
    /// </summary>
    public static TienLenKetQua HetGioLuot(TienLenRoundState van, int ghe)
    {
        if (van.TrenBan.Bo != TienLenBo.Khong) return BoLuot(van, ghe);

        var p = van.Nguoi(ghe);
        if (p is null || !p.ConBai) return TienLenKetQua.Chan(TienLenTuChoi.VanDaXong);

        var beNhat = p.Bai.OrderBy(TienLenLuat.Khoa).First();
        return DanhBai(van, ghe, [beNhat.Ordinal]);
    }

    /// <summary>
    /// Chuyển lượt, và mở vòng mới khi cần.
    ///
    /// 🔴 BA ĐƯỜNG RA, cả ba đều phải đúng:
    ///   · còn ≥ 2 người có bài  → lượt sang người kế
    ///   · chỉ còn 1 người có bài → ván XONG (người đó là bét)
    ///   · không ai còn phải chơi trong vòng này → MỞ VÒNG MỚI cho người vừa ra bài
    /// </summary>
    private static TienLenKetQua ChuyenLuot(TienLenRoundState van, int ghe, bool veDich)
    {
        // Ván xong khi chỉ còn ≤ 1 người có bài.
        if (van.ConBai.Count() <= 1)
        {
            foreach (var p in van.ConBai) p.ThuHang = ++van.SoNguoiDaVe;
            van.DaChot = true;
            van.LuotCua = null;
            return TienLenKetQua.Xong(veDich, false);
        }

        var ke = van.GheKeTiep(ghe);

        // Không còn ai phải trả lời ⇒ người ra bài cuối được mở vòng mới.
        // Người vừa VỀ ĐÍCH thì không mở được — nhường người kế tiếp còn bài.
        if (ke is null || ke == van.GheRaBai)
        {
            var gheMo = van.GheRaBai;
            if (van.Nguoi(gheMo) is not { ConBai: true })
                gheMo = van.ConBai.OrderBy(p => p.Ghe).First().Ghe;

            van.MoVongMoi(gheMo);
            return TienLenKetQua.Xong(veDich, true);
        }

        van.LuotCua = ke;
        return TienLenKetQua.Xong(veDich, false);
    }

    /// <summary>Câu báo khi một nước bị từ chối — client hiện qua <c>cmd 1</c>.</summary>
    public static string MoTaTuChoi(TienLenTuChoi vi) => vi switch
    {
        TienLenTuChoi.KhongPhaiLuot => "Chưa tới lượt bạn",
        TienLenTuChoi.VanDaXong => "Ván đã kết thúc",
        TienLenTuChoi.KhongCoLaDo => "Bài không hợp lệ",
        TienLenTuChoi.BoBaiKhongHopLe => "Bộ bài không hợp lệ",
        TienLenTuChoi.KhongChatDuoc => "Bài không chặn được bài trên bàn",
        TienLenTuChoi.KhongDuocBoLuotVongTuDo => "Bạn phải ra bài",
        _ => "Không hợp lệ",
    };
}

using CardGame.Server.Games.Lieng.Rules;

namespace CardGame.Server.Games.Lieng.State;

/// <summary>
/// Trạng thái lượt của một người, ĐI TRÊN DÂY ở ô <c>pS</c> (<c>fP.pS</c> và <c>ps[].pS</c>).
/// Giá trị lấy từ <c>GameDefine.js:154-161</c> — KHÔNG phải số tự đặt.
///
/// <c>PlayerStatusUI.listStringText</c> tra chữ theo <c>pS - 1</c>, nên thứ tự phải giữ y nguyên:
/// 1 "Úp" · 2 "Theo" · 3 "Xem" · 4 "Tố" · 5 "Tất tay". <c>TURN = 6</c> vượt mảng nên KHÔNG hiện
/// chữ — đó là đúng ý, nó chỉ đánh dấu "đang tới lượt" ở bản tin vào lại giữa ván.
/// </summary>
public enum LiengPlayState
{
    Up = 1,
    Theo = 2,
    Xem = 3,
    To = 4,
    TatTay = 5,
    ToiLuot = 6,
}

/// <summary>Hành động người chơi gửi lên. Ánh xạ 1-1 với cmd 704/705/706/710.</summary>
public enum LiengHanhDong
{
    /// <summary>cmd 704 — tố thêm. Kèm số tiền.</summary>
    To,

    /// <summary>cmd 705 — theo cho bằng mức cược hiện hành.</summary>
    Theo,

    /// <summary>cmd 710 — xem (check). Chỉ hợp lệ khi đã đặt bằng mức cược.</summary>
    Xem,

    /// <summary>cmd 706 — úp bài (fold).</summary>
    Up,
}

/// <summary>
/// Trạng thái của MỘT người trong MỘT ván Liêng. Dữ liệu thuần, không I/O.
/// Tách khỏi <see cref="Table.Seat"/> vì ghế sống xuyên nhiều ván còn cái này chết theo ván.
/// </summary>
public sealed class LiengPlayerRound
{
    public required int SeatIndex { get; init; }
    public required long AccountId { get; init; }

    /// <summary>
    /// Chip CÒN LẠI trên bàn của người này. Giảm dần khi đặt cược.
    ///
    /// 🔴 Đây là bản sao TRONG BỘ NHỚ của <c>ChipTrenBan</c> dưới SQL, chỉ dùng để chạy ván.
    /// Nguồn sự thật vẫn là SQL; ván chốt xong mới ghi chênh lệch xuống. Đừng đọc ô này để
    /// trả lời "người đó có bao nhiêu tiền" ngoài phạm vi ván.
    /// </summary>
    public long Chip { get; set; }

    /// <summary>
    /// Tổng đã đặt vào nồi TRONG VÁN NÀY, tính cả tiền sàn. Đây chính là ô <c>cb</c> trên dây.
    ///
    /// 🔴 TÍCH LUỸ, không phải phần vừa thêm. Client GÁN TUYỆT ĐỐI khi nhận
    /// (<c>LiengController.js:936 setMoney(r, …)</c>), nên gửi kiểu delta là hiện sai cược ngay
    /// ván đầu.
    /// </summary>
    public long DaDat { get; set; }

    public bool DaUp { get; set; }

    /// <summary>Hết chip — còn trong ván, còn tranh nồi, nhưng không đặt thêm được nữa.</summary>
    public bool TatTay => Chip == 0 && !DaUp;

    /// <summary>Còn phải hành động: chưa úp và còn chip để đặt.</summary>
    public bool ConPhaiHanhDong => !DaUp && Chip > 0;

    /// <summary>Đã hành động trong VÒNG hiện tại chưa. Có người tố là mọi người khác phải trả lời lại.</summary>
    public bool DaHanhDongVongNay { get; set; }

    /// <summary>Trạng thái gần nhất, để gửi xuống ô <c>pS</c>.</summary>
    public LiengPlayState TrangThai { get; set; } = LiengPlayState.Xem;

    /// <summary>
    /// Lúc hành động được chấp nhận gần nhất. Dùng cho chốt chống BẢN SAO — xem
    /// <see cref="LiengRoundState.ChongBamDoi"/>.
    /// </summary>
    public DateTime LucHanhDongCuoi { get; set; } = DateTime.MinValue;

    public LiengHand? Hand { get; set; }

    /// <summary>
    /// Số lá đã tự lật cho cả bàn xem, 0..2.
    ///
    /// 🔴 TRẦN 2 PHẢI DO SERVER GIỮ. Client có lệch một: <c>:1303</c> chặn bằng <c>&lt;= 2</c>
    /// trong khi nút ẩn ở <c>&lt; 2</c> và <c>onBtnSelectCardFlip</c> chặn ở <c>&gt;= 2</c> —
    /// client bị sửa có thể gửi lá thứ ba.
    /// </summary>
    public int SoLaDaLat { get; set; }

    /// <summary>Các lá đã lật, để không ai lật lại cùng một lá cho đủ số.</summary>
    public List<int> LaDaLat { get; } = [];
}

/// <summary>
/// Trạng thái ván Liêng. Tạo mới mỗi ván, vứt đi khi xong — không có chỗ cho rác ván cũ.
/// </summary>
public sealed class LiengRoundState
{
    /// <summary>ID ván, dùng làm khoá ghi sổ tiền.</summary>
    public required long RoundId { get; init; }

    /// <summary>Tiền sàn (ante) mỗi người góp. Chốt lúc mở ván.</summary>
    public required long TienSan { get; init; }

    /// <summary>Ghế mở vòng cược. Xoay mỗi ván cho công bằng vị trí.</summary>
    public required int GheMoVong { get; init; }

    public Dictionary<int, LiengPlayerRound> Players { get; } = [];

    /// <summary>Mức cược hiện hành = <see cref="LiengPlayerRound.DaDat"/> lớn nhất.</summary>
    public long MucCuoc { get; set; }

    /// <summary>Vòng cược hiện tại, 1..<see cref="VongToiDa"/>.</summary>
    public int Vong { get; set; } = 1;

    /// <summary>
    /// Trần số vòng cược = 3, lấy từ ảnh luật Go88 ("Có tối đa 3 vòng cược").
    ///
    /// ⚠️ Client KHÔNG đếm vòng — nó chỉ chạy theo <c>CHANGE_TURN</c>. Nên con số này hoàn toàn
    /// do server quyết, và không có cách nào kiểm chứng từ client. Nguồn duy nhất là ảnh luật.
    /// </summary>
    public const int VongToiDa = 3;

    /// <summary>Ghế đang tới lượt. <c>null</c> = không còn ai phải hành động.</summary>
    public int? LuotCua { get; set; }

    /// <summary>
    /// Khoảng cách tối thiểu giữa HAI hành động được chấp nhận của CÙNG một người.
    ///
    /// ── 🔴 VÌ SAO CẦN, VÀ VÌ SAO CHỐT LƯỢT KHÔNG ĐỦ ─────────────────────────────────────
    /// Chốt lượt chặn được bản sao khi nó tới lúc lượt đang ở người khác. Nhưng khi lượt QUAY
    /// VÒNG về đúng người đó — chuyện thường ở bàn hai người, và luôn xảy ra ngay đầu vòng mới —
    /// thì bản sao KHÔNG phân biệt được với một hành động thật. Đo thật trên bàn 2 người:
    /// ghế 0 tố 500, ghế 1 theo, vòng 2 mở và lượt về ghế 0, bản sao lệnh tố cũ tới ⇒ chip
    /// 9.900 → 9.400 → 8.900. TRỪ HAI LẦN.
    ///
    /// Không có cách nào phân biệt bằng nội dung gói: client Go88 KHÔNG gửi khoá lệnh, và ta
    /// không sửa giao thức được. Nên chốt phải theo THỜI GIAN. Con số 250 ms lấy từ chính
    /// client: nó tự chống bấm dội 300 ms cho nút Tố và 2 giây cho Úp/Theo/Xem, nên hai hành
    /// động THẬT của một người không bao giờ sát hơn thế.
    ///
    /// Đặt <see cref="TimeSpan.Zero"/> để tắt (bàn toàn bot, hoặc bài kiểm dựng tay).
    /// </summary>
    public TimeSpan ChongBamDoi { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Ván đã ngã ngũ chưa (mọi người trừ một đã úp, hoặc đã đủ 3 vòng).</summary>
    public bool DaXong { get; set; }

    // ── Truy vấn ──────────────────────────────────────────────────────────────────────

    /// <summary>Những người CÒN TRONG VÁN (chưa úp) — vẫn tranh nồi kể cả khi đã tất tay.</summary>
    public IEnumerable<LiengPlayerRound> ConTrongVan =>
        Players.Values.Where(p => !p.DaUp);

    /// <summary>Những người còn phải hành động: chưa úp VÀ còn chip.</summary>
    public IEnumerable<LiengPlayerRound> ConPhaiHanhDong =>
        Players.Values.Where(p => p.ConPhaiHanhDong);

    /// <summary>Tổng tiền trong mọi nồi. Dùng để soát bất biến bảo toàn.</summary>
    public long TongNoi => Players.Values.Sum(p => p.DaDat);

    public LiengPlayerRound? Nguoi(int ghe) => Players.GetValueOrDefault(ghe);
}

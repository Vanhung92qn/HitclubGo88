using CardGame.Server.Games.Lieng.State;

namespace CardGame.Server.Games.Lieng.Rules;

/// <summary>Vì sao một hành động bị từ chối. Ghi rõ để log truy được, và để gửi ô <c>mgs</c>.</summary>
public enum LiengTuChoi
{
    KhongCo = 0,
    KhongPhaiLuot,

    /// <summary>Hành động tới quá sát hành động trước của chính người đó — gần chắc là bản sao.</summary>
    BanSaoQuaSat,
    DaUpRoi,
    HetChip,
    VanDaXong,

    /// <summary>Xem (check) khi còn thiếu tiền so với mức cược — phải Theo hoặc Úp.</summary>
    ConThieuTienKhongDuocXem,

    /// <summary>Tố dưới mức tối thiểu (một tiền sàn).</summary>
    ToDuoiMucToiThieu,

    /// <summary>Tố quá số chip đang có.</summary>
    ToQuaSoChip,
}

/// <param name="HopLe">Hành động đã được ghi nhận.</param>
/// <param name="TuChoi">Lý do từ chối. Chỉ có nghĩa khi <paramref name="HopLe"/> là false.</param>
/// <param name="VongKetThuc">Vòng cược vừa xong (mọi người đã theo đủ).</param>
/// <param name="VanKetThuc">Ván ngã ngũ: chỉ còn một người, hoặc đã hết vòng cuối.</param>
public readonly record struct LiengKetQua(
    bool HopLe,
    LiengTuChoi TuChoi,
    bool VongKetThuc,
    bool VanKetThuc)
{
    public static LiengKetQua Chan(LiengTuChoi vi) => new(false, vi, false, false);
}

/// <summary>
/// Máy cược Liêng — ante, lượt đi, tố/theo/xem/úp, và chốt vòng.
///
/// ── THUẦN, CỐ Ý ─────────────────────────────────────────────────────────────────────────────
/// Không socket, không SQL, không đồng hồ. Vào là trạng thái, ra là trạng thái. Nhờ vậy toàn bộ
/// luật tiền của Liêng kiểm được ngoại tuyến, chạy hàng trăm nghìn ván trong một giây, không cần
/// dựng bàn hay client. Phần dây và đồng hồ nằm ở tầng bàn.
///
/// ── 🔴 CHỐNG LỆNH TRÙNG: PHẢI CÓ HAI CHỐT, KHÔNG PHẢI MỘT ───────────────────────────────────
/// Đường Simms KHÔNG có <c>IIdempotencyStore</c> như đường Roy88, và client Liêng có nhánh TỰ GỬI
/// LỆNH thay người chơi, kèm nhánh gửi trùng lặp (hợp đồng §9.4).
///
/// <b>Chốt 1 — đúng lượt.</b> <see cref="XuLy"/> là cửa DUY NHẤT đụng được vào ván, và việc đầu
/// tiên nó làm là hỏi "có đúng lượt anh không". Chốt này chặn bản sao tới lúc lượt đang ở người
/// khác, và chặn luôn lệnh GIẢ MẠO — người này gửi lệnh hộ người kia.
///
/// <b>Chốt 2 — khoảng cách thời gian.</b> Bản đầu của tệp này chỉ có chốt 1, kèm một câu chú
/// thích quả quyết rằng thế là đủ. KHÔNG ĐỦ: khi lượt QUAY VÒNG về đúng người đó — chuyện xảy ra
/// mỗi đầu vòng mới, và rất nhanh ở bàn hai người — thì bản sao trông y hệt một hành động thật.
/// Đo thật: ghế 0 tố 500, ghế 1 theo, vòng 2 mở, bản sao tới ⇒ chip 9.900 → 9.400 → 8.900.
/// Xem <see cref="LiengRoundState.ChongBamDoi"/>.
///
/// Bài học đáng giữ: một chốt bảo mật kèm câu "thế là đủ" mà không có phép thử dựng đúng ca khó
/// thì câu đó chỉ là niềm tin. Ca khó ở đây là lượt quay vòng, và nó chỉ lộ ra khi có người
/// KHÁC đi tìm cách đạp đổ lập luận.
/// </summary>
public static class LiengBetting
{
    /// <summary>
    /// Mở ván: thu tiền sàn của mọi người và đặt lượt đầu.
    ///
    /// Tiền sàn trừ THẲNG vào chip trên bàn — ảnh luật: "Tất cả người chơi sẽ bỏ ra 1 số tiền
    /// bằng nhau trước khi ván chơi bắt đầu."
    ///
    /// 🔴 Người không đủ chip trả tiền sàn thì KHÔNG được vào ván. Cho họ vào với phần thiếu là
    /// tự đẻ ra tiền. Tầng trên phải lọc trước, hàm này chỉ chốt lại lần nữa bằng cách cho họ
    /// tất tay với đúng số chip đang có.
    /// </summary>
    public static void ThuTienSan(LiengRoundState r)
    {
        foreach (var p in r.Players.Values)
        {
            // 🔴 KHÔNG CHIP THÌ KHÔNG VÀO VÁN. Tầng bàn phải lọc trước, đây là chốt thứ hai.
            // Để lọt thì họ có DaDat = 0 mà vẫn tính là "còn trong ván", và bộ dựng nồi lấy
            // mốc từ những người còn trong ván ⇒ không có mốc nào ⇒ trả về KHÔNG NỒI NÀO,
            // trong khi tiền của người đã úp vẫn nằm đó. Đo thật: bảo toàn = False, tiền biến
            // mất khỏi hệ mà không một dòng lỗi nào.
            if (p.Chip <= 0)
            {
                p.DaUp = true;
                p.TrangThai = LiengPlayState.Up;
                continue;
            }

            var thu = Math.Min(r.TienSan, p.Chip);
            p.Chip -= thu;
            p.DaDat += thu;
            p.DaHanhDongVongNay = false;
            p.TrangThai = p.Chip == 0 ? LiengPlayState.TatTay : LiengPlayState.Xem;
        }

        r.MucCuoc = r.Players.Values.Count == 0 ? 0 : r.Players.Values.Max(p => p.DaDat);
        r.Vong = 1;

        // Chỉ còn ≤ 1 người có chip ⇒ không có phép cược nào có nghĩa, vào thẳng lật bài.
        // Xảy ra thật khi mọi người trừ một đã cạn chip ngay ở tiền sàn.
        if (r.ConPhaiHanhDong.Count() <= 1)
        {
            r.DaXong = true;
            r.LuotCua = null;
            return;
        }

        r.LuotCua = LuotDauVong(r, r.GheMoVong);
        if (r.LuotCua is null) r.DaXong = true;
    }

    /// <summary>
    /// Xử một hành động. <b>Cửa duy nhất</b> đụng vào ván — mọi lệnh 704/705/706/710 phải qua đây.
    /// </summary>
    /// <param name="them">
    /// Chỉ dùng với <see cref="LiengHanhDong.To"/>: số tiền tố thêm <b>SAU KHI đã theo</b> cho
    /// bằng mức cược hiện hành.
    ///
    /// 🔴 Đây đúng là con số client gửi lên. <c>LiengController.js:1219-1221</c>:
    /// <c>n = currentBet − tiền tôi đã đặt</c> (phần còn thiếu để theo), rồi
    /// <c>o = chip của tôi − n</c> là trần, và bảng mức tố dựng bằng <c>[b, 2b, 3b, …, o]</c>.
    /// Nên mức cược mới <c>= MucCuoc + them</c>, KHÔNG phải <c>DaDat + them</c>.
    /// </param>
    /// <param name="now">
    /// Thời điểm lệnh tới. 🔴 BẮT BUỘC, không có mặc định — nó là nguyên liệu của chốt chống
    /// BẢN SAO, và một tham số có mặc định là một chốt người ta quên truyền.
    /// </param>
    public static LiengKetQua XuLy(
        LiengRoundState r, int ghe, LiengHanhDong hd, DateTime now, long them = 0)
    {
        if (r.DaXong) return LiengKetQua.Chan(LiengTuChoi.VanDaXong);

        // ── Chốt lượt: thứ chặn lệnh trùng và lệnh giả mạo ────────────────────────────
        if (r.LuotCua != ghe) return LiengKetQua.Chan(LiengTuChoi.KhongPhaiLuot);

        var p = r.Nguoi(ghe);
        if (p is null) return LiengKetQua.Chan(LiengTuChoi.KhongPhaiLuot);
        if (p.DaUp) return LiengKetQua.Chan(LiengTuChoi.DaUpRoi);
        if (p.Chip <= 0) return LiengKetQua.Chan(LiengTuChoi.HetChip);

        // ── Chốt chống BẢN SAO khi lượt đã quay vòng ─────────────────────────────────
        // Chốt lượt ở trên chỉ chặn được bản sao tới lúc lượt đang ở người khác.
        // Xem LiengRoundState.ChongBamDoi để biết vì sao phải có cả chốt này.
        if (r.ChongBamDoi > TimeSpan.Zero && now - p.LucHanhDongCuoi < r.ChongBamDoi)
            return LiengKetQua.Chan(LiengTuChoi.BanSaoQuaSat);

        var conThieu = r.MucCuoc - p.DaDat;

        switch (hd)
        {
            case LiengHanhDong.Up:
                p.DaUp = true;
                p.TrangThai = LiengPlayState.Up;
                break;

            case LiengHanhDong.Xem:
                // Xem chỉ hợp lệ khi đã đặt bằng mức cược. Còn thiếu mà cho Xem là được chơi
                // tiếp mà không trả tiền — người khác mất phần.
                if (conThieu > 0) return LiengKetQua.Chan(LiengTuChoi.ConThieuTienKhongDuocXem);
                p.TrangThai = LiengPlayState.Xem;
                break;

            case LiengHanhDong.Theo:
            {
                // Không đủ chip để theo hết ⇒ tất tay bằng đúng số đang có. Đây là đường BÌNH
                // THƯỜNG, không phải lỗi — và là lý do phải có nồi phụ.
                var tra = Math.Min(conThieu, p.Chip);
                p.Chip -= tra;
                p.DaDat += tra;
                p.TrangThai = p.Chip == 0 ? LiengPlayState.TatTay : LiengPlayState.Theo;
                break;
            }

            case LiengHanhDong.To:
            {
                // 🔴 KIỂM BIÊN TRƯỚC KHI CỘNG. Bản đầu viết `canTra = conThieu + them` rồi mới so
                // với chip — với `them` cực lớn thì phép cộng TRÀN thành số âm, chốt "tố quá số
                // chip" bị vượt qua, và `Chip -= canTra` (âm) làm chip NỞ RA. Đo thật: gửi
                // long.MaxValue cho chip 700 ⇒ chip thành −9.223.372.036.854.775.307, mức cược âm.
                // Client sửa đổi gửi được con số đó là in tiền. Nên mọi phép so phải làm bằng
                // phép TRỪ trên miền đã biết chắc không tràn.
                if (them <= 0) return LiengKetQua.Chan(LiengTuChoi.ToDuoiMucToiThieu);

                // Trần tố thêm = chip còn lại SAU khi theo. Đúng công thức client dựng bảng mức
                // tố: `o = chip của tôi − (mức cược − tiền tôi đã đặt)` (LiengController.js:1220).
                var tranTo = p.Chip - conThieu;
                if (tranTo <= 0 || them > tranTo) return LiengKetQua.Chan(LiengTuChoi.ToQuaSoChip);

                // Mức tố tối thiểu là một tiền sàn — TRỪ KHI đó là tất tay.
                // 🔴 Bỏ ngoại lệ này là chặn đúng cái nút client đang chào: mức cao nhất trong
                // bảng mức tố luôn là `o` (tất tay), và `o` có thể nhỏ hơn một tiền sàn khi người
                // chơi gần cạn chip. Khi đó người ta bấm tất tay mà server từ chối, không có
                // đường nào khác để đi tiếp.
                if (them < r.TienSan && them != tranTo)
                    return LiengKetQua.Chan(LiengTuChoi.ToDuoiMucToiThieu);

                var canTra = conThieu + them;   // an toàn: canTra ≤ p.Chip theo hai chốt trên
                p.Chip -= canTra;
                p.DaDat += canTra;
                r.MucCuoc = p.DaDat;
                p.TrangThai = p.Chip == 0 ? LiengPlayState.TatTay : LiengPlayState.To;

                // 🔴 Có người tố ⇒ mọi người khác PHẢI trả lời lại, kể cả người đã hành động
                // trong vòng này. Quên dòng này là vòng đóng sớm và người bị tố mất quyền theo.
                foreach (var k in r.Players.Values)
                    if (k.SeatIndex != ghe) k.DaHanhDongVongNay = false;
                break;
            }
        }

        p.DaHanhDongVongNay = true;
        p.LucHanhDongCuoi = now;

        // ── Ván ngã ngũ vì chỉ còn một người ──────────────────────────────────────────
        if (r.ConTrongVan.Count() <= 1)
        {
            r.DaXong = true;
            r.LuotCua = null;
            return new LiengKetQua(true, LiengTuChoi.KhongCo, VongKetThuc: true, VanKetThuc: true);
        }

        // ── Vòng xong chưa? ───────────────────────────────────────────────────────────
        if (!VongDaXong(r))
        {
            var ke = NguoiKeTiep(r, ghe);
            if (ke is not null)
            {
                r.LuotCua = ke;
                return new LiengKetQua(true, LiengTuChoi.KhongCo, false, false);
            }
        }

        // Vòng đã xong. Hết cược khi cạn vòng, HOẶC khi chỉ còn ≤ 1 người có chip để đặt —
        // 🔴 lúc đó mọi phép cược đều vô nghĩa vì KHÔNG AI THEO ĐƯỢC. Thiếu chốt này thì bàn
        // quay thêm vòng chỉ để hỏi một người duy nhất, và với nhánh tự-bấm của client thì đó
        // là một vòng lặp hỏi–đáp không ai nhìn thấy.
        if (r.Vong >= LiengRoundState.VongToiDa || r.ConPhaiHanhDong.Count() <= 1)
        {
            r.DaXong = true;
            r.LuotCua = null;
            return new LiengKetQua(true, LiengTuChoi.KhongCo, VongKetThuc: true, VanKetThuc: true);
        }

        MoVongMoi(r);

        // 🔴 Trả ĐÚNG trạng thái sau khi mở vòng. Bản nháp ghi cứng `VanKetThuc: false` ở đây,
        // và nếu MoVongMoi không tìm được ai để đi thì nó báo "ván còn chạy" trong khi ván đã
        // đóng — tầng bàn sẽ ngồi chờ một lượt không bao giờ tới.
        return new LiengKetQua(true, LiengTuChoi.KhongCo, VongKetThuc: true, VanKetThuc: r.DaXong);
    }

    /// <summary>
    /// Hết giờ mà người đó chưa bấm gì. Đối xử như thế nào là QUYẾT ĐỊNH nghiệp vụ, không phải
    /// suy từ client: client chỉ chạy đồng hồ 20 giây rồi thôi, nó không tự gửi lệnh khi hết giờ
    /// (nhánh tự gửi là của hai ô tick "Úp/Xem" và "Theo/Tất tay", do người chơi bật).
    ///
    /// Chọn: <b>còn thiếu tiền thì ÚP, đã đủ thì XEM</b> — đúng nếp mọi bàn tố, và là lựa chọn
    /// không bao giờ lấy thêm tiền của người vắng mặt.
    /// </summary>
    public static LiengKetQua HetGio(LiengRoundState r, int ghe, DateTime now)
    {
        var p = r.Nguoi(ghe);
        if (p is null) return LiengKetQua.Chan(LiengTuChoi.KhongPhaiLuot);
        var conThieu = r.MucCuoc - p.DaDat;

        // 🔴 Đi qua ĐÚNG cửa XuLy, không đi tắt. Đồng hồ của bàn có thể nổ đúng lúc người chơi
        // vừa kịp bấm: khi đó lượt đã sang người khác và XuLy chặn. Đi tắt là ép người ta úp
        // bài ở một lượt không phải của họ.
        return XuLy(r, ghe, conThieu > 0 ? LiengHanhDong.Up : LiengHanhDong.Xem, now);
    }

    /// <summary>
    /// Vòng xong khi mọi người CÒN PHẢI HÀNH ĐỘNG đều đã hành động vòng này VÀ đã đặt đủ mức cược.
    /// Người đã úp và người tất tay không tính — họ không còn quyết định nào để ra.
    /// </summary>
    private static bool VongDaXong(LiengRoundState r) =>
        r.ConPhaiHanhDong.All(p => p.DaHanhDongVongNay && p.DaDat >= r.MucCuoc);

    private static void MoVongMoi(LiengRoundState r)
    {
        r.Vong++;
        foreach (var p in r.Players.Values) p.DaHanhDongVongNay = false;
        r.LuotCua = LuotDauVong(r, r.GheMoVong);
        if (r.LuotCua is null) r.DaXong = true;
    }

    /// <summary>Người đầu vòng: ghế mở vòng nếu còn phải hành động, không thì người kế tiếp.</summary>
    private static int? LuotDauVong(LiengRoundState r, int gheMo)
    {
        var mo = r.Nguoi(gheMo);
        if (mo is not null && mo.ConPhaiHanhDong) return gheMo;
        return NguoiKeTiep(r, gheMo);
    }

    /// <summary>
    /// Người kế tiếp còn phải hành động, đi vòng theo CHỈ SỐ GHẾ tăng dần rồi quay vòng.
    /// Trả <c>null</c> khi không còn ai.
    /// </summary>
    private static int? NguoiKeTiep(LiengRoundState r, int tu)
    {
        var ghe = r.Players.Keys.OrderBy(x => x).ToArray();
        if (ghe.Length == 0) return null;

        // Bắt đầu từ ghế ngay SAU `tu` theo thứ tự vòng tròn.
        var batDau = 0;
        while (batDau < ghe.Length && ghe[batDau] <= tu) batDau++;

        for (var i = 0; i < ghe.Length; i++)
        {
            var g = ghe[(batDau + i) % ghe.Length];
            if (g == tu) continue;
            var p = r.Players[g];
            if (p.ConPhaiHanhDong) return g;
        }

        return null;
    }
}

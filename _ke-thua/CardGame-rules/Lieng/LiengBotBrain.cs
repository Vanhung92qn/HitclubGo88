using CardGame.Server.Bots;
using CardGame.Server.Games.Lieng.Rules;

namespace CardGame.Server.Games.Lieng;

/// <summary>
/// Bộ não bot cho <b>Liêng</b>. Hàm thuần — không I/O, không trạng thái, không đụng bàn.
///
/// ── VÌ SAO KHÔNG DÙNG LẠI ĐƯỢC <c>BaCayBotBrain</c> ─────────────────────────────────────
/// Cào Rùa chỉ có một quyết định duy nhất ("lật bài"), và nó không đổi gì về tiền. Liêng thì
/// mỗi lượt là một quyết định CÓ GIÁ: tố/theo/xem/úp, tối đa 3 vòng. Bot chơi dở ở Liêng
/// không chỉ xấu mặt — theo mô hình dòng tiền thì <b>bot thua là in tiền thật</b>, nên nước
/// đi tệ chảy thẳng ra quỹ.
///
/// ── CÁCH QUYẾT ──────────────────────────────────────────────────────────────────────────
/// Chấm bài ra thang 0..100 rồi so với <b>tỉ lệ nồi</b> (pot odds): phải bỏ <c>CanTheo</c> để
/// tranh nồi <c>TongNoi</c> thì điểm hoà vốn là <c>CanTheo / (TongNoi + CanTheo)</c>. Trên
/// ngưỡng đó thì theo, dưới thì úp — cộng một biên và một chút ngẫu nhiên để không đọc được.
///
/// 🔴 KHÔNG cố làm bot chơi GIỎI. Mục tiêu là chơi <i>hợp lý và khó đoán</i>: bàn có người để
/// ván chạy, và không nướng quỹ vào những nước ngu rõ ràng (theo tới cùng với bài 0 điểm, úp
/// khi đang được xem miễn phí). Bot giỏi hơn người thật là một kiểu gian lận khác.
/// </summary>
public sealed class LiengBotBrain(BotPolicy policy) : IBotBrain
{
    private readonly BotPolicy _policy = policy;

    public int GameId => Contracts.GameId.LiengGo88;

    public BotAction? Decide(in BotView v)
    {
        // 🔴 Bộ điều phối hỏi MỌI bot ở bàn. Không kiểm cờ này thì cả bàn cùng hẹn giờ ra tay
        // rồi ba con kia bị bàn từ chối vì không phải lượt.
        if (!v.DenLuot) return null;

        var suc = SucManh(v.MyHandRank, v.MyHandPoint);

        // ── Được xem miễn phí ───────────────────────────────────────────────────────────
        // Úp lúc này là vứt bài không lý do — kể cả bài rác cũng cứ xem.
        if (v.CanTheo <= 0)
        {
            // Bài mạnh thì thỉnh thoảng mở cược cho nồi to lên; còn lại xem.
            if (suc >= 80 && Random.Shared.Next(100) < 55) return To(v, suc);
            if (suc >= 62 && Random.Shared.Next(100) < 22) return To(v, suc);
            return new BotAction(710, null, Nghi());
        }

        // ── Phải bỏ tiền mới đi tiếp ────────────────────────────────────────────────────

        // Hết chip thì không còn quyết định nào: mọi đường đều là tất tay, để bàn tự xử.
        if (v.Balance <= 0) return null;

        // Điểm hoà vốn theo tỉ lệ nồi, tính bằng phần trăm.
        var noiSauKhiTheo = v.TongNoi + v.CanTheo;
        var hoaVon = noiSauKhiTheo <= 0 ? 50 : (int)(v.CanTheo * 100 / noiSauKhiTheo);

        // Vòng càng sau, đối thủ còn cược tức là họ có bài — siết dần.
        var siet = v.Vong switch { >= 3 => 12, 2 => 6, _ => 0 };

        // Phải bỏ gần hết chip cho một lần theo thì đòi hỏi cao hơn hẳn.
        var natChip = v.CanTheo * 100 / Math.Max(1, v.Balance);
        if (natChip >= 60) siet += 10;

        // 🔴 NGƯỠNG PHẢI MỀM. Bản đầu so thẳng `suc >= nguong` và bộ kiểm offline phơi ra ngay
        // một VÁCH ĐỨNG: bài 0–6 điểm úp 100%, bài từ 7 điểm úp 0%. Đối thủ chơi vài ván là đọc
        // được "bot theo tức là bài ≥ 7" — mà đọc được bot thì họ khai thác được, và bot thua
        // là in tiền thật. Cộng một khoảng dao động làm các nước sát ngưỡng trộn vào nhau.
        //
        // ±12 lấy theo thang điểm: một bậc điểm Liêng đáng 7 (xem SucManh), nên ±12 phủ chừng
        // ba bậc quanh ngưỡng — đủ để không đọc được, chưa đủ để bot theo bằng bài rác.
        var nguong = hoaVon + siet + Random.Shared.Next(-12, 13);

        if (suc >= nguong + 25 && Random.Shared.Next(100) < 45) return To(v, suc);
        if (suc >= nguong) return new BotAction(705, null, Nghi());

        // Dưới ngưỡng: phần lớn là úp, nhưng thỉnh thoảng theo liều để không bị đọc bài —
        // chỉ khi khoản phải bỏ còn nhỏ so với chip.
        if (natChip <= 8 && Random.Shared.Next(100) < 18) return new BotAction(705, null, Nghi());

        return new BotAction(706, null, Nghi());
    }

    /// <summary>
    /// Chấm bài ra thang 0..100.
    ///
    /// Thang hạng của Liêng: điểm 0..9 &lt; Ảnh (10) &lt; Liêng (11) &lt; Sáp (12) —
    /// xem <see cref="LoaiBaiLieng"/>. Sáp là cùng QUÂN, không phải cùng chất.
    /// </summary>
    private static int SucManh(int rh, int diem) => rh switch
    {
        >= (int)LoaiBaiLieng.Sap => 98,
        (int)LoaiBaiLieng.Lieng => 90,
        (int)LoaiBaiLieng.Anh => 78,
        // Bài thường: `rh` chính là điểm 0..9. Dùng `diem` phòng khi bàn chỉ điền một trong hai.
        _ => Math.Clamp(Math.Max(rh, diem), 0, 9) * 7,
    };

    /// <summary>
    /// Tố. Số tiền là <b>phần thêm</b> trên mức cược hiện hành (đúng nghĩa ô <c>b</c> mà người
    /// thật gửi ở cmd 704 — xem <c>LiengGame.XuLyLenhTrongBan</c>).
    ///
    /// Cỡ tố tính theo mức cược bàn, không theo nồi: nồi to lên thì tố theo nồi sẽ phình rất
    /// nhanh ở bàn toàn bot, và nhìn ra ngay là máy.
    /// </summary>
    private BotAction To(in BotView v, int suc)
    {
        var lan = suc >= 90 ? Random.Shared.Next(2, 5) : Random.Shared.Next(1, 3);
        var them = v.TableBet * lan;

        // Không tố quá số chip còn lại SAU KHI đã theo — nếu không thì lệnh bị bàn chối và
        // bot mất lượt.
        var tran = v.Balance - v.CanTheo;
        if (tran <= 0) return new BotAction(705, null, Nghi());
        if (them > tran) them = tran;
        if (them <= 0) return new BotAction(705, null, Nghi());

        return new BotAction(704, them, Nghi());
    }

    /// <summary>
    /// Thời gian "nghĩ". Bắt buộc khác 0 và phải tản ra: bấm tức thì, hoặc bấm đều tăm tắp,
    /// đều là dấu hiệu lộ bot rõ nhất mà người chơi nhận ra được.
    /// Cùng cách với <c>BaCayBotBrain.Nghi</c> — cố ý giống, để hai game không có hai "nhịp tay"
    /// khác nhau mà người chơi quen mặt nhận ra.
    /// </summary>
    private TimeSpan Nghi()
    {
        var min = _policy.ThinkMin.TotalMilliseconds;
        var max = _policy.ThinkMax.TotalMilliseconds;
        var r = Random.Shared.NextDouble();
        return TimeSpan.FromMilliseconds(min + (max - min) * r * r);
    }
}

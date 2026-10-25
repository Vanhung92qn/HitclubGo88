using CardGame.Server.Games.Lieng.State;

namespace CardGame.Server.Games.Lieng.Rules;

/// <summary>
/// Một NỒI và những ghế được tranh nó.
/// </summary>
/// <param name="SoTien">Tiền trong nồi này.</param>
/// <param name="GheDuTranh">
/// Ghế được tranh nồi này — chỉ người CHƯA ÚP và đã đặt đủ tới mốc của nồi.
/// Người đã úp vẫn góp tiền vào nồi nhưng KHÔNG có tên ở đây.
/// </param>
public readonly record struct LiengNoi(long SoTien, IReadOnlyList<int> GheDuTranh);

/// <summary>
/// Dựng nồi chính và các NỒI PHỤ khi có người tất tay.
///
/// ── VÌ SAO CẦN NỒI PHỤ ──────────────────────────────────────────────────────────────────────
/// Người tất tay 300 không thể ăn phần tiền mà hai người khác đặt thêm 700 sau lưng họ. Gộp tất
/// vào một nồi là hoặc cho họ ăn tiền không được quyền ăn, hoặc cướp của họ phần họ có quyền.
/// Client Go88 đã vẽ sẵn nhiều nồi: <c>LiengController.js:1046-1068</c> duyệt mảng <c>pots</c>,
/// dựng một khối chip riêng cho từng nồi rồi bay về đúng người thắng nồi đó.
///
/// ── BẤT BIẾN ────────────────────────────────────────────────────────────────────────────────
/// 🔴 <b>Tổng tiền các nồi = tổng tiền mọi người đã đặt.</b> Không hơn, không kém, kể cả tiền của
/// người đã úp và kể cả phần tố thừa không ai theo. Đây là bất biến mà cả tầng tiền dựa vào.
///
/// ── PHẦN TỐ THỪA TỰ VỀ, KHÔNG CẦN XỬ RIÊNG ──────────────────────────────────────────────────
/// Nếu A tố 1000 mà mọi người úp hết, phần vượt của A nằm trong một nồi mà CHỈ A được tranh, nên
/// A lấy lại đúng nó. Không cần nhánh "hoàn tiền tố thừa" — thuật toán tự lo, và một nhánh riêng
/// chỉ thêm chỗ để sai.
/// </summary>
public static class LiengPot
{
    /// <summary>
    /// Chia tiền đã đặt thành các nồi, từ nồi chính ra nồi phụ.
    ///
    /// Mốc chia là các mức <see cref="LiengPlayerRound.DaDat"/> khác nhau của những người
    /// CHƯA ÚP. Tại mỗi mốc, mọi người (kể cả người đã úp) góp phần tiền của họ nằm trong lớp đó.
    /// </summary>
    public static IReadOnlyList<LiengNoi> DungNoi(IEnumerable<LiengPlayerRound> nguoi)
    {
        var ds = nguoi as IReadOnlyList<LiengPlayerRound> ?? [.. nguoi];

        // Mốc lấy từ người CHƯA ÚP: chỉ họ mới định ra được ranh giới một nồi, vì nồi phải có
        // người tranh. Mốc từ người đã úp sẽ đẻ ra nồi không ai được ăn ⇒ tiền bốc hơi.
        var moc = ds.Where(p => !p.DaUp && p.DaDat > 0)
                    .Select(p => p.DaDat)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToArray();

        if (moc.Length == 0)
        {
            var tongDat = ds.Sum(p => p.DaDat);
            if (tongDat == 0) return [];

            // 🔴 NÉM, KHÔNG TRẢ RỖNG. Có tiền trong ván mà không dựng nổi một cái nồi nghĩa là
            // trạng thái sai ở đâu đó (mọi người còn trong ván đều đặt 0, hoặc không còn ai).
            // Trả rỗng ở đây là để tiền BIẾN MẤT lặng lẽ — bản đầu làm đúng như vậy.
            //
            // Ném thì ván không chốt được, tức chip Ở NGUYÊN trong bảng ChipTrenBan dưới SQL,
            // tức tiền VẪN AN TOÀN và lần khởi động sau DonChipKet trả về ví. Hỏng ồn ào và
            // giữ được tiền thì hơn hỏng im lặng và mất tiền.
            throw new InvalidOperationException(
                $"Dựng nồi hỏng: có {tongDat} tiền trong ván nhưng không người nào còn trong ván "
                + "có phần đặt > 0. Kiểm lại ai được vào ván.");
        }

        var noi = new List<LiengNoi>(moc.Length);
        var duoi = 0L;

        foreach (var m in moc)
        {
            var tong = 0L;
            foreach (var p in ds)
            {
                // Phần tiền của p nằm trong lớp (duoi, m]. Người đặt ít hơn `duoi` góp 0.
                var phan = Math.Min(p.DaDat, m) - duoi;
                if (phan > 0) tong += phan;
            }

            if (tong > 0)
            {
                // Chỉ người CHƯA ÚP và đặt đủ tới mốc mới được tranh lớp này.
                var duTranh = ds.Where(p => !p.DaUp && p.DaDat >= m)
                                .Select(p => p.SeatIndex)
                                .OrderBy(x => x)
                                .ToArray();
                noi.Add(new LiengNoi(tong, duTranh));
            }

            duoi = m;
        }

        // 🔴 Phần của người ĐÃ ÚP đặt VƯỢT mốc cao nhất chưa được gom ở trên — vòng lặp dừng ở
        // mốc cao nhất của người còn trong ván. Chuyện này xảy ra thật: A tố 1000, B theo 1000
        // rồi… không, B theo là B còn trong ván. Ca thật là: A đặt 1000 rồi ÚP (client có nhánh
        // tự gửi lệnh, và người chơi cũng có quyền tố rồi úp ở vòng sau), trong khi người còn
        // lại chỉ đặt tới 500. Khi đó 500 của A là tiền chết.
        //
        // Nó PHẢI vào một nồi nào đó, nếu không bất biến bảo toàn gãy và tiền biến mất khỏi hệ.
        // Cho vào nồi CHÍNH (nồi đầu tiên) — đó là nồi mà mọi người còn trong ván đều tranh, nên
        // không ai bị thiệt và không ai được ăn phần không thuộc về mình một cách bất thường.
        var mocCaoNhat = moc[^1];
        var tienChet = ds.Where(p => p.DaUp && p.DaDat > mocCaoNhat)
                         .Sum(p => p.DaDat - mocCaoNhat);
        if (tienChet > 0 && noi.Count > 0)
            noi[0] = noi[0] with { SoTien = noi[0].SoTien + tienChet };

        return noi;
    }

    /// <summary>
    /// Soát bất biến: tổng các nồi phải bằng đúng tổng đã đặt.
    /// Trả về <c>true</c> khi khớp. Người gọi PHẢI kiểm — nồi lệch là tiền sinh ra hoặc mất đi.
    /// </summary>
    public static bool BaoToan(IEnumerable<LiengPlayerRound> nguoi, IReadOnlyList<LiengNoi> noi) =>
        nguoi.Sum(p => p.DaDat) == noi.Sum(n => n.SoTien);
}

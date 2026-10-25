namespace CardGame.Server.Games.BaCay.Rules;

/// <summary>Một người trong ván, đủ thông tin để chia tiền. Dữ liệu thuần.</summary>
/// <param name="SeatIndex">Ghế ngồi.</param>
/// <param name="AccountId">Âm = bot, dương = người thật. Quy ước dấu của tầng tiền.</param>
/// <param name="Hand">Bài đã chấm điểm.</param>
public readonly record struct NguoiTrongVan(int SeatIndex, long AccountId, BaCayHand Hand);

/// <summary>Tiền RÒNG một người được/mất trong cả ván. Tiền sàn chưa từng bị trừ riêng.</summary>
public readonly record struct PhanChia(int SeatIndex, long AccountId, long Delta);

/// <summary>Kết quả chia tiền của cả ván.</summary>
/// <param name="GheThang">Ghế thắng.</param>
/// <param name="Pot">Tổng nồi, chỉ để HIỂN THỊ — không phải số tiền đã chuyển.</param>
/// <param name="Phe">Phế nhà cái thu, cắt trên phần LÃI của người thắng.</param>
/// <param name="ThuongJQK">Người thắng có đúng bộ J♥Q♥K♥ nên ăn gấp 3.</param>
public readonly record struct KetQuaChiaTien(
    int GheThang,
    long Pot,
    long Phe,
    bool ThuongJQK,
    IReadOnlyList<PhanChia> Khoan);

/// <summary>
/// Luật chia tiền <b>Cào Rùa</b>. Hàm thuần — không I/O, không trạng thái, không phụ thuộc bàn.
/// Nhờ vậy kiểm chứng được bằng duyệt cạn, và tái dùng cho cả bot lẫn mô phỏng.
///
/// Khác hẳn biến thể cũ: không có chuông đối đầu từng con, mà là <b>một nồi chung</b> —
/// mọi người góp tiền sàn bằng nhau, người cao điểm nhất ôm trọn nồi.
/// </summary>
public static class BaCaySettlement
{
    /// <summary>
    /// Tỉ lệ phế mặc định 4%, khớp <c>SP_GameRoomsAll_Finish</c> của hệ cũ
    /// (trả người thắng <c>lãi × 0,96</c>).
    /// </summary>
    public const double DefaultRakeRate = 0.04;

    /// <summary>
    /// Hệ số khi người thắng có đúng bộ J♥ Q♥ K♥ — luật Go88 "nhận thưởng ngay ×3 mức cược".
    ///
    /// 🔴 Tiền thưởng lấy từ NHỮNG NGƯỜI THUA, tuyệt đối không phải từ nhà cái. Nhà cái trả
    /// là sinh tiền thật từ hư không, và với hai sổ cái tách rời (ví thật vs ví ảo của bot)
    /// thì đó là lỗ rò không có gì bù. Đổi lại, ván phải có điều kiện vào cửa
    /// <see cref="MucBaoDam"/> để người thua chắc chắn trả nổi.
    /// </summary>
    public const int HeSoThuongJQK = 3;

    /// <summary>
    /// Số tiền mỗi người phải có để được vào ván: <b>3 lần tiền sàn</b>.
    ///
    /// Vì sao không phải 1 lần: trường hợp xấu nhất là có người ăn J♥Q♥K♥, lúc đó người thua
    /// phải trả <see cref="HeSoThuongJQK"/> lần tiền sàn. Cho vào ván khi chưa đủ khả năng
    /// trả là tự tạo ra một khoản nợ không đòi được — đúng cái bẫy khiến hệ cũ để lại
    /// 2.215 phiên khoá tiền thất bại.
    /// </summary>
    public static long MucBaoDam(long tienSan) => tienSan * HeSoThuongJQK;

    /// <summary>
    /// Tìm những người đang cao nhất. Trả về NHIỀU ghế nếu hoà — lúc đó phải rút thêm lá
    /// (<see cref="BaCayHand.DiemLaRutThem"/>), KHÔNG được chia đôi nồi.
    /// </summary>
    public static List<int> TimCaoNhat(IReadOnlyList<NguoiTrongVan> nguoi)
    {
        ArgumentOutOfRangeException.ThrowIfZero(nguoi.Count);

        var dinh = new List<int> { nguoi[0].SeatIndex };
        var bestIdx = 0;

        for (var i = 1; i < nguoi.Count; i++)
        {
            var cmp = BaCayHand.Compare(nguoi[i].Hand, nguoi[bestIdx].Hand);
            if (cmp > 0)
            {
                bestIdx = i;
                dinh.Clear();
                dinh.Add(nguoi[i].SeatIndex);
            }
            else if (cmp == 0)
            {
                dinh.Add(nguoi[i].SeatIndex);
            }
        }

        return dinh;
    }

    /// <summary>
    /// Chia tiền khi đã biết ai thắng. Trả về con số RÒNG của cả ván cho từng người —
    /// tiền sàn KHÔNG bị trừ riêng ở đầu ván (xem <c>SettlementRequest</c>).
    ///
    /// • Mỗi người thua mất <c>hệ số × tiền sàn</c>.
    /// • Người thắng ăn đúng tổng đó, trừ phế.
    ///
    /// Bất biến: <c>tổng mọi delta + phế = 0</c> — không một đồng nào sinh ra hay biến mất.
    /// </summary>
    public static KetQuaChiaTien ChiaTien(
        IReadOnlyList<NguoiTrongVan> nguoi,
        int gheThang,
        long tienSan,
        double rakeRate = DefaultRakeRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tienSan);
        ArgumentOutOfRangeException.ThrowIfNegative(rakeRate);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rakeRate, 1.0);

        var thang = nguoi.FirstOrDefault(p => p.SeatIndex == gheThang);
        if (thang.Hand is null)
        {
            throw new ArgumentException($"Ghế thắng {gheThang} không có trong ván", nameof(gheThang));
        }

        var thuong = thang.Hand.LaJQKCo;
        var heSo = thuong ? HeSoThuongJQK : 1;
        var soNguoiThua = nguoi.Count - 1;

        var khoan = new List<PhanChia>(nguoi.Count);

        // 🔴 Đây là con số RÒNG của cả ván, không phải "trả thêm sau khi đã nộp tiền sàn".
        // Tiền sàn chưa từng bị trừ (xem SettlementRequest), nên người thua mất đúng
        // một lần: hệ số × tiền sàn. Nhầm chỗ này là trừ tiền hai lần.
        var mat = tienSan * heSo;
        foreach (var p in nguoi)
        {
            if (p.SeatIndex == gheThang) continue;
            khoan.Add(new PhanChia(p.SeatIndex, p.AccountId, -mat));
        }

        // Người thắng ăn đúng tổng mà những người thua mất, trừ phế.
        // Họ KHÔNG "nhận lại tiền sàn" vì chưa bao giờ nộp.
        var lai = mat * soNguoiThua;
        var phe = (long)Math.Floor(lai * rakeRate);

        khoan.Add(new PhanChia(gheThang, thang.AccountId, lai - phe));

        return new KetQuaChiaTien(gheThang, tienSan * nguoi.Count, phe, thuong, khoan);
    }

}

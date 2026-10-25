using CardGame.Server.Games.Cards;
using CardGame.Server.Games.MauBinh.Rules;

namespace CardGame.Server.Games.MauBinh.State;

/// <summary>Một người trong ván Mậu Binh.</summary>
public sealed class MauBinhNguoiVan
{
    public required int Ghe { get; init; }
    public required long AccountId { get; init; }

    /// <summary>13 lá đã chia, theo thứ tự chia. Không đổi suốt ván.</summary>
    public required IReadOnlyList<Card> BaiChia { get; init; }

    /// <summary>
    /// Bài đã XẾP XONG (cmd 603). <c>null</c> = chưa chốt.
    ///
    /// 🔴 Tách khỏi <see cref="AnhChup"/>: ảnh chụp chỉ để dựng lại màn hình khi vào lại giữa
    /// ván, còn đây mới là thứ đem đi so bài. Gộp hai thứ là người chơi kéo bài lung tung lúc
    /// đang nghĩ cũng bị tính là đã chốt.
    /// </summary>
    public BaiXep? DaXep { get; set; }

    /// <summary>
    /// Ảnh chụp thứ tự bài hiện tại (cmd 606, nhịp 5 giây). Chỉ dùng để dựng lại ô <c>cs</c>
    /// trong gói 202 khi người chơi vào lại giữa ván.
    /// </summary>
    public IReadOnlyList<Card>? AnhChup { get; set; }

    /// <summary>Mã mậu binh 13 lá (ô <c>r</c> của gói 603 và ô <c>rr</c> của gói 602). -1 = không có.</summary>
    public int MaMauBinh { get; set; } = -1;

    public bool DaChot => DaXep is not null;
}

/// <summary>
/// Trạng thái một ván Mậu Binh. Tạo mới mỗi ván, vứt đi khi xong.
///
/// Mậu Binh KHÔNG có vòng cược: chia bài → mọi người xếp 13 lá thành 3 chi → so bài → chốt.
/// Nên trạng thái ván mỏng hơn Liêng nhiều: không mức cược, không lượt, không nồi.
/// </summary>
public sealed class MauBinhRoundState
{
    public required long RoundId { get; init; }

    /// <summary>Theo GHẾ. Thứ tự ghế quyết định thứ tự trong ô <c>gr</c> — xem hợp đồng §4.</summary>
    public Dictionary<int, MauBinhNguoiVan> Players { get; } = [];

    /// <summary>Hạn xếp bài. Hết hạn thì người chưa chốt bị TỰ XẾP, không bị coi là lủng.</summary>
    public DateTime HanXepBai { get; set; }

    public bool DaChot { get; set; }

    public IEnumerable<MauBinhNguoiVan> ChuaChot => Players.Values.Where(p => !p.DaChot);

    public bool MoiNguoiDaChot => Players.Values.All(p => p.DaChot);

    public MauBinhNguoiVan? Nguoi(int ghe) => Players.GetValueOrDefault(ghe);
}

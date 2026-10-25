using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.BaCay.State;

/// <summary>
/// Trạng thái của MỘT người trong MỘT ván. Dữ liệu thuần — không hành vi, không I/O.
/// Tách khỏi <see cref="Table.Seat"/> vì ghế sống xuyên nhiều ván, còn cái này chết theo ván.
/// </summary>
public sealed class BaCayPlayerRound
{
    public required int SeatIndex { get; init; }
    public required long AccountId { get; init; }

    /// <summary>
    /// Đã trừ được tiền sàn chưa. Chỉ người <c>true</c> mới thật sự ở trong ván.
    ///
    /// Tách hẳn khỏi "có ngồi ghế không": ví từ chối thì người đó ngồi xem ván này,
    /// và tuyệt đối không được chia bài cho họ.
    /// </summary>
    public bool DaTraTienSan { get; set; }

    /// <summary>Bài trên tay. <c>null</c> cho tới khi chia xong.</summary>
    public BaCayHand? Hand { get; set; }

    /// <summary>Số lá đã tự lật, 0..3. Chỉ để vẽ — không đổi kết quả.</summary>
    public int SoLaDaLat { get; set; }

    /// <summary>Lá rút thêm ở vòng phân định hoà gần nhất. <c>null</c> = chưa rút vòng nào.</summary>
    public Card? LaRutThem { get; set; }
}

/// <summary>
/// Trạng thái ván hiện tại của một bàn. Tạo mới mỗi ván, vứt đi khi ván xong —
/// nên không có chỗ nào để rác ván cũ sống sót sang ván sau.
/// </summary>
public sealed class BaCayRoundState
{
    /// <summary>ID ván, dùng làm khoá ghi sổ tiền (<c>@_GameSessionID</c>).</summary>
    public required long RoundId { get; init; }

    /// <summary>Tiền sàn mỗi người góp. Chốt lúc mở ván để đổi mức cược giữa chừng không ảnh hưởng.</summary>
    public required long TienSan { get; init; }

    public Dictionary<int, BaCayPlayerRound> Players { get; } = [];

    /// <summary>Những người thật sự ở trong ván — đã trả tiền sàn và đã được chia bài.</summary>
    public IEnumerable<BaCayPlayerRound> DangChoi =>
        Players.Values.Where(p => p.DaTraTienSan);

    /// <summary>Ghế thắng sau khi đã phân định xong. <c>null</c> = chưa ngã ngũ.</summary>
    public int? GheThang { get; set; }

    /// <summary>
    /// Các ghế đang hoà ở đỉnh và phải rút thêm lá. Rỗng = không cần pha Extratime.
    /// </summary>
    public List<int> DangHoa { get; } = [];

    /// <summary>Đã rút thêm bao nhiêu vòng. Có trần để không quay vô hạn khi bộ bài cạn.</summary>
    public int VongRutThem { get; set; }

    /// <summary>
    /// Trần số vòng rút thêm. Hết trần mà vẫn hoà thì <b>hoàn tiền sàn cho cả bàn</b> —
    /// thà không ai ăn còn hơn tự chọn bừa một người thắng.
    ///
    /// 7 ghế rút tối đa 5 vòng là 35 lá, cộng 21 lá đã chia là 56 &gt; 52 nên phải chặn.
    /// </summary>
    public const int VongRutThemToiDa = 5;
}

/// <summary>
/// Cấu hình một bàn Cào Rùa. Bất biến sau khi mở bàn.
///
/// Lịch pha để ở đây chứ không hardcode trong máy pha, để chỉnh nhịp game mà không phải
/// đụng vào logic.
/// </summary>
public sealed class BaCayTableOptions
{
    public TimeSpan Confirm { get; init; } = TimeSpan.FromSeconds(4);
    public TimeSpan Dealing { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Cửa nắn bài. Go88 để khoảng 5–7 giây; hết giờ server lật hộ.</summary>
    public TimeSpan Flipping { get; init; } = TimeSpan.FromSeconds(7);

    public TimeSpan Showdown { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>Mỗi vòng rút thêm lá khi hoà.</summary>
    public TimeSpan Extratime { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan Settling { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Người thật vừa ngồi vào bàn đang ngủ đông thì chờ bấy nhiêu rồi mở ván.
    /// PROTOCOL.md §12 yêu cầu ≤ 2 giây — để 1 giây cho chắc.
    /// </summary>
    public TimeSpan WakeDelay { get; init; } = TimeSpan.FromSeconds(1);

    public double RakeRate { get; init; } = BaCaySettlement.DefaultRakeRate;

    public TimeSpan DurationOf(BaCayPhase phase) => phase switch
    {
        BaCayPhase.Confirm => Confirm,
        BaCayPhase.Dealing => Dealing,
        BaCayPhase.Flipping => Flipping,
        BaCayPhase.Showdown => Showdown,
        BaCayPhase.Extratime => Extratime,
        BaCayPhase.Settling => Settling,
        _ => WakeDelay,
    };
}

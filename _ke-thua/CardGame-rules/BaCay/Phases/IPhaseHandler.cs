using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.SoCai;
using CardGame.Server.Table;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Một pha của ván Cào Rùa.
///
/// Mỗi pha là MỘT lớp riêng, không gộp vào một <c>switch</c> khổng lồ như engine cũ
/// (<c>ProcessGameLoop</c> ôm cả 7 pha trong một hàm, mỗi lần sửa một pha là đụng vào
/// chỗ chung của sáu pha kia). Tách ra thì mỗi pha đọc được độc lập, test được độc lập,
/// và thêm pha mới không chạm pha cũ.
/// </summary>
public interface IPhaseHandler
{
    BaCayPhase Phase { get; }

    /// <summary>Vào pha: phát bản tin, khởi tạo trạng thái. Đồng hồ do bàn đặt, pha không tự đặt.</summary>
    void OnEnter(PhaseContext ctx);

    /// <summary>
    /// Hết giờ pha. Trả về pha KẾ TIẾP.
    /// Trả <c>null</c> nghĩa là ván kết thúc, bàn tự quyết định mở ván mới hay ngủ đông.
    /// </summary>
    BaCayPhase? OnExit(PhaseContext ctx);
}

/// <summary>
/// Mọi thứ một pha được phép chạm tới. Cố ý hẹp: pha KHÔNG thấy socket, KHÔNG thấy SQL,
/// KHÔNG thấy các bàn khác — nên không thể vô tình làm hỏng thứ ngoài phạm vi của nó.
/// </summary>
public sealed class PhaseContext(
    GameTable table,
    BaCayRoundState round,
    BaCayTableOptions options,
    Action<Envelope> broadcast,
    Action<Seat, Envelope> sendTo,
    Action<SettlementRequest> settle)
{
    public GameTable Table { get; } = table;
    public BaCayRoundState Round { get; } = round;
    public BaCayTableOptions Options { get; } = options;

    /// <summary>Phát cho mọi người thật đang ngồi. Bot không có socket nên tự bị bỏ qua.</summary>
    public void Broadcast(Envelope env) => broadcast(env);

    /// <summary>Gửi riêng một ghế — dùng khi nội dung khác nhau theo người (vd bài trên tay).</summary>
    public void SendTo(Seat seat, Envelope env) => sendTo(seat, env);

    /// <summary>
    /// Giao kết quả đã TÍNH XONG cho bàn đi ghi sổ tiền.
    ///
    /// Cố ý không cho pha tự gọi ví: pha chạy ĐỒNG BỘ trên nhịp ticker, còn ví là I/O
    /// bất đồng bộ. Để pha <c>await</c> là chặn nhịp của mọi bàn khác. Pha tính (thuần),
    /// bàn ghi sổ (bất đồng bộ) — mỗi bên một việc.
    /// </summary>
    public void Settle(SettlementRequest request) => settle(request);

    public Seat SeatAt(int index) => Table.Seats[index];
}

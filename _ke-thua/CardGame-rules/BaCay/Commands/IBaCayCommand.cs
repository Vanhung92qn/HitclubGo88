using CardGame.Contracts;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Commands;

/// <summary>
/// Một lệnh Ba Cây do người chơi gửi lên.
///
/// Mỗi lệnh MỘT lớp, không gộp vào <c>switch</c> khổng lồ. Engine cũ nhét cả bảy hành động
/// vào <c>BaCayHub</c> với mỗi hàm ~60 dòng lặp lại y hệt phần kiểm tra đầu vào — thêm một
/// lệnh là chép lại lần nữa. Tách ra thì phần kiểm tra chung nằm ở khung, lệnh chỉ còn luật
/// của chính nó.
/// </summary>
public interface IBaCayCommand
{
    /// <summary>Mã lệnh — xem <see cref="Contracts.Games.BaCayCmd"/>.</summary>
    int Cmd { get; }

    /// <summary>
    /// Lệnh này có đụng tiền không. Khung dùng để BẮT BUỘC client gửi kèm khoá chống
    /// trùng <c>x</c>; thiếu là từ chối thẳng (PROTOCOL.md §7).
    /// </summary>
    bool IsMoney { get; }

    /// <summary>
    /// Thực thi. Khung đã bảo đảm: đã đăng nhập, đang ngồi trong bàn, và nếu là lệnh tiền
    /// thì đây là lần chạy ĐẦU TIÊN của khoá <c>x</c> đó.
    /// </summary>
    Task<Envelope> ExecuteAsync(BaCayCommandContext ctx, CancellationToken ct);
}

/// <summary>Mọi thứ một lệnh được phép chạm tới.</summary>
public sealed class BaCayCommandContext(
    BaCayTable table,
    Table.Seat seat,
    Envelope request)
{
    public BaCayTable Table { get; } = table;

    /// <summary>Ghế của người gửi lệnh. Khung đã xác thực, lệnh không phải kiểm lại.</summary>
    public Table.Seat Seat { get; } = seat;

    public Envelope Request { get; } = request;

    /// <summary>Đọc một trường số nguyên trong payload. Thiếu thì trả <paramref name="macDinh"/>.</summary>
    public long Long(string ten, long macDinh = 0) =>
        Request.D is { } d && d.TryGetProperty(ten, out var v) && v.TryGetInt64(out var n) ? n : macDinh;

    /// <summary>Đọc một trường luận lý trong payload.</summary>
    public bool Bool(string ten, bool macDinh = false) =>
        Request.D is { } d && d.TryGetProperty(ten, out var v)
            ? v.ValueKind is System.Text.Json.JsonValueKind.True
            : macDinh;

    public Envelope Ok() =>
        Envelope.Ok(Request.I, (int)MsgRes.Extension, GameId.BaCay, Request.C);

    public Envelope Fail(Err e) =>
        Envelope.Fail(Request.I, (int)MsgRes.Extension, e, GameId.BaCay, Request.C);
}

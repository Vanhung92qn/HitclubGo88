using CardGame.Contracts.Games;
using CardGame.Server.Bots;

namespace CardGame.Server.Games.BaCay;

/// <summary>
/// Bộ não bot Cào Rùa.
///
/// 🔴 Nó ngắn tới mức trông như làm thiếu — nhưng đó là sự thật của luật này: trong một ván
/// Cào Rùa, người chơi <b>không có quyết định nào ảnh hưởng tới kết quả</b>. Tiền sàn cố định,
/// không có vòng đặt cược, không có chuông để mua bán, bài đã cố định từ lúc chia. Thứ duy
/// nhất còn lại là lật bài — và lật hay không cũng không đổi gì.
///
/// Biến thể cũ có chuông thì bộ não này phải cân mức cược, cân rủi ro ôm chuông, cân hạn mức
/// đánh biên. Bỏ chúng đi là bỏ luôn toàn bộ chỗ bot có thể chơi ngu hoặc chơi gian.
///
/// 🔒 Nguyên tắc không thương lượng vẫn giữ: bot chơi bằng ĐÚNG thông tin người thật có.
/// <see cref="BotView"/> không chứa bài của ai, kể cả bài của chính bot.
/// </summary>
public sealed class BaCayBotBrain(BotPolicy policy) : IBotBrain
{
    private readonly BotPolicy _policy = policy;

    public int GameId => Contracts.GameId.BaCay;

    public BotAction? Decide(in BotView v) => (BaCayPhase)v.Phase switch
    {
        // Lật hết một lần cho gọn. Cái làm bot trông giống người không phải là lật từng lá,
        // mà là KHOẢNG NGHĨ trước khi bấm.
        BaCayPhase.Flipping => new BotAction(BaCayCmd.Flip, new { all = true }, Nghi()),
        _ => null,
    };

    /// <summary>
    /// Thời gian "nghĩ". Bắt buộc khác 0 và phải tản ra: bấm tức thì, hoặc bấm đều tăm tắp,
    /// đều là dấu hiệu lộ bot rõ nhất mà người chơi nhận ra được.
    /// </summary>
    private TimeSpan Nghi()
    {
        var min = _policy.ThinkMin.TotalMilliseconds;
        var max = _policy.ThinkMax.TotalMilliseconds;

        // Bình phương nghiêng phân phối về phía nhanh: phần lớn quyết định là dễ,
        // thỉnh thoảng mới có người "đắn đo" lâu.
        var r = Random.Shared.NextDouble();
        return TimeSpan.FromMilliseconds(min + (max - min) * r * r);
    }
}

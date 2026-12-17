namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// The family's chat words for what a Roulette guest says: how it did once the result is paid, an idle word, each with its slang. They
/// name no gate and no number, and an idle word says nothing about the board. A version's chat takes those that fit its page (Roulette
/// C5's, <see cref="Live.RouletteLiveChatComposer"/>).
/// </summary>
internal static class RouletteChatWords
{
    public static readonly IReadOnlyList<string> WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "vào số rồi", "thơm", "đẹp", "quay là ăn",
    ];

    public static readonly IReadOnlyList<string> WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi"];

    public static readonly IReadOnlyList<string> LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật",
        "đen vãi", "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi",
        "về đáy", "hết cứu", "xa bờ quá", "lỗ rồi", "bi lệch rồi",
    ];

    public static readonly IReadOnlyList<string> LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "toang thật sự", "cay vãi"];

    public static readonly IReadOnlyList<string> IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "cầu khó đoán ghê", "theo ai giờ ae", "bi lăn hồi hộp thật", "quay nhanh nào", "hóng bi",
        "lăn từ từ thôi", "hóng ván này", "ngồi mãi luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "nay đỏ không ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "quay đi",
    ];

    public static readonly IReadOnlyList<string> IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];
}

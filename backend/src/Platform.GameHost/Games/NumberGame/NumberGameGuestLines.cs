using System.Globalization;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>What a guest of Number Game is talking about.</summary>
internal enum NumberGameGuestTopic
{
    /// <summary>What it is about to play, while a window is open.</summary>
    Call,

    /// <summary>The ball that just came out.</summary>
    Ball,

    /// <summary>It had that ball.</summary>
    Won,

    /// <summary>It did not.</summary>
    Lost,

    /// <summary>Nothing in particular.</summary>
    Idle,
}

/// <summary>
/// What a line is said with; nothing of it for an idle word. <see cref="Table"/>: the table it speaks of, as players type it, "mini 2".
/// <see cref="Gate"/>: the gate its guest is on — "tài", "lẻ", or a ball of the board, "23". <see cref="Ball"/>: the ball that came out,
/// with <see cref="Over"/> (the upper half of its board) and <see cref="Odd"/>.
/// </summary>
internal sealed record NumberGameGuestTold(string Table = "", string Gate = "", int Ball = 0, bool Over = false, bool Odd = false);

/// <summary>
/// The words of Number Game 609's guests (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6.1; the owner, 2026-12-26: bots type as people do), as
/// Keno's are: each line is put together from pieces (<see cref="ChatForms"/>), then typed in its guest's own hand (<see cref="ChatHand"/>).
/// Nothing it claims is false: a ball read out is the one that came, a lost line names what came instead. The one room is of six tables, so
/// most balls are read out with the table's name: a page shows one table, and a ball of another would read as wrong.
/// </summary>
internal static class NumberGameGuestLines
{
    /// <summary>The page's own box holds 40 characters.</summary>
    public const int MostLength = 40;

    private static readonly string[] Call =
    [
        "(vào|theo|ôm|quất|đánh|chơi|làm) {g} (|phát|nhẹ|xem sao|thôi|ván này)", "{g} (đi ae|nào|nhé|thôi|xem sao|phát)", "(ván này|tin|chốt) {g} (|nhé|ae)",
        "ai (theo|chung) {g} (ko|với)", "(cho xin|xin) {g} (|đi|nào|phát)", "(liều|máu) (|ván này ){g}", "cho em (|xin ){g} (|đi|nào)", "(bám|thử) {g} (tiếp|phát|xem sao)",
        "{g} nữa là (về bờ|đủ vốn|nghỉ)", "{t} (đánh|theo|vào) {g} (|nhé|đi ae)", "{g} (bên|ở) {t} (|nhé|đi|nào)",
    ];

    // A gate that is one ball of the board, which pays seventy times and more.
    private static readonly string[] CallBall =
    [
        "(vào|ôm|đánh|thử|quất) (|banh |con ){g} (|phát|xem sao|nhé|nhẹ)", "(chờ|hóng) (|con ){g} (|từ nãy|mãi)", "(linh cảm|mơ thấy|tin) (|con ){g}", "{g} (đi|nào|phát|nổ đi)",
        "(nuôi|bám) (|con ){g} (|tiếp|mấy ván rồi)", "ai (theo|chung) (|con ){g} (ko|với)", "cho xin (|con ){g} (|đi|nào)", "{t} (đánh|thử|ôm) (|con ){g} (|xem sao|nhé)",
    ];

    private static readonly string[] Ball =
    [
        "{t} (ra|về) {n} (|rồi|kìa|nhé)", "{n} (bên|ở) {t} (|kìa|rồi|nhé)", "{t} {n} {b} {e} (|rồi|kìa)", "{t} (lại |){b} {e} (|rồi|kìa)", "(bàn |){t} (|lại )(ra|về) {b} (|rồi|kìa)",
        "(ai|có ai) (ăn|trúng|ôm) {n} (ko|chưa)", "{t} {n} (đẹp|xấu) (|đấy|thế|ghê)", "(ra|về) {n} (|rồi|kìa)", "(uầy|trời) {n}",
    ];

    private static readonly string[] Won =
    [
        "(ăn|húp|trúng) {g} (|rồi|nhẹ|ae ơi|ngon)", "{g} (chuẩn|ngon|thơm|đẹp) (|quá|luôn)", "(ngon|thơm|húp|chuẩn|về bờ|có cháo) (|rồi|ae|quá)", "(may|hên) (|mà )theo {g}",
        "biết ngay {g} mà", "{g} (cứu|gỡ lại|gỡ hoà)", "(cuối cùng cũng|mãi mới) (ăn|trúng)", "{t} (ăn|húp) {g} (|rồi|nhẹ|ngon)",
    ];

    private static readonly string[] WonBall = ["(ăn|nổ|trúng) (|con |banh ){g} (|thật|này|ae ơi)", "{g} (nổ|về) (thật|rồi|kìa)", "(trời|ôi|uầy) (ăn|trúng) {g}", "{g} (ăn đậm|sướng|đỉnh)"];

    private static readonly string[] Lost =
    [
        "(tạch|trượt|xịt|toang) (|{g}) (|rồi|tiếp)", "{g} (xịt|tạch|gãy|trượt) (|rồi|cay)", "(cay|đen|chán|nản) (|thế|quá|ghê)", "(ván|banh) sau (gỡ|gấp|tính|nghỉ)",
        "ra {n} (cay|chán|đen) (|thế|quá)", "(đánh|theo) {g} (|thì|mà) ra {n}", "(thôi|nghỉ) (tay|tí|đã) (|vậy)", "{n} (à|hả|mới chịu)", "(suýt|hụt) (|rồi|cay thế)", "{t} (đen|chán|khó) (|thế|quá|ghê)",
    ];

    private static readonly string[] Idle =
    [
        "(alo|hello|hi|chào) (|ae|cả nhà|mn)", "(ae|mn) (vào|theo|đánh) gì (|thế|vậy|đấy|ván này)", "(soi|bắt) cầu (khó|mệt|hoa mắt) (|thật|quá|ghê)",
        "(nay|hôm nay) (đỏ|đen|xu|hên|vui) (|thế|phết|ghê|quá)", "(chờ|hóng) (banh|ván mới|banh thứ 3)", "(đánh|chơi) (nhẹ|vui|đều tay|từ từ) (thôi|là chính)",
        "(ai|có ai) (về bờ|đang lãi) (chưa|ko)", "banh (chạy|quay) (nhanh|lâu) (thế|ghê|quá)", "nghỉ (tí|tay tí|1 ván|uống nước đã)", "(đông|vui) (thế|ghê|phết|nhỉ)",
        "hồi hộp (thế|quá|ghê)", "mạng lag (thế|quá|ghê)", "(mới|vừa) vào (|ae ơi|có gì hot ko|chơi sao)", "bàn (mini|turbo|supper) (dễ ăn|hay|vui|nhanh) hơn (|ko ae|nhỉ)",
        "(haha|kkk|hihi|=.=|hic|uầy|chà)", "(bác|ông) nào (đang đỏ|soi chuẩn) cho xin (|cửa|số)", "đánh theo (ae|mấy bác) (|vậy|thôi)", "(đều tay|đi nhẹ) (cho chắc|cho lành|thôi)",
        "ai (chơi|ngồi) bàn (mini|turbo|supper) (ko|chưa)", "(lâu|mãi) mới (xong|ra) (|1 )ván", "(vào|đến) muộn (|mất rồi|tí|quá)", "ngồi xem (đã|tí|cái đã)",
    ];

    // A coarser word, from those who use them.
    private static readonly string[] SlangWon = ["ngon vl", "húp (trọn|đậm)", "(ăn|nổ) vl", "đỉnh vl"];
    private static readonly string[] SlangLost = ["đen vl", "cay vl", "(tạch|toang) (mẹ|cmn) rồi", "(chán|nản) vl"];
    private static readonly string[] SlangIdle = ["vl", "vãi", "(chán|vui|lag) vl", "hồi hộp vl", "(lâu|đông|nhanh) vãi"];

    private static readonly string[] GladTails = [" =))", " :))", " hehe", " kkk", " haha", " :D", " ^^"];
    private static readonly string[] SadTails = [" hic", " :((", " =((", " haiz", " TT", ".."];

    /// <summary>A line of guest <paramref name="guestId"/> about <paramref name="topic"/>; null when none came out short enough.</summary>
    public static string? Say(NumberGameGuestTopic topic, NumberGameGuestTold told, long guestId, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var hand = ChatHand.Of(guestId);
        var single = told.Gate.Length > 0 && char.IsAsciiDigit(told.Gate[0]);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var slang = hand.Slang && random.Next(100) < 30;
            var forms = topic switch
            {
                NumberGameGuestTopic.Call => single ? CallBall : Call,
                NumberGameGuestTopic.Ball => Ball,
                NumberGameGuestTopic.Won => slang ? SlangWon : single ? WonBall : Won,
                NumberGameGuestTopic.Lost => slang ? SlangLost : Lost,
                _ => slang ? SlangIdle : Idle,
            };
            var line = hand.Write(Filled(ChatForms.Line(forms, random), told), random);
            if (random.Next(100) < 14)
            {
                line += ChatForms.Pick(topic == NumberGameGuestTopic.Lost ? SadTails : GladTails, random);
            }

            if (line.Length is > 0 and <= MostLength)
            {
                return line;
            }
        }

        return null;
    }

    // Each piece from what the line is said with: one its topic does not give is in none of its forms.
    private static string Filled(string line, NumberGameGuestTold told) => line
        .Replace("{t}", told.Table, StringComparison.Ordinal)
        .Replace("{g}", told.Gate, StringComparison.Ordinal)
        .Replace("{n}", told.Ball.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{b}", told.Over ? "tài" : "xỉu", StringComparison.Ordinal)
        .Replace("{e}", told.Odd ? "lẻ" : "chẵn", StringComparison.Ordinal);
}

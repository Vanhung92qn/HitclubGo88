using System.Globalization;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>What a guest speaks of: only ever something the players have been told.</summary>
internal enum AviatorClassicTalk
{
    /// <summary>A greeting, a wish, a laugh: of no round and nobody's luck.</summary>
    Idle,

    /// <summary>The guest's own bet, just put down: its stake, or the rate it means to leave at.</summary>
    Bet,

    /// <summary>The guest left: its rate and what it brought back.</summary>
    Out,

    /// <summary>The bird is high, and the guest is out of it.</summary>
    High,

    /// <summary>The bird came down with the guest's bet on it.</summary>
    Lost,

    /// <summary>The bird came down just after the guest left it.</summary>
    Saved,

    /// <summary>The round popped the jackpot.</summary>
    Popped,
}

/// <summary>What a line is said with: the guest's stake, a rate (its target, the one it left at, the bird's now, or the crash's) and what it won.</summary>
internal readonly record struct AviatorClassicTold(long Stake = 0, int Rate = 0, long Won = 0);

/// <summary>
/// The words of Aviator Classic's guests (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8; the owner, 2026-12-26: bots type as people do). Each line
/// is put together from pieces — <c>(a|b|)</c> is one of them, or nothing — then typed in its guest's own hand (<see cref="ChatHand"/>),
/// with no tidy full stop. The client has no quick lines of its own for this game (AviatorChatController.ts: a text box alone), so none is
/// said here. It decides nothing and knows no state; any line fits <see cref="MostLength"/> and passes the client's hiding of telephone
/// numbers (T024/CheckContentChatInvalid.ts:113-127).
/// </summary>
internal static class AviatorClassicChatLines
{
    /// <summary>The client's own box holds 40 characters (ChatController.ts:67), less than the server takes.</summary>
    public const int MostLength = 40;

    /// <summary>Under this rate a crash is "at once", and leaving is leaving early.</summary>
    public const int EarlyRate = 130;

    /// <summary>From this rate on a rate is one to be proud of.</summary>
    public const int BigRate = 500;

    private static readonly string[] BetForms =
    [
        "(vào|quất|đặt|làm|theo|lên) {s} (|thôi|nhẹ|xem sao|thử|ván này|nào)", "ván này {s} (|nhé|nha ae|thôi)", "{s} (lên luôn|nào|đi em|xem thế nào)",
        "(chờ|đợi|canh|tới) {r} (là nhảy|rồi rút|thôi|nhảy|là té)", "{r} là (nhảy|rút|té|đủ rồi|nghỉ)", "(chốt|ăn) {r} (thôi|cho chắc|nha ae|nhé|là về)",
        "cố (|tí )tới {r}", "ai (theo|chơi) {r} ko", "ván này {r} (|nhé|đi|chắc được)",
    ];

    private static readonly string[] BetEarlyForms =
    [
        "(đánh|chơi|ăn) non (thôi|cho chắc|ván này|đã)", "(nhảy|rút) sớm (thôi|cho lành|ván này)", "{r} (thôi|cho chắc|là rút)", "ăn (tí|chút) rồi (nhảy|té|rút)",
    ];

    private static readonly string[] BetBoldForms =
    [
        "(nay|ván này) (máu|liều|gan) (tí|phát) (|xem sao)", "ôm tới {r} (xem|đây|luôn)", "{r} mới (rút|nhảy|về)", "(ăn cả|liều) ngã về ko", "(săn|đợi) {r} (đây|nào|ae)",
    ];

    private static readonly string[] OutForms =
    [
        "(ăn|chốt|nhảy|té|rút) {r} (|rồi|nhé|nha)", "{r} (đẹp|ngon|thơm|là ngon rồi|ổn áp|cũng dc)", "về {w} (|ngon|rồi|nhẹ)",
        "(ngon|ngon quá|húp|thơm|lãi rồi|về bờ|có tí cháo|ăn rồi)", "(được|kiếm) {w} (|rồi|ăn sáng|tiền cà phê|cũng vui)", "xong (ván này|phần mình|rồi)", "(chốt|té) (đây|trước nhé|trước)",
    ];

    private static readonly string[] OutEarlyForms =
    [
        "ăn (tí|non|còi) (thôi|cũng dc|cho chắc)", "(nhảy|rút) (sớm|vội) (quá|rồi|thế)", "{r} (thôi|cho lành|cũng dc)", "nhát (quá|tay|gan) (|rút luôn)", "(run|sợ) quá (rút|nhảy) (luôn|rồi)",
    ];

    private static readonly string[] OutBigForms =
    [
        "(ăn|dính|chốt) {r} (ae ơi|rồi|sướng|phê quá|mới kinh)", "{r} (luôn|kìa ae|ngon chưa|ăn đậm)", "về {w} (ae ơi|luôn|ngon chưa)", "(gan|lì) mới ăn dc {r}", "(tối nay|ván này) ăn to rồi",
    ];

    private static readonly string[] SavedForms =
    [
        "(may|hên|may quá|hú hồn) (rút|nhảy|té) kịp", "(suýt|tí nữa) (dính|cháy|tạch|đi theo)", "(vừa|mới) (rút|nhảy) (xong|cái) (nổ|rơi) (|luôn|ngay)", "{r} kịp (|phút chót|sát nút)",
        "rút (đúng lúc|chuẩn|sát nút) (|ghê|thật)", "(may|hên) (vãi|thật|ghê) (|suýt đi)",
    ];

    private static readonly string[] PoppedForms =
    [
        "nổ hũ (rồi|kìa) (|ae ơi|ae)", "hũ nổ (thật|rồi) (|kìa|ae ơi)", "(ai|ae nào) (ăn|trúng) hũ (đấy|thế|vậy)", "(uầy|trời|ôi) nổ hũ", "(cuối cùng|thế là) (hũ |)cũng nổ",
        "(chúc mừng|ghen tị với) (ae|mấy bác) (ăn hũ|trúng hũ)", "hũ (to thế|này béo)",
    ];

    private static readonly string[] HighForms =
    [
        "(lên|bay) (|tới |tận ){r} (rồi|luôn|kìa)", "(nhảy|rút) sớm (quá|tiếc ghê|rồi)", "bay (ghê|mãi|kinh|hoài|khiếp) (|thế|vậy)", "(ai|còn ai) (ôm|ngồi) (|trên )(đó|đấy) (ko|không)",
        "tiếc (quá|thế|đứt ruột)", "biết thế (ôm tiếp|chưa rút|chờ tí)", "{r} (kinh|ghê) (|thật|vậy)", "ván này (bay|lên) cao (thế|ghê|phết)", "sao lúc mình ôm ko bay (thế|vậy)",
    ];

    private static readonly string[] LostForms =
    [
        "(tạch|toang|cháy|bay màu|mất toi|xong phim) (|rồi|{s})", "(chưa kịp|quên|ko kịp) (rút|nhảy|bấm)", "(tham|cố) (quá|tí|tí nữa) (mất|là đi|chết)", "(cay|cay thế|đen|đen quá|chán|nản)",
        "mất {s} (|rồi|đau|oan)", "{c} (đã|) (rơi|nổ|rụng) (|rồi|thật à)", "(định|đang) rút (thì|) (nổ|nó nổ|nó rơi)", "(tí|chút) nữa là (ăn|về bờ|kịp)", "(thôi|nghỉ) ván sau (gỡ|tính|làm lại)",
        "gỡ (thôi|nào|lại|đã)", "lại (đi|mất|thua|cháy) (rồi|tiếp|nữa)",
    ];

    private static readonly string[] LostAtOnceForms =
    [
        "(vừa|mới) (lên|cất cánh|bay) (đã|là) (rơi|nổ|rụng|tịt)", "{c} (cũng nổ|là sao|đùa à|chơi kiểu gì)", "(ôi|má|trời) (nổ|rơi) (sớm|nhanh) (thế|vậy|quá)", "chưa kịp (thở|nhìn|bấm gì|làm gì)",
        "(chớp mắt|quay đi) (cái|phát) (nổ|mất|rơi) (rồi|luôn)", "{c} (luôn|chứ|thật à)",
    ];

    private static readonly string[] IdleForms =
    [
        "(alo|hello|hi|chào) (|ae|cả nhà|mn)", "(nay|hôm nay) (đỏ|đen|xu|hên|vui|khó) (|phết|ghê|thế|quá)", "(ván|cây) (sau|này) (|chắc |kiểu gì cũng )(lên|bay) (cao|xa|lâu)",
        "(đang|ngồi) (hóng|chờ) (ván sau|x100|lên cao)", "(ai|có ai) (đang lãi|về bờ|ăn) (chưa|ko)", "(chơi|đánh) (nhỏ|nhẹ|từ từ) (thôi|cho vui|đã)", "nghỉ (tí|tay tí|1 ván|hút điếu)",
        "mạng lag (quá|thế|ghê)", "(xin|cho xin) (|tí )vía (với|ae|đỏ)", "(bay|lên) (đi|nào) (|em|cưng|máy bay ơi)", "(mọi người|ae) (hay rút|toàn chơi) x mấy", "đông (vui|thế|phết) (|nhỉ|ghê)",
        "(mới|vừa) vào (|có gì hot ko|ae|chơi sao)", "(ngồi|xem) (tí|1 lúc) đã", "hồi hộp (ghê|thế|quá)", "(ai|ae) có (kèo|cách) gì (ko|hay ko)", "ván sau (theo|vào) (|ae nhé|đây|mạnh)",
        "chơi vui (là chính|thôi)", "(đừng|bớt) tham (nhé|ae|là dc)", "(haha|kkk|hihi|=.=|hic|uầy|chà)", "(lên|bay) (x10|x20|x50) (đi|nào|phát xem)",
    ];

    private static readonly string[] JackpotForms =
    [
        "hũ (to|cao|béo) (thế|ghê|rồi|phết)", "hũ (bao giờ|khi nào) nổ (|nhỉ|vậy|thế)", "(hóng|đợi|canh) hũ (|thôi|đây|nào)", "nổ hũ (đi|phát) (|nào|ae nhờ)", "ai (ăn|trúng) hũ (bao giờ |)chưa",
    ];

    private static readonly string[] NightForms = ["(ai|còn ai) (thức|chưa ngủ) (ko|không)", "(khuya|muộn) (rồi|thế) (|mà vẫn đông|còn ngồi)", "(ván cuối|nốt ván) (rồi ngủ|đi ngủ|nào)"];

    // A coarser word, from those who use them.
    private static readonly string[] SlangGood = ["ngon vl", "húp (trọn|đậm)", "{r} ngon vl", "bú (đẹp|đậm) (|ae)", "đỉnh vl"];
    private static readonly string[] SlangBad = ["đen vl", "cay vl", "đm {c}", "nổ cc", "toang mẹ rồi", "(vl|vcl) (nổ|rơi) (sớm|nhanh) thế", "tạch cmnr"];
    private static readonly string[] SlangHigh = ["bay (vl|vãi)", "{r} vcl", "(đm|vl) rút sớm (quá|r)", "kinh vl"];
    private static readonly string[] SlangIdle = ["vl", "vãi", "(chán|vui|lag) vl", "hồi hộp vl", "(lâu|đông) vãi"];

    private static readonly string[] GladTails = [" =))", " :))", " hehe", " kkk", " haha", " :D", " ^^"];
    private static readonly string[] SadTails = [" hic", " :((", " =((", " haiz", " TT", ".."];

    /// <summary>
    /// A line of guest <paramref name="playerId"/>, null when none came out short enough. <paramref name="jackpot"/>: the game's meter
    /// shows, and an idle word may be of it; <paramref name="lateNight"/>: it is late where the players are.
    /// </summary>
    public static string? Say(AviatorClassicTalk talk, AviatorClassicTold told, long playerId, bool jackpot, bool lateNight, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var hand = ChatHand.Of(playerId);
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var form = Pick(FormsOf(talk, told, hand.Slang && random.Next(100) < 35, jackpot, lateNight, random), random);
            var line = hand.Write(Filled(Expanded(form, random), talk, told, random), random);
            if (random.Next(100) < 14)
            {
                line += Pick(talk == AviatorClassicTalk.Lost ? SadTails : GladTails, random);
            }

            if (line.Length is > 0 and <= MostLength)
            {
                return line;
            }
        }

        return null;
    }

    private static string[] FormsOf(AviatorClassicTalk talk, AviatorClassicTold told, bool slang, bool jackpot, bool lateNight, Random random) => talk switch
    {
        AviatorClassicTalk.Bet => told.Rate switch
        {
            < 150 when random.Next(2) == 0 => BetEarlyForms,
            >= 1_000 when random.Next(2) == 0 => BetBoldForms,
            _ => BetForms,
        },
        AviatorClassicTalk.Out => slang ? SlangGood : told.Rate switch
        {
            < EarlyRate when random.Next(2) == 0 => OutEarlyForms,
            >= BigRate when random.Next(3) > 0 => OutBigForms,
            _ => OutForms,
        },
        AviatorClassicTalk.High => slang ? SlangHigh : HighForms,
        AviatorClassicTalk.Saved => SavedForms,
        AviatorClassicTalk.Popped => PoppedForms,
        AviatorClassicTalk.Lost => slang ? SlangBad : told.Rate < EarlyRate && random.Next(3) > 0 ? LostAtOnceForms : LostForms,
        _ => slang ? SlangIdle : lateNight && random.Next(6) == 0 ? NightForms : jackpot && random.Next(7) == 0 ? JackpotForms : IdleForms,
    };

    // (a|b|): one of them, the innermost first.
    private static string Expanded(string form, Random random)
    {
        while (form.IndexOf(')', StringComparison.Ordinal) is >= 0 and var close)
        {
            var open = form.LastIndexOf('(', close);
            var pieces = form[(open + 1)..close].Split('|');
            form = string.Concat(form.AsSpan(0, open), Pick(pieces, random), form.AsSpan(close + 1));
        }

        return form;
    }

    private static string Filled(string line, AviatorClassicTalk talk, AviatorClassicTold told, Random random) => line
        .Replace("{s}", Money(told.Stake, random), StringComparison.Ordinal)
        .Replace("{w}", Money(told.Won, random), StringComparison.Ordinal)
        .Replace("{r}", Rate(told.Rate, random), StringComparison.Ordinal)
        .Replace("{c}", talk == AviatorClassicTalk.Lost ? Rate(told.Rate, random) : string.Empty, StringComparison.Ordinal);

    /// <summary>A rate as it is typed: x2, 1.37, x1.3, x12.</summary>
    internal static string Rate(int rate, Random random)
    {
        var tenths = rate / 10;
        var whole = string.Create(CultureInfo.InvariantCulture, $"x{rate / 100}");
        return rate switch
        {
            >= 1_000 => whole,
            _ when rate % 100 == 0 => random.Next(4) == 0 ? string.Create(CultureInfo.InvariantCulture, $"{rate / 100}x") : whole,
            _ => random.Next(3) switch
            {
                0 => string.Create(CultureInfo.InvariantCulture, $"{rate / 100}.{rate % 100:00}"),
                1 when tenths % 10 != 0 => string.Create(CultureInfo.InvariantCulture, $"x{tenths / 10}.{tenths % 10}"),
                _ => string.Create(CultureInfo.InvariantCulture, $"x{rate / 100}.{rate % 100:00}"),
            },
        };
    }

    /// <summary>An amount as it is typed: 50k, nửa củ, 1tr2, 5 củ.</summary>
    internal static string Money(long amount, Random random)
    {
        if (amount < 1_000_000)
        {
            return amount == 500_000 && random.Next(3) == 0 ? "nửa củ" : string.Create(CultureInfo.InvariantCulture, $"{amount / 1_000}k");
        }

        var millions = amount / 1_000_000;
        var rest = amount % 1_000_000 / 100_000;
        return rest > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{millions}tr{rest}")
            : string.Create(CultureInfo.InvariantCulture, $"{millions}{Pick(["tr", " củ", "m"], random)}");
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

/// <summary>
/// The lines said in the last <see cref="Kept"/>: none is said again within it, however it is typed (<see cref="ChatHand.KeyOf"/>). The chat
/// loop's alone.
/// </summary>
internal sealed class AviatorClassicChatMemory
{
    /// <summary>How long a line is not said again.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, DateTimeOffset> _said = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="line"/> is new: kept from now on when it is.</summary>
    public bool Take(string line, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(line);
        foreach (var gone in _said.Where(said => now - said.Value >= Kept).Select(said => said.Key).ToList())
        {
            _said.Remove(gone);
        }

        return _said.TryAdd(ChatHand.KeyOf(line), now);
    }
}

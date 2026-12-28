using System.Globalization;
using Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>What a guest of Keno speaks of: only ever something the players have been shown.</summary>
internal enum KenoTwentyOfEightyTopic
{
    /// <summary>A greeting, a wish, a laugh: of no round and nobody's luck.</summary>
    Idle,

    /// <summary>The gate it is on, while bets are taken.</summary>
    Call,

    /// <summary>A half that came several rounds running.</summary>
    Run,

    /// <summary>The total just shown.</summary>
    Result,

    /// <summary>Its gate won.</summary>
    Won,

    /// <summary>Its gate did not.</summary>
    Lost,
}

/// <summary>
/// What a line is said with; nothing of it for an idle word. <see cref="Type"/>: the gate it speaks of — the guest's own, or the half that
/// runs. <see cref="Amount"/>: the coins on it. <see cref="Outcome"/>: the settled round's. <see cref="Count"/>: how long the half has run.
/// </summary>
internal sealed record KenoTwentyOfEightyTold(
    TwentyOfEightyBetType? Type = null, long Amount = 0, TwentyOfEightyOutcome? Outcome = null, int Count = 0);

/// <summary>
/// The words of Keno 2415's guests (docs/cong/go88/HOP-DONG-KENO.md §6.1; the owner, 2026-12-26: bots type as people do). Each line is put
/// together from pieces — <c>(a|b|)</c> is one of them, or nothing — then typed in its guest's own hand (<see cref="ChatHand"/>). Nothing it
/// claims is false: a won line is of a gate that won, a lost one names what came instead, a total is the round's.
/// </summary>
internal static class KenoTwentyOfEightyGuestLines
{
    /// <summary>The page's own box holds 40 characters.</summary>
    public const int MostLength = 40;

    private static readonly string[] Call =
    [
        "(vào|theo|ôm|quất|đánh|chơi|làm) {g} (|phát|nhẹ|xem sao|thôi|ván này|đây)", "{g} (đi ae|nào|nhé|thôi|xem sao|ván này|phát)", "(ván này|tin|chốt) {g} (|nhé|ae)",
        "{a} {g} (|nào|thôi|nhẹ)", "ai (theo|chung) {g} (ko|với)", "(vào|quất|ôm) {a} {g}", "{g} {a} (|xem sao|cho máu|thôi)", "(cho xin|xin) {g} (|đi|nào|phát)",
        "(liều|máu) (|ván này ){g}", "cho em (|xin ){g} (|đi|nào)",
    ];

    private static readonly string[] Run =
    [
        "{g} bệt (|rồi|kìa|ghê|theo ko ae)", "(cầu|đang) bệt {g} (|rồi|kìa)", "bẻ {g} (|đi|ko ae|chưa)", "{k} (ván|kỳ) {g} (|liền|rồi)", "{g} {k} (ván|kỳ) (rồi|liền)",
        "(theo|bám) {g} (tiếp|đi ae)", "{g} (mãi|hoài) (thế|vậy)",
    ];

    private static readonly string[] Result =
    [
        "(ra|về) {b} (|rồi|kìa|nhé)", "{t} (|điểm )(|{b}) (|rồi|kìa)", "tổng {t} (|{b}|rồi|kìa)", "{b} (|{e}) (|rồi|kìa)", "(ai|có ai) (ăn|theo) {b} (ko|chưa)", "{t} {e} (|rồi|kìa)",
        "{b} {t} (|kìa|nhé)", "về {d} (|kìa|rồi)", "(ra|về) {u} (|kìa|rồi)",
    ];

    // A total within five of the line between the halves.
    private static readonly string[] ResultNearBig = ["{t} (suýt|tí nữa) tài", "{t} (sát|gần) tài (|cay|thế)", "{t} (thiếu|hụt) {m} điểm (|cay|tài)"];
    private static readonly string[] ResultNearSmall = ["{t} (vừa đủ|vừa qua) tài", "{t} (suýt|tí nữa) xỉu", "{t} (sát|gần) xỉu (|cay|thế)"];

    private static readonly string[] Won =
    [
        "(ăn|húp|trúng) {g} (|rồi|nhẹ|ae ơi|ngon)", "{g} (chuẩn|ngon|thơm|đẹp) (|quá|luôn)", "(ngon|thơm|húp|chuẩn|về bờ|có cháo) (|rồi|ae|quá)", "(ăn|húp|dc) {w} (|nhẹ|ngon|rồi)",
        "(may|hên) (|mà )theo {g}", "biết ngay {g} mà", "{g} (cứu|gỡ lại|gỡ hoà)", "{t} (ngon|đẹp|chuẩn)",
    ];

    // A gate that pays four times and more.
    private static readonly string[] WonBig = ["(ăn|nổ|trúng) {g} (thật|này|ae ơi|đậm)", "{g} (nổ|về) (thật|rồi|kìa)", "(trời|ôi|uầy) (ăn|trúng) {g}", "{g} (ăn đậm|sướng|đỉnh)"];

    private static readonly string[] Lost =
    [
        "(tạch|trượt|xịt|toang) (|{g}) (|rồi|tiếp)", "{g} (xịt|tạch|gãy|trượt) (|rồi|cay)", "(cay|đen|chán|nản) (|thế|quá|ghê)", "(ván|kỳ) sau (gỡ|gấp|tính|nghỉ)",
        "ra {o} (cay|chán|đen) (|thế|quá)", "(bay|mất|đi) {a} (|rồi|cay)", "(đánh|theo) {g} (|thì|mà) ra {o}", "(thôi|nghỉ) (tay|tí|đã) (|vậy)", "{o} (à|hả|mới chịu)",
    ];

    private static readonly string[] Idle =
    [
        "(alo|hello|hi|chào) (|ae|cả nhà|mn)", "(ae|mn) (vào|theo|đánh) gì (|thế|vậy|đấy|ván này)", "(soi|bắt) cầu (khó|mệt|hoa mắt) (|thật|quá|ghê)",
        "(nay|hôm nay) (đỏ|đen|xu|hên|vui) (|thế|phết|ghê|quá)", "(chờ|hóng) (bi|ván mới|kết quả)", "(đánh|chơi) (nhẹ|vui|đều tay|từ từ) (thôi|là chính)", "(ai|có ai) (về bờ|đang lãi) (chưa|ko)",
        "20 bi (chạy|rơi) (nhanh|lâu) (thế|ghê|quá)", "nghỉ (tí|tay tí|1 ván|uống nước đã)", "(đông|vui) (thế|ghê|phết|nhỉ)", "hồi hộp (thế|quá|ghê)", "mạng lag (thế|quá|ghê)",
        "(mới|vừa) vào (|ae ơi|có gì hot ko|chơi sao)", "(tài xỉu|rồng hổ|ngũ hành) (dễ ăn|hay|vui) hơn (|ko ae|nhỉ)", "(haha|kkk|hihi|=.=|hic|uầy|chà)",
        "(bác|ông) nào (đang đỏ|soi chuẩn) cho xin (|cửa|cầu)", "đánh theo (ae|mấy bác) (|vậy|thôi)", "(đều tay|đi nhẹ) (cho chắc|cho lành|thôi)", "(ngũ hành|hoà) (ăn đậm|máu) (|phết|nhỉ)",
        "(lâu|mãi) mới (xong|ra) (|1 )ván", "ai (chơi|đánh) (ngũ hành|rồng hổ) (ko|chưa)",
    ];

    private static readonly string[] Night = ["(ai|còn ai) (thức|chưa ngủ) (ko|không)", "(khuya|muộn) (rồi|thế) (|mà vẫn đông|còn ngồi)", "(ván cuối|nốt ván) (rồi ngủ|đi ngủ|nào)"];

    // A coarser word, from those who use them.
    private static readonly string[] SlangWon = ["ngon vl", "húp (trọn|đậm)", "(ăn|nổ) vl", "đỉnh vl"];
    private static readonly string[] SlangLost = ["đen vl", "cay vl", "(tạch|toang) (mẹ|cmn) rồi", "(chán|nản) vl"];
    private static readonly string[] SlangIdle = ["vl", "vãi", "(chán|vui|lag) vl", "hồi hộp vl", "(lâu|đông|nhanh) vãi"];

    private static readonly string[] GladTails = [" =))", " :))", " hehe", " kkk", " haha", " :D", " ^^"];
    private static readonly string[] SadTails = [" hic", " :((", " =((", " haiz", " TT", ".."];

    /// <summary>
    /// A line of guest <paramref name="guestId"/> about <paramref name="topic"/>; null when none came out short enough.
    /// <paramref name="lateNight"/>: it is late where the players are.
    /// </summary>
    public static string? Say(KenoTwentyOfEightyTopic topic, KenoTwentyOfEightyTold told, long guestId, bool lateNight, Random random)
    {
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(random);
        var hand = ChatHand.Of(guestId);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var slang = hand.Slang && random.Next(100) < 30;
            var forms = topic switch
            {
                KenoTwentyOfEightyTopic.Call => Call,
                KenoTwentyOfEightyTopic.Run => Run,
                KenoTwentyOfEightyTopic.Result => ResultForms(told.Outcome!.Total, random),
                KenoTwentyOfEightyTopic.Won => slang ? SlangWon : TwentyOfEightyPaytable.RateHundredths(told.Type!.Value) >= 400 && random.Next(2) == 0 ? WonBig : Won,
                KenoTwentyOfEightyTopic.Lost => slang ? SlangLost : Lost,
                _ => slang ? SlangIdle : lateNight && random.Next(6) == 0 ? Night : Idle,
            };
            var line = hand.Write(Filled(Expanded(Pick(forms, random), random), told), random);
            if (random.Next(100) < 14)
            {
                line += Pick(topic == KenoTwentyOfEightyTopic.Lost ? SadTails : GladTails, random);
            }

            if (line.Length is > 0 and <= MostLength)
            {
                return line;
            }
        }

        return null;
    }

    /// <summary>The gate as players type it.</summary>
    internal static string GateWord(TwentyOfEightyBetType type) => type switch
    {
        TwentyOfEightyBetType.Big => "tài",
        TwentyOfEightyBetType.Small => "xỉu",
        TwentyOfEightyBetType.Odd => "lẻ",
        TwentyOfEightyBetType.Even => "chẵn",
        TwentyOfEightyBetType.Dragon => "rồng",
        TwentyOfEightyBetType.Tiger => "hổ",
        TwentyOfEightyBetType.DragonTigerTie => "hoà",
        TwentyOfEightyBetType.Up => "trên",
        TwentyOfEightyBetType.UpDownTie => "giữa",
        TwentyOfEightyBetType.Down => "dưới",
        TwentyOfEightyBetType.BigOdd => "tài lẻ",
        TwentyOfEightyBetType.SmallOdd => "xỉu lẻ",
        TwentyOfEightyBetType.BigEven => "tài chẵn",
        TwentyOfEightyBetType.SmallEven => "xỉu chẵn",
        TwentyOfEightyBetType.Gold => "kim",
        TwentyOfEightyBetType.Wood => "mộc",
        TwentyOfEightyBetType.Water => "thuỷ",
        TwentyOfEightyBetType.Fire => "hoả",
        TwentyOfEightyBetType.Earth => "thổ",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a gate of Keno 2415."),
    };

    /// <summary>Coins as players type them: "50k", "1tr", "1tr5".</summary>
    internal static string Money(long coins)
    {
        if (coins < 1_000_000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{coins / 1_000}k");
        }

        var tenths = coins % 1_000_000 / 100_000;
        return tenths == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{coins / 1_000_000}tr")
            : string.Create(CultureInfo.InvariantCulture, $"{coins / 1_000_000}tr{tenths}");
    }

    private static string[] ResultForms(int total, Random random) =>
        total is >= TwentyOfEightyOutcome.LeastBig - 5 and < TwentyOfEightyOutcome.LeastBig && random.Next(2) == 0 ? ResultNearBig
        : total is >= TwentyOfEightyOutcome.LeastBig and < TwentyOfEightyOutcome.LeastBig + 5 && random.Next(2) == 0 ? ResultNearSmall
        : Result;

    // Each piece from what the line is said with: one the topic does not give is in none of its forms.
    private static string Filled(string line, KenoTwentyOfEightyTold told)
    {
        if (told.Type is { } type)
        {
            line = line.Replace("{g}", GateWord(type), StringComparison.Ordinal);
            if (told.Outcome is { } mine)
            {
                line = line.Replace("{o}", GateWord(mine.WinnerOf(TwentyOfEightyBetTypes.GroupOf(type))), StringComparison.Ordinal);
            }

            // What a win brings on top of the stake, as the game pays it.
            line = line.Replace("{w}", Money((told.Amount * TwentyOfEightyPaytable.RateHundredths(type) / 100) - told.Amount), StringComparison.Ordinal);
        }

        if (told.Outcome is { } outcome)
        {
            line = line.Replace("{t}", Number(outcome.Total), StringComparison.Ordinal)
                .Replace("{b}", GateWord(outcome.Combination), StringComparison.Ordinal)
                .Replace("{d}", GateWord(outcome.DragonTiger), StringComparison.Ordinal)
                .Replace("{u}", GateWord(outcome.UpDown), StringComparison.Ordinal)
                .Replace("{e}", GateWord(outcome.FiveElements), StringComparison.Ordinal)
                .Replace("{m}", Number(TwentyOfEightyOutcome.LeastBig - outcome.Total), StringComparison.Ordinal);
        }

        return line.Replace("{a}", Money(told.Amount), StringComparison.Ordinal).Replace("{k}", Number(told.Count), StringComparison.Ordinal);
    }

    // (a|b|): one of them, the innermost first.
    private static string Expanded(string form, Random random)
    {
        while (form.IndexOf(')', StringComparison.Ordinal) is >= 0 and var close)
        {
            var open = form.LastIndexOf('(', close);
            form = string.Concat(form.AsSpan(0, open), Pick(form[(open + 1)..close].Split('|'), random), form.AsSpan(close + 1));
        }

        return form;
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

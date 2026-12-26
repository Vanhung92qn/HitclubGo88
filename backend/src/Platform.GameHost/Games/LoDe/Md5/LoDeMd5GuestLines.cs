using System.Globalization;
using Games.LoDe;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>What a guest speaks of: only ever something the players have been shown.</summary>
internal enum LoDeMd5Topic
{
    /// <summary>A greeting, a wish, a laugh: of no draw and nobody's luck.</summary>
    Idle,

    /// <summary>What it plays in the draw still open.</summary>
    Call,

    /// <summary>What it played came out.</summary>
    Won,

    /// <summary>What it played did not.</summary>
    Lost,

    /// <summary>Something read off the sheet just shown.</summary>
    Sheet,
}

/// <summary>What a line is said with: the guest's play, what it did, the sheet it did it on. Nothing of it for an idle word.</summary>
internal sealed record LoDeMd5Told(LoDeCall? Call = null, LoDeCallOutcome? Outcome = null, PrizeSheet? Sheet = null);

/// <summary>
/// The words of Siêu Tốc MD5's guests (docs/cong/go88/HOP-DONG-LO-DE.md §9; the owner, 2026-12-26: bots type as people do). Each line is put
/// together from pieces — <c>(a|b|)</c> is one of them, or nothing — then typed in its guest's own hand (<see cref="ChatHand"/>). Nothing it
/// claims is false: a won line is of a play that won by the game's own rule (<see cref="LoDeChatComposer.OutcomeOf"/>), a line of a sheet
/// takes its numbers from that sheet, and a play or an idle word claims nothing of what was drawn. No line has more than
/// <see cref="MostDigits"/> digits: from seven on — a digit and some syllables count alike — the page takes the line for a telephone number,
/// hides it and its writer's next ten minutes (T024/CheckContentChatInvalid.ts:79-127).
/// </summary>
internal static class LoDeMd5GuestLines
{
    /// <summary>The page's own box holds 40 characters.</summary>
    public const int MostLength = 40;

    /// <inheritdoc cref="LoDeMd5GuestLines"/>
    public const int MostDigits = 4;

    private static readonly string[] CallLo =
    [
        "(vào|quất|đánh|theo|ôm|làm|chơi|nuôi) (|con |lô ){n} (|xem sao|thôi|nhẹ|kỳ này|nào|đây)", "{n} (đi ae|nhé|nào|đẹp đấy|kỳ này|xem sao|có ai theo ko)",
        "(kỳ này|tin|chốt) (|con ){n} (|nhé|ae|đi)", "ai (theo|chung) (|con ){n} (ko|với)", "lô {n} (|đi|nào|nhé|kỳ này|thử xem)", "(cho xin|xin) con {n} (|đi|nào|phát)",
        "bao lô {n} (|thôi|nhé|kỳ này)", "(nuôi|theo) {n} tiếp (|đã|thôi)", "mơ thấy {n} (|nên theo|đánh thử)",
    ];

    private static readonly string[] CallDe =
    [
        "đề {n} (|đi|nhé|nào|xem sao|thôi|kỳ này)", "(vào|đánh|quất|xin|chốt) đề {n} (|nhẹ|luôn|ae|thôi)", "đề (kỳ này|nay) {n} (|nhé|đi)", "(liều|máu) (|con )đề {n}",
    ];

    private static readonly string[] CallXien = ["xiên {n} {m} (|nhé|đi|xem sao)", "(ghép|đánh|vào) xiên {n} {m}", "{n} với {m} (đẹp đôi|cặp này|xiên đi)", "ghép {n} {m} (thử|xem sao)"];
    private static readonly string[] CallCang = ["3 càng {n} (|liều|xem sao)", "càng {n} (đi|nào|liều|phát)", "(liều|máu|thử) càng {n}"];
    private static readonly string[] CallHead = ["đầu {n} (|đi|nhé|thôi|kỳ này)", "(vào|đánh|ôm|theo) đầu {n} (|nhẹ|xem sao)"];
    private static readonly string[] CallTail = ["đuôi {n} (|đi|nhé|thôi|kỳ này)", "(vào|đánh|ôm|theo) đuôi {n} (|nhẹ|xem sao)"];

    private static readonly string[] WonLo =
    [
        "(ăn|trúng|nổ|dính) (|con |lô ){n} (|rồi|rồi ae|ngon)", "{n} về (rồi|kìa|thật) (|ngon|thơm|ae ơi)", "(ngon|thơm|húp|chuẩn|về bờ|có cháo) (|rồi|ae|quá)", "biết ngay {n} mà",
        "{n} (ngon|chuẩn|đẹp) (|quá|luôn)", "(may|hên) có {n} (|gỡ lại)", "{n} (cứu|cứu kèo|gỡ hoà)",
    ];

    private static readonly string[] WonLoTwice = ["{n} {k} nháy (|sướng|ngon quá|ae ơi|luôn)", "ăn {k} nháy (|rồi|luôn|ngon)", "(nổ|về) {k} nháy {n} (|kìa)", "{k} nháy (sướng|ngon|đậm) (|quá|thế)"];

    private static readonly string[] WonDe =
    [
        "(ăn|trúng|nổ) đề (rồi|{n} rồi|{n}) (|ae ơi)", "đề {n} (nổ|về) (thật|rồi|kìa) (|ae ơi)", "(trời|ôi|uầy) trúng đề (|{n}|thật này)", "đề {n} (đỉnh|ngon|ăn đậm)",
    ];

    private static readonly string[] WonXien = ["(ăn|trúng|nổ) xiên (rồi|{n} {m}) (|ae)", "xiên (về đủ|nổ rồi|đủ cặp) (|ngon|kìa)", "{n} {m} về cả (|đôi|đẹp)"];
    private static readonly string[] WonCang = ["trúng càng {n} (|ae ơi|thật này)", "càng {n} (nổ|về) (thật|rồi)", "(trời|uầy) ăn càng (|{n})"];
    private static readonly string[] WonHead = ["đầu {n} (ăn|về|ngon) (rồi|kìa)", "(ăn|trúng) đầu {n} (|nhẹ|rồi)"];
    private static readonly string[] WonTail = ["đuôi {n} (ăn|về|ngon) (rồi|kìa)", "(ăn|trúng) đuôi {n} (|nhẹ|rồi)"];

    private static readonly string[] LostLo =
    [
        "(tạch|trượt|xịt|toang) (|con |lô ){n} (|rồi)", "{n} (ko về|chưa về|lặn mất|mất hút|trốn đâu)", "(cay|đen|chán|nản) (|thế|quá|ghê)", "kỳ sau (gỡ|theo tiếp|nuôi tiếp|tính)",
        "nuôi tiếp {n} (|vậy|thôi)", "ko có {n} (|à|buồn thế|chán)", "{n} (chơi mình|hại mình|phũ) (|quá|rồi)", "(thôi|nghỉ) (|con ){n} (|vậy|đổi con)", "(xịt|tạch|trượt) (|rồi|tiếp|nữa)",
    ];

    // A play that missed by a hair: what came next to it, or turned round.
    private static readonly string[] LostNear = ["đánh {n} (về|ra) {x} (|cay thế|đen)", "ra {x} (mà ko|chứ ko) ra {n}", "(lệch|sát) (tí|xíu) (|rồi|cay)", "{x} về (mà|lại) ko có {n}"];

    private static readonly string[] LostDe = ["đề (tạch|trượt|xịt|ko về) (|rồi|tiếp)", "đề về {s} (cay|chán|mất rồi|toang)", "(tạch|trượt|toang) đề (|rồi|{n})", "đề {n} (xịt|lặn|chưa về)"];
    private static readonly string[] LostXien = ["xiên (gãy|trượt|tạch|toang) (|rồi|tiếp)", "(gãy|bung) xiên (|rồi|cay)", "{n} {m} (tạch|trượt|chưa về)"];

    // One of the two came, the other did not.
    private static readonly string[] LostXienByOne = ["(thiếu|gãy) (mỗi|mất) con {x}", "xiên gãy {x} (|cay|rồi)", "có mỗi {y} (thiếu|ko có) {x}"];
    private static readonly string[] LostCang = ["càng (trượt|tạch|xịt) (|rồi)", "(trượt|xịt) càng (|rồi|chán)", "càng {n} (lặn|chưa về)"];
    private static readonly string[] LostHead = ["đầu {n} (trượt|tạch|xịt) (|rồi)", "(trượt|toang) đầu (|rồi|{n})", "đề đầu {h} (cay|chán|rồi)"];
    private static readonly string[] LostTail = ["đuôi {n} (trượt|tạch|xịt) (|rồi)", "(trượt|toang) đuôi (|rồi|{n})", "đề đuôi {t} (cay|chán|rồi)"];

    private static readonly string[] SheetSpecial =
    [
        "đề (về|nổ|ra) {s} (|rồi|kìa|ae|nhé)", "đề {s} (rồi|kìa|ai ăn ko|có ai ko)", "(ai|có ai) (ăn|trúng) đề {s} (ko|chưa)", "đầu {h} đuôi {t} (|rồi|kìa)",
    ];

    private static readonly string[] SheetTwice = ["{x} (về|nổ) {k} nháy (|kìa|luôn)", "{k} nháy {x} (|kìa|luôn|ghê|ngon)", "lô {x} {k} nháy (|kìa|ai ăn ko)", "(ai|ae nào) có {x} ko (|{k} nháy kìa)"];
    private static readonly string[] SheetNumber = ["{x} (về|nổ|ra) (rồi|kìa|luôn)", "có {x} (kìa|rồi|nhé)", "(ai|có ai) (ăn|có) {x} ko", "(vừa|mới) (về|ra) {x} (|kìa)"];
    private static readonly string[] SheetSilentHead = ["đầu {d} câm (|rồi|kìa|luôn)", "câm đầu {d} (|rồi|kìa)", "ko có đầu {d} (|nào|luôn)"];
    private static readonly string[] SheetSilentTail = ["đuôi {d} câm (|rồi|kìa|luôn)", "câm đuôi {d} (|rồi|kìa)"];
    private static readonly string[] SheetLoudHead = ["đầu {d} (về|ra) nhiều (thế|ghê|vậy)", "(toàn|nhiều) đầu {d} (|thế|ghê)"];

    private static readonly string[] Idle =
    [
        "(alo|hello|hi|chào) (|ae|cả nhà|mn)", "(ae|mn) (đánh|theo|vào) con (gì|nào) (|thế|vậy|đấy)", "(xin|cho xin) (số|1 con|con lô|vía) (|đẹp )(với|ae|đi)",
        "(soi|bắt) cầu (khó|mệt|hoa mắt) (|thật|quá|ghê)", "(nay|hôm nay) (đỏ|đen|xu|hên|vui) (|thế|phết|ghê|quá)", "(chờ|hóng) (kỳ sau|kết quả|quay)",
        "(đánh|chơi) (nhẹ|vui|đều tay|từ từ) (thôi|là chính)", "(ai|có ai) (về bờ|đang lãi) (chưa|ko)", "(1p|1 phút) (quay|chạy) nhanh (thế|ghê|quá)", "chơi (1p|3p|5p) (cho máu|thôi|đi ae)",
        "nghỉ (tí|tay tí|1 kỳ|uống nước đã)", "(đông|vui) (thế|ghê|phết|nhỉ)", "hồi hộp (thế|quá|ghê)", "mạng lag (thế|quá|ghê)", "(mới|vừa) vào (|ae ơi|có gì hot ko|chơi sao)",
        "(lô|đề|xiên) (dễ ăn|hay|vui) hơn (|ko ae|nhỉ)", "(nuôi|ôm) 1 con (cho chắc|thôi|là dc)", "(haha|kkk|hihi|=.=|hic|uầy|chà)", "kỳ sau (theo|vào) (|ae nhé|đây|mạnh)",
        "(thua|ăn) mấy kỳ rồi (|ae)", "ai (nuôi|theo) số ko", "(chọn|nghĩ) số (mệt|đau đầu) (|quá|ghê)", "(bác|ông) nào (đang đỏ|hay về) cho xin số", "đánh theo (ae|mấy bác) (|vậy|thôi)",
    ];

    private static readonly string[] Night = ["(ai|còn ai) (thức|chưa ngủ) (ko|không)", "(khuya|muộn) (rồi|thế) (|mà vẫn đông|còn ngồi)", "(kỳ cuối|nốt kỳ) (rồi ngủ|đi ngủ|nào)"];

    // A coarser word, from those who use them.
    private static readonly string[] SlangWon = ["ngon vl", "húp (trọn|đậm)", "(ăn|nổ) vl", "đỉnh vl"];
    private static readonly string[] SlangLost = ["đen vl", "cay vl", "(tạch|toang) (mẹ|cmn) rồi", "(chán|nản) vl"];
    private static readonly string[] SlangIdle = ["vl", "vãi", "(chán|vui|lag) vl", "hồi hộp vl", "(lâu|đông|nhanh) vãi"];

    private static readonly string[] GladTails = [" =))", " :))", " hehe", " kkk", " haha", " :D", " ^^"];
    private static readonly string[] SadTails = [" hic", " :((", " =((", " haiz", " TT", ".."];

    /// <summary>
    /// A line of guest <paramref name="guestId"/> about <paramref name="topic"/>, null when none came out short enough or its topic has
    /// nothing to say. <paramref name="stream"/>: the draw's stream in the line, "3p", or nothing; <paramref name="lateNight"/>: it is late
    /// where the players are.
    /// </summary>
    public static string? Say(LoDeMd5Topic topic, LoDeMd5Told told, string stream, long guestId, bool lateNight, Random random)
    {
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(random);
        var hand = ChatHand.Of(guestId);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var slang = hand.Slang && random.Next(100) < 30;
            var line = topic switch
            {
                LoDeMd5Topic.Call => Of(FormsOfCall(told.Call!.Kind), told.Call, random),
                LoDeMd5Topic.Won => slang ? Expanded(Pick(SlangWon, random), random) : Won(told.Call!, told.Outcome!, random),
                LoDeMd5Topic.Lost => slang ? Expanded(Pick(SlangLost, random), random) : Lost(told.Call!, told.Outcome!, told.Sheet!, random),
                LoDeMd5Topic.Sheet => Sheet(told.Sheet!, random),
                _ => Expanded(Pick(slang ? SlangIdle : lateNight && random.Next(6) == 0 ? Night : Idle, random), random),
            };
            // A line with a number of its own is of a draw: which stream's, when it is not the minute's.
            if (stream.Length > 0 && line.Any(char.IsAsciiDigit))
            {
                line = random.Next(3) == 0 ? line + " " + stream : stream + " " + line;
            }

            line = hand.Write(line, random);
            if (random.Next(100) < 14)
            {
                line += Pick(topic == LoDeMd5Topic.Lost ? SadTails : GladTails, random);
            }

            if (line.Length is > 0 and <= MostLength && line.Count(char.IsAsciiDigit) <= MostDigits)
            {
                return line;
            }
        }

        return null;
    }

    private static string[] FormsOfCall(BetKind kind) => kind switch
    {
        BetKind.AnyPrize2 => CallLo,
        BetKind.Special2 => CallDe,
        BetKind.AllOf2 => CallXien,
        BetKind.Special3 => CallCang,
        BetKind.SpecialTens => CallHead,
        BetKind.SpecialUnits => CallTail,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind the crowd calls."),
    };

    private static string Won(LoDeCall call, LoDeCallOutcome outcome, Random random)
    {
        var forms = call.Kind switch
        {
            BetKind.AnyPrize2 => outcome.Hits > 1 ? WonLoTwice : WonLo,
            BetKind.Special2 => WonDe,
            BetKind.AllOf2 => WonXien,
            BetKind.Special3 => WonCang,
            BetKind.SpecialTens => WonHead,
            _ => WonTail,
        };
        return Of(forms, call, random).Replace("{k}", Number(outcome.Hits), StringComparison.Ordinal);
    }

    private static string Lost(LoDeCall call, LoDeCallOutcome outcome, PrizeSheet sheet, Random random)
    {
        var special = sheet.Special;
        if (call.Kind == BetKind.AnyPrize2 && random.Next(3) == 0 && NearestTo(call.Numbers[0], sheet, random) is { } near)
        {
            return Of(LostNear, call, random).Replace("{x}", near, StringComparison.Ordinal);
        }

        if (call.Kind == BetKind.AllOf2 && outcome.NumbersOut.Count == 1 && random.Next(3) > 0)
        {
            var came = outcome.NumbersOut[0];
            return Of(LostXienByOne, call, random).Replace("{y}", came, StringComparison.Ordinal)
                .Replace("{x}", call.Numbers.First(number => number != came), StringComparison.Ordinal);
        }

        var forms = call.Kind switch
        {
            BetKind.AnyPrize2 => LostLo,
            BetKind.Special2 => LostDe,
            BetKind.AllOf2 => LostXien,
            BetKind.Special3 => LostCang,
            BetKind.SpecialTens => LostHead,
            _ => LostTail,
        };
        return Special(Of(forms, call, random), special);
    }

    // What a person reads off a sheet: its special prize, a lô that came more than once, one that came, a head or a tail with none, a head
    // with many.
    private static string Sheet(PrizeSheet sheet, Random random)
    {
        var lo = sheet.Numbers.Select(number => number[^2..]).ToList();
        switch (random.Next(10))
        {
            case < 4:
                return Special(Expanded(Pick(SheetSpecial, random), random), sheet.Special);
            case < 7 when lo.GroupBy(number => number, StringComparer.Ordinal).Where(group => group.Count() > 1).ToList() is { Count: > 0 } twice:
                var most = twice.Max(group => group.Count());
                var best = twice.Where(group => group.Count() == most).ToList();
                return Expanded(Pick(SheetTwice, random), random)
                    .Replace("{x}", best[random.Next(best.Count)].Key, StringComparison.Ordinal).Replace("{k}", Number(most), StringComparison.Ordinal);
            case 7 when Digits.Where(digit => lo.All(number => number[0] != digit)).ToList() is { Count: > 0 } heads:
                return Expanded(Pick(SheetSilentHead, random), random).Replace("{d}", heads[random.Next(heads.Count)].ToString(), StringComparison.Ordinal);
            case 8 when Digits.Where(digit => lo.All(number => number[1] != digit)).ToList() is { Count: > 0 } tails:
                return Expanded(Pick(SheetSilentTail, random), random).Replace("{d}", tails[random.Next(tails.Count)].ToString(), StringComparison.Ordinal);
            case 9 when Digits.Where(digit => lo.Count(number => number[0] == digit) >= 6).ToList() is { Count: > 0 } loud:
                return Expanded(Pick(SheetLoudHead, random), random).Replace("{d}", loud[random.Next(loud.Count)].ToString(), StringComparison.Ordinal);
            default:
                return Expanded(Pick(SheetNumber, random), random).Replace("{x}", lo[random.Next(lo.Count)], StringComparison.Ordinal);
        }
    }

    private const string Digits = "0123456789";

    // A lô that came next to number — one more, one less — or turned round; null when none did.
    private static string? NearestTo(string number, PrizeSheet sheet, Random random)
    {
        var value = int.Parse(number, CultureInfo.InvariantCulture);
        string[] near = [((value + 1) % 100).ToString("00", CultureInfo.InvariantCulture), ((value + 99) % 100).ToString("00", CultureInfo.InvariantCulture), $"{number[1]}{number[0]}"];
        var came = near.Where(one => one != number && sheet.Numbers.Any(drawn => drawn.EndsWith(one, StringComparison.Ordinal))).ToList();
        return came.Count > 0 ? came[random.Next(came.Count)] : null;
    }

    private static string Of(string[] forms, LoDeCall call, Random random) => Expanded(Pick(forms, random), random)
        .Replace("{n}", call.Numbers[0], StringComparison.Ordinal)
        .Replace("{m}", call.Numbers[^1], StringComparison.Ordinal);

    private static string Special(string line, string special) => line
        .Replace("{s}", special[^2..], StringComparison.Ordinal)
        .Replace("{h}", special[^2].ToString(), StringComparison.Ordinal)
        .Replace("{t}", special[^1].ToString(), StringComparison.Ordinal);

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

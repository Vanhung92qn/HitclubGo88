using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Games.LongTu;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// What a guest of the virtual table is talking about — always something true of its own entries or of what the table shows
/// (<see cref="LongTuGuestChatter"/>).
/// </summary>
internal enum LongTuTalk
{
    /// <summary>The side it has just put chips on.</summary>
    Call,

    /// <summary>It is on both sides of the round, a turn each.</summary>
    CallBoth,

    /// <summary>What the others are backing.</summary>
    Ask,

    /// <summary>The side it is on, to somebody who asked.</summary>
    Answer,

    /// <summary>A long quote on offer.</summary>
    Odds,

    /// <summary>Which side the cards on the table have ahead.</summary>
    Lead,

    /// <summary>The two sides level on the table.</summary>
    Level,

    /// <summary>The next card about to be turned over.</summary>
    NextCard,

    /// <summary>The fourth card of each side, the one that decides.</summary>
    LastCard,

    /// <summary>A side the road keeps showing.</summary>
    Hot,

    /// <summary>A side the road has not shown for some rounds.</summary>
    Cold,

    /// <summary>It came out ahead.</summary>
    Won,

    /// <summary>It came out well ahead.</summary>
    WonBig,

    /// <summary>Its side lost.</summary>
    Lost,

    /// <summary>The round was a draw.</summary>
    Draw,

    /// <summary>To somebody who just said it won.</summary>
    Cheer,

    /// <summary>Nothing of the game's.</summary>
    Idle,
}

/// <summary>
/// A thing to say: the side it is about, the other side, a count (rounds, a card's rank or a score) and an amount, where the talk has one.
/// </summary>
internal readonly record struct LongTuTopic(LongTuTalk Talk, int Side = 0, int Other = 0, int Count = 0, long Amount = 0, int Odds = 0);

/// <summary>A line made, and the pattern it was made from: neither is said again for a while.</summary>
internal readonly record struct LongTuLine(string Text, string Pattern);

/// <summary>
/// How a guest types, the same for good (drawn from its id): with accents or without, short forms or not, a capital first or not, the laugh
/// and the sigh it ends a line with, and whether it swears a little. A copy of Bát Môn's (BatMonVoice), with Long Tu's own salt.
/// </summary>
internal readonly record struct LongTuVoice(bool Accents, bool ShortForms, bool Capital, bool Slang, string Laugh, string Sigh)
{
    /// <summary>How many of the guests ever talk, per cent: at a table most only play.</summary>
    public const int TalkersPercent = 25;

    private const ulong VoiceSalt = 0x0612_C4A7_0000_0001UL;

    private static readonly string[] Laughs = ["", "", "", " =))", " =)))", " kkk", " haha", " hihi", " :))", " 😂", " 😎", " :v"];
    private static readonly string[] Sighs = ["", "", "", " =((", " :((", " huhu", " haiz", " 😭", "...", " chán"];

    public static LongTuVoice Of(long playerId)
    {
        var drawn = BotPresence.Mix((ulong)playerId ^ VoiceSalt);
        return new LongTuVoice(
            Accents: drawn % 100 < 52,
            ShortForms: (drawn >> 8) % 100 < 45,
            Capital: (drawn >> 16) % 100 < 25,
            Slang: (drawn >> 24) % 100 < 30,
            Laugh: Laughs[(int)((drawn >> 32) % (ulong)Laughs.Length)],
            Sigh: Sighs[(int)((drawn >> 40) % (ulong)Sighs.Length)]);
    }

    public static bool Talks(long playerId) => (BotPresence.Mix((ulong)playerId ^ VoiceSalt) >> 48) % 100 < TalkersPercent;
}

/// <summary>
/// Words for Long Tu's virtual table (the owner, 2026-12-26: "chat như người gõ thật"): short, in the voice of the guest that says it. A
/// pattern is written once in full Vietnamese; the voice shortens it, drops its accents, starts it with a capital, stretches its end or
/// puts its own laugh after it — so one pattern reads as many people. None is one of the client's ready lines (LTC's quick chat). It
/// decides neither who speaks nor when, and holds no state of the game: <see cref="LongTuGuestChatter"/> asks only for what is true. Pure
/// but for the <see cref="Random"/> it is handed. Built on Bát Môn's composer (BatMonChatComposer; CLAUDE.md §2).
/// </summary>
internal static class LongTuChatComposer
{
    /// <summary>As the players' own.</summary>
    public const int MaxLength = LongTuChatCommand.MaxLength;

    // The two sides as players call them (the client paints one blue, one red).
    private static readonly string[] Blue = ["xanh", "xanh", "bên xanh", "cửa xanh"];
    private static readonly string[] Red = ["đỏ", "đỏ", "bên đỏ", "cửa đỏ"];

    private static readonly Dictionary<LongTuTalk, string[]> Patterns = new()
    {
        [LongTuTalk.Call] =
        [
            "{g}", "{g} đi", "{g} nào", "vào {g}", "theo {g}", "ôm {g}", "{g} nhé", "làm tí {g}", "{g} vòng này", "vòng này {g}", "tin {g}",
            "{a} {g}", "{g} {a}", "vào {g} {a} thử", "lại {g}", "{g} tiếp", "thử {g} xem", "{g} nhẹ thôi", "xin con {g}", "chốt {g}",
            "đánh {g} đây", "{g} cho dễ thở", "mình {g} nhé anh em", "vẫn {g} thôi", "đổi sang {g}", "quất {g}", "lên {g}", "{g} về bờ nào",
            "cho {g} một cơ hội", "linh cảm {g}", "ai {g} cùng không", "{g} không về thì nghỉ", "xuống {a} {g} rồi", "nuôi {g}", "bám {g} thôi",
            "{g} ăn chắc", "theo {g} cho lành", "{g} vòng cuối", "vào {g} tất tay đâu, nhẹ thôi",
        ],
        [LongTuTalk.CallBoth] =
        [
            "ôm cả hai bên", "{g} rồi {h}, rải cho chắc", "vòng trước {h} vòng này {g}", "đánh cả hai cho vui", "{g} chính {h} phụ",
            "kẹp hai bên", "chia đôi {g} {h}", "hai bên cùng có tí", "{h} xong quay sang {g}",
        ],
        [LongTuTalk.Ask] =
        [
            "vào bên nào đây anh em", "ván này đánh gì", "xanh hay đỏ giờ", "anh em vào bên nào rồi", "gợi ý phát", "ai soi được gì không",
            "đánh gì đây trời", "phân vân quá", "theo ai giờ", "ai đang đỏ cho theo với", "mọi người vào đâu thế", "chọn hộ một bên đi",
            "bí quá không biết vào đâu", "nay bên nào thơm", "bài thế này vào đâu hả anh em",
        ],
        [LongTuTalk.Answer] =
        [
            "{g} đi", "tôi {g}", "mình đang {g}", "{g} xem", "theo tôi {g}", "{g} nhé bạn", "thử {g} coi", "đang ôm {g} đây",
            "thấy {g} sáng nước hơn", "{g} chứ gì nữa", "vào {g} cùng cho vui",
        ],
        [LongTuTalk.Odds] =
        [
            "{g} x{o} kìa", "x{o} bên {g} ngon đấy", "{g} ăn x{o} cơ à", "hệ số {g} x{o}, vào thôi", "x{o} mà không vào thì phí",
            "{g} x{o} liều phát", "vòng này {g} x{o}", "x{o} đẹp đấy chứ",
        ],
        [LongTuTalk.Lead] =
        [
            "{g} đang dẫn", "{g} hơn {n} điểm", "{g} trên tay rồi", "bài {g} đẹp hơn hẳn", "{g} dẫn {n} nhẹ nhàng", "nhìn là biết {g} hơn",
            "{g} cầm chắc rồi còn gì", "{h} khó đuổi đấy", "{g} hơn {n}, còn một lá nữa thôi",
        ],
        [LongTuTalk.Level] =
        [
            "hai bên bằng nhau", "căng, ngang điểm", "ngang nhau thế này khó chọn", "bằng điểm rồi", "lá cuối quyết hết", "hoà đến giờ",
            "ngang quá, đánh bên nào cũng run",
        ],
        [LongTuTalk.NextCard] =
        [
            "lật lá nữa đi", "mở tiếp đi", "lá sau quan trọng đây", "chờ lá tiếp theo", "lật nhanh cái", "hồi hộp lá này",
            "lá này mà to là ấm", "xin một lá to", "cho {g} một lá đẹp",
        ],
        [LongTuTalk.LastCard] =
        [
            "lá cuối ăn thua", "chốt lá cuối", "lá cuối đi", "cho {g} lá cuối to vào", "nín thở lá cuối", "lá cuối quyết định",
            "cầu lá cuối", "lá cuối đừng phụ anh em", "đến lá cuối rồi",
        ],
        [LongTuTalk.Hot] =
        [
            "{g} ra suốt", "lại {g} nữa à", "{g} đang vào cầu", "{g} nóng quá", "{g} hoài vậy", "mấy ván nay toàn {g}", "theo {g} tiếp không",
            "{g} vẫn chưa dứt", "ai bắt {g} từ nãy chắc ấm", "cầu {g} đẹp đấy",
        ],
        [LongTuTalk.Cold] =
        [
            "{g} {n} ván chưa ra", "{n} ván không thấy {g}", "{g} lặn đâu rồi", "chờ {g} mãi", "{g} sắp về rồi đấy", "đợi {g} {n} ván rồi",
            "{g} đi vắng à", "ván này chắc {g}", "nuôi {g} đến ván thứ {n}",
        ],
        [LongTuTalk.Won] =
        [
            "ăn {g} rồi", "{g} về rồi", "húp {a}", "+{a}", "được {a}", "ngon", "có ăn", "{g} uy tín", "biết ngay {g} mà", "đúng {g}",
            "nhẹ {a}", "về bờ được tí", "ăn rồi", "{g} chuẩn", "gỡ lại {a}", "được ván này", "cảm ơn {g}", "có {a} ăn sáng", "ngọt",
            "ấm rồi", "thơm", "trúng {g} rồi anh em", "{g} không phụ mình", "lá cuối về đúng {g}",
        ],
        [LongTuTalk.WonBig] =
        [
            "húp trọn {a}", "ăn đậm rồi", "về {a}", "quá đã", "{a} một ván", "ảo thật", "{g} nổ to", "ván này đáng", "sướng quá",
            "lãi {a} rồi nghỉ thôi", "{g} đỉnh thật", "nay trúng mánh", "x{o} mà trúng thì khỏi nói",
        ],
        [LongTuTalk.Lost] =
        [
            "trượt rồi", "tạch", "lại trượt", "đen quá", "{g} phản mình", "bay {a}", "mất {a} rồi", "sao lại {h}", "đánh {g} thì ra {h}",
            "cay thật", "hụt", "nghỉ một ván", "chán {g}", "xa bờ rồi", "lại {h}", "gãy", "-{a}", "đi tong {a}", "lá cuối hại mình",
            "ván sau gỡ", "{h} nhiều thế", "thua thông rồi", "bỏ {g} thì nó ra cho xem", "thôi xong", "nay không có số",
            "dẫn cả ván rồi thua lá cuối",
        ],
        [LongTuTalk.Draw] =
        [
            "hoà à", "hoà thì ai cũng tạch", "lại hoà", "hoà mất tiền oan", "đúng lúc hoà", "hoà thật à trời", "hiếm thế mà cũng gặp",
            "hoà, huề cả làng",
        ],
        [LongTuTalk.Cheer] =
        [
            "chúc mừng", "ghê vậy", "đỉnh", "xin vía", "mời nước đi", "nhất bạn rồi", "số hưởng", "cho theo với", "khao đi", "xin tí may",
            "ngon thế", "ghen tị thật",
        ],
        [LongTuTalk.Idle] =
        [
            "chào cả nhà", "nay đông nhỉ", "chơi cho vui thôi", "từ từ thôi anh em", "đánh nhỏ cho lâu", "mới vào, nay sao rồi", "bàn này vui",
            "ngồi xem đã", "nghỉ tay tí", "vừa đi pha cà phê về", "nay cầu khó nhằn", "anh em nhiệt tình quá", "ngồi từ nãy giờ",
            "đều tay thôi", "hết ván này đi tắm", "vợ gọi rồi", "mạng lag quá", "ván nữa rồi nghỉ", "nói thế chứ nghỉ sao được",
            "ai chơi lâu chưa", "bài về nhanh phết", "chơi ít thôi nhé", "đang họp mà vẫn ngó", "pin còn 5%",
        ],
    };

    private static readonly string[] Night = ["khuya rồi vẫn đông nhỉ", "chưa ngủ à anh em", "mai còn đi làm nữa", "ván cuối rồi đi ngủ", "đêm nào cũng gặp mấy ông"];
    private static readonly string[] Morning = ["sáng ra làm vài ván", "cà phê chưa anh em", "chào buổi sáng", "mới sáng đã đông thế", "đi làm mà vẫn ngó tí"];
    private static readonly string[] Noon = ["nghỉ trưa làm vài ván", "cơm nước gì chưa anh em", "trưa nay ai trực", "ăn xong vào làm tí"];
    private static readonly string[] Evening = ["tối nay đông vui phết", "tan làm rồi vào chơi tí", "cơm tối xong là vào ngay", "tối nay xem ai đỏ"];

    // Forms anybody uses, then the ones of a voice that shortens. Whole words only.
    private static readonly (string Word, string Short)[] Common = [("anh em", "ae")];
    private static readonly (string Word, string Short)[] Shortened =
    [
        ("không", "ko"), ("được", "dc"), ("rồi", "r"), ("mọi người", "mn"), ("với", "vs"), ("nhé", "nha"), ("luôn", "lun"),
        ("biết", "bít"), ("gì", "j"), ("vậy", "z"), ("mình", "mik"), ("tôi", "t"), ("bạn", "b"), ("quyết định", "qd"),
    ];

    private static readonly HashSet<LongTuTalk> Glad = [LongTuTalk.Won, LongTuTalk.WonBig, LongTuTalk.Cheer, LongTuTalk.Idle, LongTuTalk.Lead];
    private static readonly HashSet<LongTuTalk> Sorry = [LongTuTalk.Lost, LongTuTalk.Draw];
    private static readonly string[] Swears = [" vl", " vãi", " vcl", " vãi chưởng"];

    /// <summary>
    /// A line about <paramref name="topic"/> in <paramref name="voice"/> at <paramref name="hour"/> o'clock (Vietnam), or null when what it
    /// drew needs something the topic has not got, or is too long: the caller draws again.
    /// </summary>
    public static LongTuLine? Compose(LongTuTopic topic, LongTuVoice voice, int hour, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var patterns = topic.Talk == LongTuTalk.Idle && random.Next(100) < 30 ? AtHour(hour) : Patterns[topic.Talk];
        var pattern = patterns[random.Next(patterns.Length)];
        if ((pattern.Contains("{g}", StringComparison.Ordinal) && topic.Side == 0)
            || (pattern.Contains("{h}", StringComparison.Ordinal) && topic.Other == 0)
            || (pattern.Contains("{a}", StringComparison.Ordinal) && topic.Amount < 1_000)
            || (pattern.Contains("{n}", StringComparison.Ordinal) && topic.Count < 2)
            || (pattern.Contains("{o}", StringComparison.Ordinal) && topic.Odds <= Odds.LeastHundredths))
        {
            return null;
        }

        var line = pattern
            .Replace("{g}", SideName(topic.Side, random), StringComparison.Ordinal)
            .Replace("{h}", SideName(topic.Other, random), StringComparison.Ordinal)
            .Replace("{n}", topic.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{o}", Quote(topic.Odds), StringComparison.Ordinal)
            .Replace("{a}", Money(topic.Amount, random), StringComparison.Ordinal);
        line = InVoice(line, topic.Talk, voice, random);
        return line.Length <= MaxLength ? new LongTuLine(line, pattern) : null;
    }

    /// <summary>What two lines share when a reader takes them for the same: no accents, no capitals, no marks, no stretched letters.</summary>
    public static string KeyOf(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var key = new StringBuilder(line.Length);
        foreach (var letter in WithoutAccents(line).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(letter) && (key.Length == 0 || key[^1] != letter || char.IsAsciiDigit(letter)))
            {
                key.Append(letter);
            }
        }

        return key.ToString();
    }

    /// <summary>A quote as the table prints it: hundredths as a number with a comma, its trailing zeros dropped (195 → 1,95; 200 → 2).</summary>
    public static string Quote(int hundredths)
    {
        var whole = hundredths / 100;
        var part = hundredths % 100;
        return part == 0 ? whole.ToString(CultureInfo.InvariantCulture)
            : part % 10 == 0 ? $"{whole},{part / 10}"
            : $"{whole},{part:00}";
    }

    /// <summary>An amount as players write it, cut down to its first figures: 350k · 1tr2 · 12 củ · 1 tỷ 2.</summary>
    public static string Money(long amount, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return amount switch
        {
            < 1_000_000 => $"{amount / 1_000}k",
            < 1_000_000_000 => Parted(amount, 1_000_000, Pick(["tr", "tr", "m", " củ"], random)),
            _ => Parted(amount, 1_000_000_000, Pick([" tỷ", " tỷ", "tỷ"], random)),
        };
    }

    private static string SideName(int side, Random random) => side switch
    {
        (int)BetSide.Blue => Pick(Blue, random),
        (int)BetSide.Red => Pick(Red, random),
        _ => string.Empty,
    };

    private static string Parted(long amount, long unit, string name)
    {
        var whole = amount / unit;
        var tenth = amount % unit * 10 / unit;
        return whole >= 10 || tenth == 0 ? $"{whole}{name}" : name.StartsWith(' ') ? $"{whole}{name} {tenth}" : $"{whole}{name}{tenth}";
    }

    private static string InVoice(string line, LongTuTalk talk, LongTuVoice voice, Random random)
    {
        foreach (var (word, shortForm) in Common)
        {
            line = random.Next(100) < 75 ? Reword(line, word, shortForm) : line;
        }

        if (voice.ShortForms)
        {
            foreach (var (word, shortForm) in Shortened)
            {
                line = random.Next(100) < 60 ? Reword(line, word, shortForm) : line;
            }
        }

        if (voice.Slang && random.Next(100) < 22 && (Glad.Contains(talk) || Sorry.Contains(talk)) && talk is not (LongTuTalk.Idle or LongTuTalk.Cheer))
        {
            line += Pick(Swears, random);
        }
        else if (random.Next(100) < 9)
        {
            line = Stretched(line, random);
        }

        if (!voice.Accents)
        {
            line = WithoutAccents(line);
        }

        if (voice.Capital)
        {
            line = char.ToUpper(line[0], CultureInfo.InvariantCulture) + line[1..];
        }
        else if (random.Next(100) < 4 && line.Length <= 16)
        {
            line = line.ToUpperInvariant();
        }

        return random.Next(100) < 28 ? line + (Glad.Contains(talk) ? voice.Laugh : Sorry.Contains(talk) ? voice.Sigh : string.Empty) : line;
    }

    private static string Reword(string line, string word, string shortForm) =>
        line.Contains(word, StringComparison.Ordinal)
            ? Regex.Replace(line, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])", shortForm)
            : line;

    // "đi" → "điii", "quá" → "quáaa": the last vowel without its accents, held down.
    private static string Stretched(string line, Random random)
    {
        var held = WithoutAccents(line[^1].ToString());
        return "aeiouy".Contains(held, StringComparison.Ordinal) ? line + new string(held[0], random.Next(1, 4)) : line;
    }

    private static string WithoutAccents(string line)
    {
        var plain = new StringBuilder(line.Length);
        foreach (var letter in line.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(letter switch { 'đ' => 'd', 'Đ' => 'D', _ => letter });
            }
        }

        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string[] AtHour(int hour) => hour switch
    {
        >= 23 or < 5 => Night,
        < 11 => Morning,
        < 14 => Noon,
        >= 18 => Evening,
        _ => Patterns[LongTuTalk.Idle],
    };

    private static string Pick(string[] words, Random random) => words[random.Next(words.Length)];
}

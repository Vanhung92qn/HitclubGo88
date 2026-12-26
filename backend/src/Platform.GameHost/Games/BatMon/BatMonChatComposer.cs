using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.BatMon;

/// <summary>What a guest of the virtual table is talking about — always something true of its own bets or of what the table shows (<see cref="BatMonGuestChatter"/>).</summary>
internal enum BatMonTalk
{
    /// <summary>The gate it just put chips on.</summary>
    Call,

    /// <summary>The two gates it bet.</summary>
    CallTwo,

    /// <summary>What the others are betting.</summary>
    Ask,

    /// <summary>The gate it is on, to somebody who asked.</summary>
    Answer,

    /// <summary>A gate the road keeps showing.</summary>
    Hot,

    /// <summary>A gate the road has not shown for some rounds.</summary>
    Cold,

    /// <summary>An X2 cell on a gate it bet.</summary>
    BonusMine,

    /// <summary>An X2 cell on a gate it did not bet.</summary>
    BonusElsewhere,

    /// <summary>The wheels turning, its gate wanted.</summary>
    Spin,

    /// <summary>It came out ahead.</summary>
    Won,

    /// <summary>It came out well ahead: three wheels and more on its gate, or many times its stakes.</summary>
    WonBig,

    /// <summary>A gate of its came, and it still lost on the round.</summary>
    WonLittle,

    /// <summary>None of its gates came.</summary>
    Lost,

    /// <summary>The jackpot's pool as it stands.</summary>
    Pool,

    /// <summary>The jackpot popped on its gate.</summary>
    PoppedMine,

    /// <summary>The jackpot popped on a gate it was not on.</summary>
    PoppedElsewhere,

    /// <summary>To somebody who just said it won.</summary>
    Cheer,

    /// <summary>Nothing of the game's.</summary>
    Idle,
}

/// <summary>A thing to say: its gate, another gate, a count (rounds or wheels) and an amount, where the talk has one.</summary>
internal readonly record struct BatMonTopic(BatMonTalk Talk, int Gate = -1, int Other = -1, int Count = 0, long Amount = 0);

/// <summary>A line made, and the pattern it was made from: neither is said again for a while.</summary>
internal readonly record struct BatMonLine(string Text, string Pattern);

/// <summary>
/// How a guest types, the same for good (drawn from its id): with accents or without, short forms or not, a capital first or not, the laugh and
/// the sigh it ends a line with, and whether it swears a little.
/// </summary>
internal readonly record struct BatMonVoice(bool Accents, bool ShortForms, bool Capital, bool Slang, string Laugh, string Sigh)
{
    /// <summary>How many of the guests ever talk, per cent: at a table most only play.</summary>
    public const int TalkersPercent = 25;

    private const ulong VoiceSalt = 0x0601_C4A7_0000_0001UL;

    private static readonly string[] Laughs = ["", "", "", " =))", " =)))", " kkk", " haha", " hihi", " :))", " 😂", " 😎", " :v"];
    private static readonly string[] Sighs = ["", "", "", " =((", " :((", " huhu", " haiz", " 😭", "...", " chán"];

    public static BatMonVoice Of(long playerId)
    {
        var drawn = BotPresence.Mix((ulong)playerId ^ VoiceSalt);
        return new BatMonVoice(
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
/// Words for Bát Môn's virtual table (the owner, 2026-12-26: "chat như người gõ thật"): short, in the voice of the guest that says it. A pattern is
/// written once in full Vietnamese; the voice shortens it, drops its accents, starts it with a capital, stretches its end or puts its own laugh
/// after it — so one pattern reads as many people. None is one of the client's ready lines. It decides neither who speaks nor when, and holds no
/// state of the game: <see cref="BatMonGuestChatter"/> asks only for what is true. Pure but for the <see cref="Random"/> it is handed.
/// </summary>
internal static class BatMonChatComposer
{
    /// <summary>As the players' own (<see cref="BatMonChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = BatMonChatCommand.MaxLength;

    // The eight gates (T058/DefineEightGate.ts:44-51) as players call them.
    private static readonly string[][] Gates =
    [
        ["vàng"], ["xanh lá", "lá", "xanh lá"], ["ngọc", "xanh ngọc"], ["xanh dương", "dương", "lam"], ["đỏ"], ["hồng"], ["tím"], ["xám"],
    ];

    private static readonly Dictionary<BatMonTalk, string[]> Patterns = new()
    {
        [BatMonTalk.Call] =
        [
            "{g}", "{g} đi", "{g} nào", "vào {g}", "theo {g}", "ôm {g}", "{g} nhé", "làm tí {g}", "{g} ván này", "ván này {g}", "tin {g}", "{a} {g}",
            "{g} {a}", "vào {g} {a} thử", "lại {g}", "{g} tiếp", "thử {g} xem", "{g} nhẹ nhàng thôi", "xin con {g}", "một lòng với {g}",
            "chốt {g}", "đánh {g} đây", "{g} cho dễ thở", "mình {g} nhé anh em", "vẫn {g} thôi", "đổi sang {g}", "{g} phát cuối", "quất {g}",
            "lên {g}", "{g} về bờ nào", "cho {g} một cơ hội", "linh cảm {g}", "mơ thấy {g}", "ai {g} cùng không", "{g} không về thì nghỉ",
            "xuống {a} {g} rồi", "nuôi {g}", "bám {g} thôi",
        ],
        [BatMonTalk.CallTwo] =
        [
            "{g} {h}", "{g} với {h}", "rải {g} {h}", "chơi cả {g} cả {h}", "{g} chính {h} phụ", "ôm {g} lót {h}", "{g} hoặc {h}", "kẹp {g} {h}",
            "chia đôi {g} {h}", "{h} đi, {g} cũng được",
        ],
        [BatMonTalk.Ask] =
        [
            "vào gì đây anh em", "ván này đánh gì", "cửa nào giờ", "anh em vào gì rồi", "gợi ý phát", "có ai soi được gì không", "đánh gì đây trời",
            "phân vân quá", "theo ai giờ", "ai đang đỏ cho theo với", "mọi người vào đâu thế", "chỉ cho con cửa với", "chọn hộ một màu đi",
            "bí quá không biết vào đâu", "nay cửa nào thơm",
        ],
        [BatMonTalk.Answer] =
        [
            "{g} đi", "tôi {g}", "mình đang {g}", "{g} xem", "theo tôi {g}", "{g} nhé bạn", "thử {g} coi", "đang ôm {g} đây", "thấy {g} sáng nhất",
            "{g} chứ gì nữa", "vào {g} cùng cho vui",
        ],
        [BatMonTalk.Hot] =
        [
            "{g} ra suốt", "lại {g} nữa à", "{g} đang vào cầu", "{g} nóng quá", "{g} hoài vậy", "mấy ván nay toàn {g}", "theo {g} tiếp không",
            "{g} vẫn chưa dứt", "ai bắt được {g} từ nãy chắc ấm", "{g} chưa chịu nghỉ",
        ],
        [BatMonTalk.Cold] =
        [
            "{g} {n} ván chưa ra", "{n} ván không thấy {g}", "{g} lặn đâu rồi", "chờ {g} mãi", "{g} sắp về rồi đấy", "đợi {g} {n} ván rồi",
            "{g} đi vắng à", "ván này chắc {g}", "{g} trốn kỹ thật", "nuôi {g} đến ván thứ {n}",
        ],
        [BatMonTalk.BonusMine] =
        [
            "x2 {g} kìa", "x2 vào {g} rồi", "có x2 {g}", "x2 đúng {g} của mình", "x2 {g} về đi", "{g} có x2, thơm", "được cái x2 {g}",
            "dừng ngay x2 {g} nào", "x2 {g} mà ra thì ngon",
        ],
        [BatMonTalk.BonusElsewhere] =
        [
            "x2 lại nằm {g}", "x2 {g} mà không đánh", "biết thế vào {g}", "x2 {g} à", "sao x2 không vào cửa mình", "x2 né mình hoài",
            "vừa bỏ {g} thì x2", "thôi x2 {g} mất rồi",
        ],
        [BatMonTalk.Spin] =
        [
            "{g} {g} {g}", "{g} đi", "về {g} nào", "dừng {g} đi", "hồi hộp quá", "cầu {g}", "nào {g}", "{g} một con thôi", "quay nhanh cái",
            "nín thở", "một bánh {g} là đủ", "ra {g} đi mà", "chậm lại ở {g} đi", "{g} ơi về với anh",
        ],
        [BatMonTalk.Won] =
        [
            "ăn {g} rồi", "{g} về rồi", "húp {a}", "+{a}", "được {a}", "ngon", "có ăn", "{g} uy tín", "biết ngay {g} mà", "đúng {g}", "nhẹ {a}",
            "về bờ được tí", "ăn rồi", "{g} chuẩn", "gỡ lại {a}", "được ván này", "cảm ơn {g}", "có {a} ăn sáng", "ngọt", "ấm rồi", "thơm",
            "trúng {g} rồi anh em", "{g} không phụ mình",
        ],
        [BatMonTalk.WonBig] =
        [
            "{n} bánh {g}", "{g} {n} con luôn", "húp trọn {a}", "ăn đậm rồi", "về {a}", "quá đã", "{a} trong một ván", "ảo thật", "{g} nổ to",
            "ván này đáng", "sướng quá", "lãi {a} rồi nghỉ thôi", "{g} đỉnh thật", "nay trúng mánh",
        ],
        [BatMonTalk.WonLittle] =
        [
            "ăn {g} mà vẫn lỗ", "có {g} mà không bõ", "ra {g} vớt vát tí", "hụt cửa chính", "ăn cửa lót", "gỡ được tí", "ăn bé mất to",
            "đặt {g} ít quá", "tiếc, đánh {g} to hơn thì ngon",
        ],
        [BatMonTalk.Lost] =
        [
            "trượt rồi", "tạch", "lại trượt", "đen quá", "không ra {g} nào", "{g} phản mình", "bay {a}", "mất {a} rồi", "sao lại {h}",
            "đánh {g} thì ra {h}", "cay thật", "hụt", "nghỉ một ván", "chán {g}", "xa bờ rồi", "lại {h}", "gãy", "-{a}", "đi tong {a}",
            "toàn né cửa mình", "ván sau gỡ", "{h} nhiều thế", "thua thông rồi", "bỏ {g} thì nó ra cho xem", "thôi xong", "nay không có số",
        ],
        [BatMonTalk.Pool] =
        [
            "hũ {a} rồi", "hũ to phết", "bao giờ nổ hũ đây", "chờ hũ", "hũ {a} chưa ai ăn à", "ngồi canh hũ", "hũ lên {a} rồi kìa",
            "ván nào cũng mong hũ", "hũ {a} thèm quá", "ăn cái hũ này đổi đời", "sao hũ mãi chưa nổ",
        ],
        [BatMonTalk.PoppedMine] =
        [
            "nổ hũ rồi", "trúng hũ rồi anh em ơi", "có hũ rồi", "đang ôm {g} nổ hũ", "run tay quá", "hũ {g} đúng cửa mình", "không tin nổi",
            "trời ơi có hũ", "bốn bánh {g} luôn", "cuối cùng cũng có hũ", "tay còn đang run",
        ],
        [BatMonTalk.PoppedElsewhere] =
        [
            "nổ hũ kìa", "nổ hũ {g}", "ôi nổ hũ rồi", "hũ vào {g} à", "bốn bánh {g} kìa", "vừa bỏ {g} xong", "sao không đánh {g} trời",
            "ai trúng hũ đấy", "nhìn người ta ăn hũ", "tiếc đứt ruột", "chúc mừng mấy ông ôm {g}", "hũ nổ mà mình ở cửa khác",
        ],
        [BatMonTalk.Cheer] =
        [
            "chúc mừng", "ghê vậy", "đỉnh", "xin vía", "mời nước đi", "nhất bạn rồi", "số hưởng", "cho theo với", "chia ít đi", "khao đi",
            "xin tí may", "ngon thế", "ghen tị thật",
        ],
        [BatMonTalk.Idle] =
        [
            "chào cả nhà", "nay đông nhỉ", "chơi cho vui thôi", "từ từ thôi anh em", "đánh nhỏ cho lâu", "mới vào, nay sao rồi", "bàn này vui",
            "ngồi xem đã", "nghỉ tay tí", "vừa đi pha cà phê về", "nay cầu khó nhằn", "anh em nhiệt tình quá", "ngồi từ nãy giờ", "đều tay thôi",
            "hết ván này đi tắm", "vợ gọi rồi", "mạng lag quá", "ván nữa rồi nghỉ", "nói thế chứ nghỉ sao được", "ai chơi lâu chưa",
            "nhìn quay mà chóng mặt", "chơi ít thôi nhé", "đang họp mà vẫn ngó", "pin còn 5%",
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
        ("không", "ko"), ("được", "dc"), ("rồi", "r"), ("mọi người", "mn"), ("với", "vs"), ("nhé", "nha"), ("luôn", "lun"), ("bao giờ", "bh"),
        ("biết", "bít"), ("gì", "j"), ("vậy", "z"), ("mình", "mik"), ("tôi", "t"), ("bạn", "b"),
    ];

    private static readonly HashSet<BatMonTalk> Glad = [BatMonTalk.Won, BatMonTalk.WonBig, BatMonTalk.PoppedMine, BatMonTalk.Cheer, BatMonTalk.Idle, BatMonTalk.BonusMine];
    private static readonly HashSet<BatMonTalk> Sorry = [BatMonTalk.Lost, BatMonTalk.WonLittle, BatMonTalk.BonusElsewhere, BatMonTalk.PoppedElsewhere];
    private static readonly string[] Swears = [" vl", " vãi", " vcl", " vãi chưởng"];

    /// <summary>
    /// A line about <paramref name="topic"/> in <paramref name="voice"/> at <paramref name="hour"/> o'clock (Vietnam), or null when what it drew
    /// needs something the topic has not got, or is too long: the caller draws again.
    /// </summary>
    public static BatMonLine? Compose(BatMonTopic topic, BatMonVoice voice, int hour, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var patterns = topic.Talk == BatMonTalk.Idle && random.Next(100) < 30 ? AtHour(hour) : Patterns[topic.Talk];
        var pattern = patterns[random.Next(patterns.Length)];
        if ((pattern.Contains("{g}", StringComparison.Ordinal) && topic.Gate < 0) || (pattern.Contains("{h}", StringComparison.Ordinal) && topic.Other < 0)
            || (pattern.Contains("{a}", StringComparison.Ordinal) && topic.Amount < 1_000) || (pattern.Contains("{n}", StringComparison.Ordinal) && topic.Count < 2))
        {
            return null;
        }

        // One gate is called by one word through a line.
        var gate = topic.Gate < 0 ? string.Empty : Pick(Gates[topic.Gate], random);
        var other = topic.Other < 0 ? string.Empty : Pick(Gates[topic.Other], random);
        var line = pattern
            .Replace("{g}", gate, StringComparison.Ordinal)
            .Replace("{h}", other, StringComparison.Ordinal)
            .Replace("{n}", topic.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{a}", Money(topic.Amount, random), StringComparison.Ordinal);
        line = InVoice(line, topic.Talk, voice, random);
        return line.Length <= MaxLength ? new BatMonLine(line, pattern) : null;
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

    private static string Parted(long amount, long unit, string name)
    {
        var whole = amount / unit;
        var tenth = amount % unit * 10 / unit;
        return whole >= 10 || tenth == 0 ? $"{whole}{name}" : name.StartsWith(' ') ? $"{whole}{name} {tenth}" : $"{whole}{name}{tenth}";
    }

    private static string InVoice(string line, BatMonTalk talk, BatMonVoice voice, Random random)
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

        if (voice.Slang && random.Next(100) < 22 && (Glad.Contains(talk) || Sorry.Contains(talk)) && talk is not (BatMonTalk.Idle or BatMonTalk.Cheer))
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
        line.Contains(word, StringComparison.Ordinal) ? Regex.Replace(line, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])", shortForm) : line;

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
        _ => Patterns[BatMonTalk.Idle],
    };

    private static string Pick(string[] words, Random random) => words[random.Next(words.Length)];
}

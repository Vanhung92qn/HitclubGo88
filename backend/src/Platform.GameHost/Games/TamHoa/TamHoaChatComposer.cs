using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Games.TamHoa;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>What a guest of the virtual table is talking about — always something true of its own bets or of what the table shows (<see cref="TamHoaGuestChatter"/>).</summary>
internal enum TamHoaTalk
{
    /// <summary>The gate it just put chips on.</summary>
    Call,

    /// <summary>The two gates it bet.</summary>
    CallTwo,

    /// <summary>What the others are betting.</summary>
    Ask,

    /// <summary>The gate it is on, to somebody who asked.</summary>
    Answer,

    /// <summary>A gate that came in each of the last rounds.</summary>
    Hot,

    /// <summary>A gate the road has not shown for some rounds.</summary>
    Cold,

    /// <summary>Betting over, the wheel about to turn.</summary>
    Locked,

    /// <summary>The wheel turning, its gate wanted.</summary>
    Turning,

    /// <summary>It came out ahead.</summary>
    Won,

    /// <summary>It came out millions ahead.</summary>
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

/// <summary>A thing to say: its gate, another gate (1..3; 0 none), a count (rounds) and an amount, where the talk has one.</summary>
internal readonly record struct TamHoaTopic(TamHoaTalk Talk, int Gate = 0, int Other = 0, int Count = 0, long Amount = 0);

/// <summary>A line made, and the pattern it was made from: neither is said again for a while.</summary>
internal readonly record struct TamHoaLine(string Text, string Pattern);

/// <summary>
/// How a guest types, the same for good (drawn from its id): with accents or without, short forms or not, a capital first or not, the laugh and
/// the sigh it ends a line with, and whether it swears a little. Hắc Hồng's <c>HacHongVoice</c>, its own salt (CLAUDE.md §2: a copy per game).
/// </summary>
internal readonly record struct TamHoaVoice(bool Accents, bool ShortForms, bool Capital, bool Slang, string Laugh, string Sigh)
{
    /// <summary>How many of the guests ever talk, per cent: at a table most only play.</summary>
    public const int TalkersPercent = 25;

    private const ulong VoiceSalt = 0x0602_C4A7_0000_0001UL;

    private static readonly string[] Laughs = ["", "", "", " =))", " =)))", " kkk", " haha", " hihi", " :))", " 😂", " 😎", " :v"];
    private static readonly string[] Sighs = ["", "", "", " =((", " :((", " huhu", " haiz", " 😭", "...", " chán"];

    public static TamHoaVoice Of(long playerId)
    {
        var drawn = BotPresence.Mix((ulong)playerId ^ VoiceSalt);
        return new TamHoaVoice(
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
/// Words for Tam Hoa's virtual table (the owner, 2026-12-26: "chat như người gõ thật"): short, in the voice of the guest that says it. A pattern
/// is written once in full Vietnamese; the voice shortens it, drops its accents, starts it with a capital, stretches its end or puts its own laugh
/// after it — so one pattern reads as many people. It decides neither who speaks nor when, and holds no state of the game:
/// <see cref="TamHoaGuestChatter"/> asks only for what is true. Pure but for the <see cref="Random"/> it is handed. Hắc Hồng's
/// <c>HacHongChatComposer</c> with this game's own words (CLAUDE.md §2).
/// </summary>
internal static class TamHoaChatComposer
{
    /// <summary>As the players' own (<see cref="TamHoaChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TamHoaChatCommand.MaxLength;

    // The three gates (contract §1: 1 red, Ngô; 2 green, Thục; 3 blue, Ngụy) as players call them.
    private static readonly string[][] Gates = [["đỏ", "đỏ", "ngô"], ["xanh lá", "lá", "thục"], ["xanh dương", "dương", "ngụy"]];

    private static readonly Dictionary<TamHoaTalk, string[]> Patterns = new()
    {
        [TamHoaTalk.Call] =
        [
            "{g}", "{g} đi", "{g} nào", "vào {g}", "theo {g}", "ôm {g}", "{g} nhé", "làm tí {g}", "{g} ván này", "ván này {g}", "tin {g}", "{a} {g}",
            "{g} {a}", "vào {g} {a} thử", "lại {g}", "{g} tiếp", "thử {g} xem", "{g} nhẹ thôi", "một lòng với {g}", "chốt {g}", "đánh {g} đây",
            "{g} cho dễ thở", "mình {g} nhé anh em", "vẫn {g} thôi", "đổi sang {g}", "{g} phát cuối", "quất {g}", "lên {g}", "{g} về bờ nào",
            "cho {g} một cơ hội", "linh cảm {g}", "ai {g} cùng không", "{g} không về thì nghỉ", "xuống {a} {g} rồi", "nuôi {g}", "bám {g} thôi",
            "úp {a} vào {g}", "về phe {g}", "phe {g} đây", "vòng này {g}",
        ],
        [TamHoaTalk.CallTwo] =
        [
            "{g} {h}", "{g} với {h}", "rải {g} {h}", "chơi cả {g} cả {h}", "{g} chính {h} phụ", "ôm {g} lót {h}", "{g} hoặc {h}", "kẹp {g} {h}",
            "chia đôi {g} {h}", "{h} đi, {g} cũng được", "{g} to {h} nhỏ", "hai cửa {g} {h} cho chắc", "{g} {h}, bỏ cửa còn lại",
        ],
        [TamHoaTalk.Ask] =
        [
            "vào gì đây anh em", "ván này đánh gì", "cửa nào giờ", "anh em vào gì rồi", "gợi ý phát", "có ai soi được gì không", "đánh gì đây trời",
            "phân vân quá", "theo ai giờ", "ai đang có lộc cho theo với", "mọi người vào đâu thế", "chỉ cho một cửa với", "chọn hộ một cửa đi",
            "bí quá không biết vào đâu", "nay cửa nào thơm", "đỏ hay xanh giờ", "ngô thục ngụy, chọn ai đây",
        ],
        [TamHoaTalk.Answer] =
        [
            "{g} đi", "tôi {g}", "mình đang {g}", "{g} xem", "theo tôi {g}", "{g} nhé bạn", "thử {g} coi", "đang ôm {g} đây", "thấy {g} sáng nhất",
            "{g} chứ gì nữa", "vào {g} cùng cho vui",
        ],
        [TamHoaTalk.Hot] =
        [
            "{g} {n} ván liền rồi", "{g} bệt {n} rồi", "lại {g} nữa à", "{g} đang vào cầu", "{g} nóng quá", "{g} hoài vậy", "theo {g} tiếp không",
            "{g} vẫn chưa dứt", "ai bắt được {g} từ nãy chắc ấm", "{g} chưa chịu nghỉ", "cầu {g} đẹp thật", "bệt {g} kìa", "{n} ván {g} liên tiếp",
            "bẻ hay theo {g} đây",
        ],
        [TamHoaTalk.Cold] =
        [
            "{g} {n} ván chưa ra", "{n} ván không thấy {g}", "{g} lặn đâu rồi", "chờ {g} mãi", "{g} sắp về rồi đấy", "đợi {g} {n} ván rồi",
            "{g} đi vắng à", "ván này chắc {g}", "{g} trốn kỹ thật", "nuôi {g} đến ván thứ {n}", "{n} ván rồi {g} vẫn im",
        ],
        [TamHoaTalk.Locked] =
        [
            "khoá cửa rồi, chờ thôi", "quay đi", "quay nhanh cái", "vừa kịp vào {g}", "{g} nào", "cầu {g}", "nín thở", "mong {g}", "xong, giờ ngồi chờ",
            "{g} một vòng thôi", "quay nhẹ tay thôi", "lên {g} đi nào",
        ],
        [TamHoaTalk.Turning] =
        [
            "dừng ở {g} đi", "{g} {g} {g}", "kim chỉ {g} đi", "hồi hộp quá", "đừng trượt qua {g} nha", "chậm lại ở {g} đi", "bánh ơi dừng ở {g}",
            "chóng cả mặt", "quay lâu thế", "{g} ơi về với anh", "cho xin một ô {g}", "tim đập chân run", "dừng đúng chỗ đi", "đang quay mà tim muốn rớt",
        ],
        [TamHoaTalk.Won] =
        [
            "ăn {g} rồi", "{g} về rồi", "húp {a}", "+{a}", "được {a}", "ngon", "có ăn", "{g} uy tín", "biết ngay {g} mà", "đúng {g}", "nhẹ {a}",
            "về bờ được tí", "ăn rồi", "{g} chuẩn", "gỡ lại {a}", "được ván này", "cảm ơn {g}", "có {a} ăn sáng", "ngọt", "ấm rồi", "thơm",
            "trúng {g} rồi anh em", "{g} không phụ mình", "dừng đúng {g} luôn", "kim chỉ {g} chuẩn",
        ],
        [TamHoaTalk.WonBig] =
        [
            "{g} về đậm", "húp trọn {a}", "ăn đậm rồi", "về {a}", "quá đã", "{a} trong một ván", "ảo thật", "ván này đáng", "sướng quá",
            "lãi {a} rồi nghỉ thôi", "{g} đỉnh thật", "nay trúng mánh", "ôm {g} là có cửa", "{g} ăn dày",
        ],
        [TamHoaTalk.WonLittle] =
        [
            "ăn {g} mà vẫn lỗ", "có {g} mà không bõ", "ra {g} vớt vát tí", "hụt cửa chính", "ăn cửa lót", "gỡ được tí", "ăn bé mất to",
            "đặt {g} ít quá", "tiếc, đánh {g} to hơn thì ngon",
        ],
        [TamHoaTalk.Lost] =
        [
            "trượt rồi", "tạch", "lại trượt", "đen quá", "không ra cửa của mình", "{g} phản mình", "bay {a}", "mất {a} rồi", "sao lại {h}",
            "đánh {g} thì ra {h}", "cay thật", "hụt", "nghỉ một ván", "chán {g}", "xa bờ rồi", "lại {h}", "gãy", "-{a}", "đi tong {a}",
            "toàn né cửa mình", "ván sau gỡ", "bỏ {g} thì nó ra cho xem", "thôi xong", "nay không có số", "kim chạy sang {h} mất rồi",
        ],
        [TamHoaTalk.Pool] =
        [
            "hũ {a} rồi", "hũ to phết", "bao giờ nổ hũ đây", "chờ hũ", "hũ {a} chưa ai ăn à", "ngồi canh hũ", "hũ lên {a} rồi kìa",
            "ván nào cũng mong hũ", "hũ {a} thèm quá", "ăn cái hũ này đổi đời", "sao hũ mãi chưa nổ",
        ],
        [TamHoaTalk.PoppedMine] =
        [
            "nổ hũ rồi", "trúng hũ rồi anh em ơi", "có hũ rồi", "đang ôm {g} nổ hũ", "run tay quá", "hũ {g} đúng cửa mình", "không tin nổi",
            "trời ơi có hũ", "bốn đồng {g} luôn", "cuối cùng cũng có hũ", "tay còn đang run",
        ],
        [TamHoaTalk.PoppedElsewhere] =
        [
            "nổ hũ kìa", "nổ hũ {g}", "ôi nổ hũ rồi", "hũ vào {g} à", "bốn đồng {g} kìa", "sao không đánh {g} trời", "ai trúng hũ đấy",
            "nhìn người ta ăn hũ", "tiếc đứt ruột", "chúc mừng mấy ông ôm {g}", "hũ nổ mà mình không ở {g}",
        ],
        [TamHoaTalk.Cheer] =
        [
            "chúc mừng", "ghê vậy", "đỉnh", "xin vía", "mời nước đi", "nhất bạn rồi", "số hưởng", "cho theo với", "chia ít đi", "khao đi",
            "xin tí may", "ngon thế", "ghen tị thật",
        ],
        [TamHoaTalk.Idle] =
        [
            "chào cả nhà", "nay đông nhỉ", "chơi cho vui thôi", "từ từ thôi anh em", "đánh nhỏ cho lâu", "mới vào, nay sao rồi", "bàn này vui",
            "ngồi xem đã", "nghỉ tay tí", "vừa đi pha cà phê về", "nay cầu khó nhằn", "anh em nhiệt tình quá", "ngồi từ nãy giờ", "đều tay thôi",
            "hết ván này đi tắm", "vợ gọi rồi", "mạng lag quá", "ván nữa rồi nghỉ", "nói thế chứ nghỉ sao được", "ai chơi lâu chưa",
            "chơi ít thôi nhé", "đang họp mà vẫn ngó", "pin còn 5%", "nhìn bánh quay hoa cả mắt", "tam quốc mà ai cũng muốn làm vua",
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

    private static readonly HashSet<TamHoaTalk> Glad = [TamHoaTalk.Won, TamHoaTalk.WonBig, TamHoaTalk.PoppedMine, TamHoaTalk.Cheer, TamHoaTalk.Idle];
    private static readonly HashSet<TamHoaTalk> Sorry = [TamHoaTalk.Lost, TamHoaTalk.WonLittle, TamHoaTalk.PoppedElsewhere];
    private static readonly string[] Swears = [" vl", " vãi", " vcl", " vãi chưởng"];

    /// <summary>
    /// A line about <paramref name="topic"/> in <paramref name="voice"/> at <paramref name="hour"/> o'clock (Vietnam), or null when what it drew
    /// needs something the topic has not got, or is too long: the caller draws again.
    /// </summary>
    public static TamHoaLine? Compose(TamHoaTopic topic, TamHoaVoice voice, int hour, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var patterns = topic.Talk == TamHoaTalk.Idle && random.Next(100) < 30 ? AtHour(hour) : Patterns[topic.Talk];
        var pattern = patterns[random.Next(patterns.Length)];
        if ((pattern.Contains("{g}", StringComparison.Ordinal) && !Wheel.IsGate(topic.Gate))
            || (pattern.Contains("{h}", StringComparison.Ordinal) && !Wheel.IsGate(topic.Other))
            || (pattern.Contains("{a}", StringComparison.Ordinal) && topic.Amount < 1_000)
            || (pattern.Contains("{n}", StringComparison.Ordinal) && topic.Count < 2))
        {
            return null;
        }

        // One gate is called by one word through a line, and two gates in the same way: "ngô với thục", never "ngô với xanh lá".
        var called = random.Next(Gates[0].Length);
        var line = pattern
            .Replace("{g}", Name(topic.Gate, called), StringComparison.Ordinal)
            .Replace("{h}", Name(topic.Other, called), StringComparison.Ordinal)
            .Replace("{n}", topic.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{a}", Money(topic.Amount, random), StringComparison.Ordinal);
        line = InVoice(line, topic.Talk, voice, random);
        return line.Length <= MaxLength ? new TamHoaLine(line, pattern) : null;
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

    private static string Name(int gate, int called) => Wheel.IsGate(gate) ? Gates[gate - Wheel.First][called] : string.Empty;

    private static string Parted(long amount, long unit, string name)
    {
        var whole = amount / unit;
        var tenth = amount % unit * 10 / unit;
        return whole >= 10 || tenth == 0 ? $"{whole}{name}" : name.StartsWith(' ') ? $"{whole}{name} {tenth}" : $"{whole}{name}{tenth}";
    }

    private static string InVoice(string line, TamHoaTalk talk, TamHoaVoice voice, Random random)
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

        if (voice.Slang && random.Next(100) < 22 && (Glad.Contains(talk) || Sorry.Contains(talk)) && talk is not (TamHoaTalk.Idle or TamHoaTalk.Cheer))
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
        _ => Patterns[TamHoaTalk.Idle],
    };

    private static string Pick(string[] words, Random random) => words[random.Next(words.Length)];
}

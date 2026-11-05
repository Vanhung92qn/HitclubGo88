using System.Globalization;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// What a Keno guest says at the table (docs/THIET-KE-KENO.md §4.14; Roulette's composer, RouletteChatComposer): a call of the gate it just took,
/// how it did once the result is paid, an idle word — in words, or as one of the client's smileys, "Emotion_N". The words are this table's — Tài,
/// Xỉu, Chẵn, Lẻ, Rồng, Hổ, an element, a pair — seeded with the client's own suggestions (Config3995.ts:55 <c>CHAT_SUGGEST</c>), each line a few
/// pieces put together with a person's noise (casing, a stretched vowel, a tail).
/// <para>
/// It decides nothing and knows no state: <see cref="KenoBotChatter"/> asks for a call only of a gate the guest took, a win only of a guest that
/// won. So nothing here claims what a player could see is false: a call names its gate and no other, never the size of the stake; the won, lost
/// and idle words name no gate and no ball; an idle word says nothing about the board (the client's "Bú Tài lại ra Xỉu" and "Cầu bệt mệt vl" are
/// left out: they claim a result and a road). Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class KenoChatComposer
{
    /// <summary>The client's chat box takes 40 characters (ChatPopup3995.ts:38, <c>MAX_LENGTH</c>): no guest's line is longer.</summary>
    public const int MaxLength = 40;

    // The client's smileys by mood: Sprites/smiley_N.png of this bundle, the pictures of Roulette's and Sicbo's (1 worried, 2 a grin, as theirs), so
    // their moods (RouletteChatComposer). Left out: 6 (a sly look), 10 (rolling with laughter), 16 (a beaten face).
    public static readonly IReadOnlyList<int> WinEmotions = [2, 7, 9, 11, 17, 19, 23, 25];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15, 18, 21, 24, 26];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 14, 20, 27];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 8, 13, 22, 28, 29, 30];

    // The client's suggestions (Config3995.ts:55 CHAT_SUGGEST) that claim nothing, said whole: the calls only by a guest that bet, the others idle.
    internal static readonly string[] CallSuggested = ["Theo tao bảo đảm uy tín!", "Phen này anh tất tay."];
    internal static readonly string[] LostSuggested = ["Toang cmnr!", "Còn cái nịt!"];
    internal static readonly string[] IdleSuggested = ["Nổ hũ cái cho vui!", "Tôi đã lừa anh em bao giờ?"];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "thơm", "đẹp", "bi chiều lòng", "quay là ăn",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật",
        "đen vãi", "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi",
        "về đáy", "hết cứu", "xa bờ quá", "lỗ rồi", "bi lệch rồi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "toang thật sự", "cay vãi"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "theo ai giờ ae", "bi rơi hồi hộp thật", "quay nhanh nào", "hóng bi", "mua vé thôi", "ai mua vé 6 số không",
        "hóng ván này", "ngồi mãi luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật", "xin số ae",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "quay đi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];
    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // Before an idle word now and then; each reads naturally before any of them ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    // Around a gate's name: blank often, so a call is as often "Tài" as "theo Tài đê". None names an amount or a ball.
    private static readonly string[] CallOpeners = ["", "", "", "", "vào ", "theo ", "ôm ", "đánh ", "chơi ", "lên ", "xin ", "bắt "];
    private static readonly string[] CallOpenersSlang = ["phang ", "múc ", "quất ", "đập "];
    private static readonly string[] CallSuffixes =
        ["", "", "", " đê", " nào", " nha", " đi", " đi ae", " nào ae", " anh em", " chắc kèo", " ván này", " phát này", " thôi", " nhé", "!"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a call is one of the client's own suggestions (per cent).</summary>
    private const int SuggestedCallChance = 10;

    /// <summary>How often a lost or idle line is one of the client's own suggestions (per cent).</summary>
    private const int SuggestedChance = 8;

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call of gate <paramref name="gateId"/>: its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (random.Next(100) < SuggestedCallChance)
        {
            return Pick(CallSuggested, random);
        }

        var names = NamesOf(gateId);
        var opener = slang && random.Next(100) < SlangShare ? Pick(CallOpenersSlang, random) : Pick(CallOpeners, random);
        var typed = Noise(opener + Pick(names, random) + Pick(CallSuffixes, random), random);
        return typed.Length <= MaxLength ? typed : names[0];
    }

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) =>
        Said([], WonWords, WonSlang, [""], WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) =>
        Said(LostSuggested, LostWords, LostSlang, [""], LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish — never a claim about the board.</summary>
    public static string Idle(bool slang, Random random) =>
        Said(IdleSuggested, IdleWords, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s smileys, as the client sends one: "Emotion_N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return Cc30Wire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The ways players name a side gate (the first one its plain name), as the table's boxes say them.</summary>
    internal static string[] NamesOf(int gateId) => gateId switch
    {
        1 => ["Tài", "cửa Tài"],
        2 => ["Xỉu", "cửa Xỉu"],
        3 => ["205", "điểm 205"],
        4 => ["Rồng", "cửa Rồng"],
        5 => ["Hổ", "cửa Hổ"],
        6 => ["Hòa", "Rồng Hổ hòa"],
        7 => ["Trên", "cửa Trên"],
        8 => ["Dưới", "cửa Dưới"],
        9 => ["Giữa", "cửa Giữa"],
        10 => ["Chẵn", "cửa Chẵn"],
        11 => ["Lẻ", "cửa Lẻ"],
        12 => ["Kim", "cửa Kim"],
        13 => ["Mộc", "cửa Mộc"],
        14 => ["Thủy", "cửa Thủy"],
        15 => ["Hỏa", "cửa Hỏa"],
        16 => ["Thổ", "cửa Thổ"],
        17 => ["Lẻ Tài", "lẻ tài"],
        18 => ["Chẵn Tài", "chẵn tài"],
        19 => ["Lẻ Xỉu", "lẻ xỉu"],
        20 => ["Chẵn Xỉu", "chẵn xỉu"],
        _ => throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A Keno side gate is 1 to 20."),
    };

    private static string Said(string[] suggested, string[] words, string[] slangWords, string[] prefixes, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (suggested.Length > 0 && random.Next(100) < SuggestedChance)
        {
            return Pick(suggested, random);
        }

        // The words as a person types them; a tail — a laugh, a sigh, a face — as it is: ":D" never turns ":d".
        var core = slang && random.Next(100) < SlangShare ? Pick(slangWords, random) : Pick(words, random);
        var typed = Noise(Pick(prefixes, random) + core, random) + Pick(tails, random);
        return typed.Length <= MaxLength ? typed : core;
    }

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a trailing plain vowel
    // stretched now and then ("Tàiii", "nàooo").
    private static string Noise(string line, Random random)
    {
        var roll = random.Next(100);
        var cased = roll < 60 ? line
            : roll < 85 ? line.ToLower(Vietnamese)
            : roll < 93 ? char.ToUpper(line[0], Vietnamese) + line[1..]
            : line.ToUpper(Vietnamese);
        return random.Next(100) < 15 && "aeiouy".Contains(cased[^1], StringComparison.Ordinal)
            ? cased + new string(cased[^1], random.Next(2, 4))
            : cased;
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

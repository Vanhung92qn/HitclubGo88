using System.Globalization;
using Games.Xeng;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// What a Xèng guest says at the table (docs/THIET-KE-XENG.md §4.12; Roulette's composer, RouletteChatComposer): a call of the gate it just took, how it did once
/// the result is paid, an idle word — in words, or as one of the client's smileys, "Emotion_N". The words are this table's — Tài, Xỉu, the fruit, the bell, BAR,
/// the star, 777 — seeded with the client's own suggestions (Config3985.ts:58 <c>CHAT_SUGGEST</c>), each line a few pieces put together with a person's noise
/// (casing, a stretched vowel, a tail).
/// <para>
/// It decides nothing and knows no state: <see cref="XengBotChatter"/> asks for a call only of a gate the guest took, a win only of a guest that won. So nothing here
/// claims what a player could see is false: a call names its gate and no other, never the size of the stake; the won, lost and idle words name no gate and no
/// picture; an idle word says nothing about the board. Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class XengChatComposer
{
    /// <summary>
    /// The longest guest line: the length the chat popup shows its lines whole up to — it cuts a longer one to 27 characters and "..." (ChatPopup3985.ts:195
    /// <c>limittedStr</c> 30, :490) — and the client's own suggestions are never longer (Config3985.ts:58).
    /// </summary>
    public const int MaxLength = 30;

    // The client's smileys by mood: Xèng's chat plays cc30's shared set (R3985L.scene smileySpine → prefabs/emoji/Smiley-0NN → cc-common/cc30-lobby-999/data/
    // clientData4/smiley/N), the same faces under the same numbers as Roulette's and Sicbo's smiley_N pictures (12 the red angry face, 2 the grin in both), so their
    // moods (RouletteChatComposer). Win: a grin, laughs, a dance, sunglasses, money eyes. Loss: sad, in tears, red with anger, sick, worried. Thinking: anxious,
    // doubtful, a hand on the chin. Idle: a heart, sleepy, a wave, a cheeky face, shy.
    public static readonly IReadOnlyList<int> WinEmotions = [2, 7, 9, 11, 17, 19, 23, 25];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15, 18, 21, 24, 26];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 14, 20, 27];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 8, 13, 22, 28, 29, 30];

    // The client's suggestions (Config3985.ts:58 CHAT_SUGGEST), said whole: those that call a gate only by a guest on it, the near miss only by one that lost.
    internal static readonly string[] BigSuggested = ["Vô Tài chắc, tin anh đi."];
    internal static readonly string[] SmallSuggested = ["Xỉu up, Xỉu down."];
    internal static readonly string[] BarSuggested = ["Ai đi BAR với tao không."];
    internal static readonly string[] OrangeSuggested = ["All in vô trái Cam ae."];
    internal static readonly string[] StarSuggested = ["Đặt ngôi sao, đời bớt lao đao."];
    internal static readonly string[] LostSuggested = ["Đệt, mém xíu ăn đậm rồi."];
    internal static readonly string[] IdleSuggested = ["Thua ở đâu, gấp đôi ở đó.", "Nổ hũ giùm cái đi!"];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "đèn đẹp", "thơm", "đẹp", "chạy là ăn",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật",
        "đen vãi", "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi",
        "về đáy", "hết cứu", "xa bờ quá", "lỗ rồi", "đèn lệch rồi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "toang thật sự", "cay vãi"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "cầu khó đoán ghê", "theo ai giờ ae", "đèn chạy hồi hộp thật", "chạy nhanh nào", "hóng đèn",
        "chạy từ từ thôi", "hóng ván này", "ngồi mãi luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "nay Tài không ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "chạy đi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // Before an idle word now and then; each reads naturally before any of them ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    // Around a gate's name: blank often, so a call is as often "Tài" as "theo Tài đê". None names an amount or a picture of the ring.
    private static readonly string[] CallOpeners = ["", "", "", "", "vào ", "theo ", "ôm ", "đánh ", "chơi ", "lên ", "xin ", "bắt "];
    private static readonly string[] CallOpenersSlang = ["phang ", "múc ", "quất ", "đập "];
    private static readonly string[] CallSuffixes =
        ["", "", "", " đê", " nào", " nha", " đi", " đi ae", " nào ae", " anh em", " chắc kèo", " ván này", " phát này", " thôi", " nhé", "!"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a call is one of the client's own suggestions, when its gate has one (per cent).</summary>
    private const int SuggestedCallChance = 15;

    /// <summary>How often a won, lost or idle line is one of the client's own suggestions (per cent).</summary>
    private const int SuggestedChance = 8;

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call of gate <paramref name="gateId"/>: its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        string[] suggested = (Gate)gateId switch
        {
            Gate.Big => BigSuggested,
            Gate.Small => SmallSuggested,
            Gate.Bar => BarSuggested,
            Gate.Orange => OrangeSuggested,
            Gate.Star => StarSuggested,
            _ => [],
        };
        if (suggested.Length > 0 && random.Next(100) < SuggestedCallChance)
        {
            return Pick(suggested, random);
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

    /// <summary>The ways players name a gate (the first one its plain name, as HistoryWords.XengGate), as the table's boxes and the rules pages say them.</summary>
    internal static string[] NamesOf(int gateId) => (Gate)gateId switch
    {
        Gate.Big => ["Tài", "cửa Tài"],
        Gate.Small => ["Xỉu", "cửa Xỉu"],
        Gate.Mango => ["Xoài", "cửa Xoài"],
        Gate.Watermelon => ["Dưa hấu", "Dưa"],
        Gate.Apple => ["Táo", "cửa Táo"],
        Gate.Orange => ["Cam", "trái Cam"],
        Gate.Bell => ["Chuông", "cửa Chuông"],
        Gate.Bar => ["BAR", "cửa BAR"],
        Gate.Star => ["Ngôi sao", "Sao"],
        Gate.TripleSeven => ["777", "ba bảy"],
        _ => throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "Not a gate of Xèng."),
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

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a trailing plain vowel stretched now and
    // then ("Tàiii" never: only a plain vowel; "nàooo").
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

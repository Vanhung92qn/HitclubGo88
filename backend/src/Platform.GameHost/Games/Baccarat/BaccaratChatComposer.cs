using System.Globalization;
using Games.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// What a Baccarat guest says at the table (docs/THIET-KE-BACCARAT.md §4.12; Sicbo's composer, SicboChatComposer): a call of
/// the gate it just took, how it did once the result is paid, an idle word — in words, or as one of the client's smileys,
/// "Emotion_N" (ChatPopup3971.ts:531). The words are Kim Tài's — Con, Cái, Hoà, Con đôi, Cái đôi — seeded with the client's
/// own suggestions (Config3971.ts:77 <c>CHAT_SUGGEST</c>), each line a few pieces put together with a person's noise
/// (casing, a stretched vowel, a tail).
/// <para>
/// It decides nothing and knows no state: <see cref="BaccaratBotChatter"/> asks for a call only of a gate the guest took, a
/// win only of a guest that won. So nothing here claims what a player could see is false: a call names its gate and no
/// other, never the size of the stake; the won, lost and idle words name no gate and no card; an idle word says nothing
/// about the board. Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class BaccaratChatComposer
{
    /// <summary>The client's chat box takes 40 characters (ChatPopup3971.ts:39, <c>MAX_LENGTH</c>): no guest's line is longer.</summary>
    public const int MaxLength = 40;

    // The client's smileys by mood, read off their pictures: the table's smileySprites[N - 1] is
    // cc30-bacc-kimtai-3971/revamp-040823/UIAssets/3971_AssetPack/Emoji/smiley_N.png (R3971L.scene), the same pictures as the
    // lobby's that Sicbo's table shows, in the same order — so Sicbo's moods (SicboChatComposer). Win: a grin, laughs, a dance,
    // sunglasses, money eyes. Loss: sad, in tears, red with anger, sick, worried. Thinking: anxious, doubtful, a hand on the
    // chin. Idle: a heart, sleepy, a wave, a cheeky face, shy. Left out: 6 (a sly look), 10 (rolling with laughter), 16 (a
    // beaten face).
    public static readonly IReadOnlyList<int> WinEmotions = [2, 7, 9, 11, 17, 19, 23, 25];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15, 18, 21, 24, 26];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 14, 20, 27];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 8, 13, 22, 28, 29, 30];

    // The client's suggestions (Config3971.ts:77 CHAT_SUGGEST), said whole: those that call a gate only by a guest on it.
    internal static readonly string[] PlayerSuggested = ["Con chứ gì nữa các huynh đệ."];
    internal static readonly string[] BankerSuggested = ["Tụ Cái đó, đặt theo huynh nè!"];
    internal static readonly string[] TieSuggested = ["Ván này không Hoà t cùi!"];
    internal static readonly string[] PairSuggested = ["Đôi phát nào nàng ơi!"];
    internal static readonly string[] WonSuggested = ["Phê~, cược phát là ăn ngay!", "Baccarat thiên hạ vô địch đây!"];
    internal static readonly string[] LostSuggested = ["Lệch thế éo nào được!"];
    internal static readonly string[] IdleSuggested = ["Xả láng đi anh em, sợ mẹ gì!", "Luộc sạch ngân lượng thằng ad."];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "đỏ quá", "thơm", "đẹp", "nặn là ăn",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật",
        "đen vãi", "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi",
        "về đáy", "hết cứu", "xa bờ quá", "lỗ rồi", "nặn mãi vẫn tạch",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "toang thật sự", "cay vãi"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "cầu khó đoán ghê", "theo ai giờ ae", "nặn bài hồi hộp thật", "chia bài nhanh nào", "hóng lật bài",
        "nặn từ từ thôi", "hóng ván này", "ngồi mãi luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "nay đỏ không ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "lật bài đi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // Before an idle word now and then; each reads naturally before any of them ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    // Around a gate's name: blank often, so a call is as often "Cái" as "theo Cái đê". None names an amount or a number.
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

    /// <summary>A call of gate <paramref name="gateId"/> (1–5): its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var gate = Gates.Of(gateId);
        var suggested = gate switch
        {
            Gate.Player => PlayerSuggested,
            Gate.Banker => BankerSuggested,
            Gate.Tie => TieSuggested,
            _ => PairSuggested,
        };
        if (random.Next(100) < SuggestedCallChance)
        {
            return Pick(suggested, random);
        }

        var names = NamesOf(gate);
        var opener = slang && random.Next(100) < SlangShare ? Pick(CallOpenersSlang, random) : Pick(CallOpeners, random);
        var typed = Noise(opener + Pick(names, random) + Pick(CallSuffixes, random), random);
        return typed.Length <= MaxLength ? typed : names[0];
    }

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) =>
        Said(WonSuggested, WonWords, WonSlang, [""], WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) =>
        Said(LostSuggested, LostWords, LostSlang, [""], LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish — never a claim about the board.</summary>
    public static string Idle(bool slang, Random random) =>
        Said(IdleSuggested, IdleWords, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s smileys, as the client sends one: "Emotion_N" (ChatPopup3971.ts:531, 802).</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return Cc30Wire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The ways players name a gate (the first one its plain name), as the table's boxes say them.</summary>
    internal static string[] NamesOf(Gate gate) => gate switch
    {
        Gate.Player => ["Con", "cửa Con"],
        Gate.Banker => ["Cái", "cửa Cái"],
        Gate.Tie => ["Hoà", "cửa Hoà"],
        Gate.PlayerPair => ["Con đôi", "đôi Con"],
        Gate.BankerPair => ["Cái đôi", "đôi Cái"],
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate."),
    };

    private static string Said(string[] suggested, string[] words, string[] slangWords, string[] prefixes, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (random.Next(100) < SuggestedChance)
        {
            return Pick(suggested, random);
        }

        // The words as a person types them; a tail — a laugh, a sigh, a face — as it is: ":D" never turns ":d".
        var core = slang && random.Next(100) < SlangShare ? Pick(slangWords, random) : Pick(words, random);
        var typed = Noise(Pick(prefixes, random) + core, random) + Pick(tails, random);
        return typed.Length <= MaxLength ? typed : core;
    }

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a
    // trailing plain vowel stretched now and then ("Cáiii", "nàooo").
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

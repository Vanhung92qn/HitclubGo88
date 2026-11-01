using System.Globalization;
using Games.Roulette;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// What a Roulette guest says at the table (docs/THIET-KE-ROULETTE.md §4.14; Sicbo's composer, SicboChatComposer): a call of
/// the gate it just took, how it did once the result is paid, an idle word — in words, or as one of the client's smileys,
/// "Emotion_N". The words are this table's — Đỏ, Đen, Chẵn, Lẻ, a number, a dozen — seeded with the client's own suggestions
/// (Config3959.ts:89 <c>CHAT_SUGGEST</c>), each line a few pieces put together with a person's noise
/// (casing, a stretched vowel, a tail).
/// <para>
/// It decides nothing and knows no state: <see cref="RouletteBotChatter"/> asks for a call only of a gate the guest took, a
/// win only of a guest that won. So nothing here claims what a player could see is false: a call names its gate and no
/// other, never the size of the stake; the won, lost and idle words name no gate and no number; an idle word says nothing
/// about the board. Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class RouletteChatComposer
{
    /// <summary>The client's chat box takes 40 characters (ChatPopup3959.ts:39, <c>MAX_LENGTH</c>): no guest's line is longer.</summary>
    public const int MaxLength = 40;

    // The client's smileys by mood, read off their pictures: resources/Anim/Emoji/smiley_N.png of this bundle, the same 30 pictures as Sicbo's and Kim Tài's, so their moods
    // (SicboChatComposer). Win: a grin, laughs, a dance, sunglasses, money eyes. Loss: sad, in tears, red with anger, sick, worried. Thinking: anxious, doubtful, a hand on the chin.
    // Idle: a heart, sleepy, a wave, a cheeky face, shy. Left out: 6 (a sly look), 10 (rolling with laughter), 16 (a beaten face).
    public static readonly IReadOnlyList<int> WinEmotions = [2, 7, 9, 11, 17, 19, 23, 25];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15, 18, 21, 24, 26];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 14, 20, 27];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 8, 13, 22, 28, 29, 30];

    // The client's suggestions (Config3959.ts:89 CHAT_SUGGEST), said whole: those that call a gate only by a guest on it. "Jackpot về!" is said once the table has a jackpot to say it of.
    internal static readonly string[] RedSuggested = ["Theo tao thì đỏ, cãi tao thì đen"];
    internal static readonly string[] BlackSuggested = ["Cược đen đê, đỏ gì đỏ mãi"];
    internal static readonly string[] ZeroSuggested = ["Cược 0 mà húp!"];
    internal static readonly string[] IdleSuggested =
        ["Thần tài phát lộc đêee!", "Nhắm số Hot là thắng, tin t.", "Ván này về Cold, thề", "Xin số uy tín tao chơi tới bến luôn"];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "vào số rồi", "thơm", "đẹp", "quay là ăn",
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
        "cầu khó đoán ghê", "theo ai giờ ae", "bi lăn hồi hộp thật", "quay nhanh nào", "hóng bi",
        "lăn từ từ thôi", "hóng ván này", "ngồi mãi luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "nay đỏ không ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "quay đi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // Before an idle word now and then; each reads naturally before any of them ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    // Around a gate's name: blank often, so a call is as often "Đỏ" as "theo Đỏ đê". None names an amount or a number.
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
        string[] suggested = gateId switch
        {
            155 => RedSuggested,
            156 => BlackSuggested,
            1 => ZeroSuggested,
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
        Said([], LostWords, LostSlang, [""], LostTails, slang, random);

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

    /// <summary>The ways players name a gate (the first one its plain name), as the table's boxes say them.</summary>
    internal static string[] NamesOf(int gateId)
    {
        var gate = Gates.Of(gateId);
        var numbers = string.Join('-', gate.Numbers);
        return gate.Group switch
        {
            GateGroup.Straight => [numbers, "số " + numbers],
            GateGroup.Split => ["đôi " + numbers, numbers],
            GateGroup.Street => ["hàng " + numbers, numbers],
            GateGroup.Corner => ["góc " + numbers, numbers],
            GateGroup.Line => ["2 hàng " + numbers, numbers],
            _ => gateId switch
            {
                149 => ["cột 1", "cột đầu"],
                150 => ["cột 2", "cột giữa"],
                151 => ["cột 3", "cột cuối"],
                152 => ["tá 1", "tá đầu"],
                153 => ["tá 2", "tá giữa"],
                154 => ["tá 3", "tá cuối"],
                155 => ["Đỏ", "cửa Đỏ"],
                156 => ["Đen", "cửa Đen"],
                157 => ["Lẻ", "cửa Lẻ"],
                158 => ["Chẵn", "cửa Chẵn"],
                159 => ["Nhỏ", "1-18"],
                160 => ["Lớn", "19-36"],
                _ => throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "Not a gate."),
            },
        };
    }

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

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a
    // trailing plain vowel stretched now and then ("Đỏooo", "nàooo").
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

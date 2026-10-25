using System.Globalization;
using Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// What a Sicbo bot says at the table (bot chat, owner 2026-10-13): a call of the gate it just took, how it did once the
/// result is paid, an idle word — in words, or as one of the client's smileys, "Emotion_N" (ChatPopup3979.ts:446-451). The
/// words are Sicbo's — Tài, Xỉu, Chẵn, Lẻ, Đôi, Bão, Bộ ba, Cặp, mặt, Tổng, Thiềm Thừ — seeded with the client's own
/// suggestions (Config3979.ts:66 <c>CHAT_SUGGEST</c>), each line a few pieces put together with a person's noise (casing, a
/// stretched vowel, a tail), as Tài Xỉu's composer does with its own words (TaiXiuChatComposer), whose pools speak of
/// Tài Xỉu's things (its refunds, its streak calls).
/// <para>
/// It decides nothing and knows no state: <see cref="SicboBotChatter"/> asks for a call only of a gate the bot took, a win
/// only of a bot that won. So nothing here claims what a player could see is false: a call names its gate and no other,
/// never the size of the stake; the won, lost and idle words name no gate; an idle word says nothing about the board.
/// Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class SicboChatComposer
{
    /// <summary>The client's chat box takes 40 characters (ChatPopup3979.ts:38, <c>MAX_LENGTH</c>): no bot line is longer.</summary>
    public const int MaxLength = 40;

    // The client's smileys by mood, read off their pictures: the table's smileySprites[N - 1] is
    // cc-common/cc30-lobby-999/data/clientData4/Emoji/smiley_N.png, its smileySpines[N - 1] clientData4/smiley/N.json
    // (R3979L.scene). Win: a grin, laughs, a dance, sunglasses, money eyes. Loss: sad, in tears, red with anger, sick, worried.
    // Thinking: anxious, doubtful, a hand on the chin. Idle: a heart, sleepy, a wave, a cheeky face, shy. Left out: 6 (a sly
    // look), 10 (rolling with laughter), 16 (a beaten face).
    public static readonly IReadOnlyList<int> WinEmotions = [2, 7, 9, 11, 17, 19, 23, 25];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15, 18, 21, 24, 26];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 14, 20, 27];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 8, 13, 22, 28, 29, 30];

    // The client's suggestions (Config3979.ts:66 CHAT_SUGGEST), said whole: those that call a gate only by a bot on it.
    internal static readonly string[] TaiSuggested = ["Tài đê anh em. Tài đêêê.", "ĐM ván này về Tài nha."];
    internal static readonly string[] XiuSuggested = ["Không Xỉu tao làm con tụi bây.", "Có thằng nào Xỉu với tao không?"];
    internal static readonly string[] AnyTripleSuggested = ["Cho em xin Bão 1 ván."];
    internal static readonly string[] WonSuggested = ["Thời của anh tới rồi!", "Anh phán như thần."];
    internal static readonly string[] LostSuggested = ["Mẹ, xuống xác là banh xác."];
    internal static readonly string[] IdleSuggested = ["Cầu như … cái cầu tiêu."];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn dày", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ăn nhẹ nhàng", "ez", "ngon lành",
        "gỡ lại rồi", "lên tiền", "đỏ quá", "thơm", "đẹp",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật",
        "đen vãi", "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi",
        "về đáy", "hết cứu", "xa bờ quá", "lỗ rồi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "toang thật sự", "cay vãi"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "cầu khó đoán ghê", "soi cầu cái", "theo ai giờ ae", "hóng Thiềm Thừ", "Thiềm Thừ ơi ghé đi", "mong Thiềm Thừ ghé",
        "lắc nhanh nào", "hóng bát này", "ngồi hoài luôn", "lai rai thôi", "đánh đều tay thôi", "ai chỉ cầu với", "căng thật",
        "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae", "nay đỏ không ae", "chơi cho vui thôi", "ai còn thức ko",
        "alo", "alo ae", "ae ơi", "hello ae", "hóng", "666", "=))", "kkk", ":D", "<3", "vào đi ae", "lắc đi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // Before an idle word now and then; each reads naturally before any of them ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    // Around a gate's name: blank often, so a call is as often "Tài" as "vào Tài đê". None names an amount or a number.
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

    /// <summary>A call of gate <paramref name="gateId"/> (1–52): its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var gate = Gates.Of(gateId);
        var suggested = gate.Kind switch
        {
            GateKind.Tai => TaiSuggested,
            GateKind.Xiu => XiuSuggested,
            GateKind.AnyTriple => AnyTripleSuggested,
            _ => [],
        };
        if (suggested.Length > 0 && random.Next(100) < SuggestedCallChance)
        {
            return Pick(suggested, random);
        }

        var names = NamesOf(gate);
        var opener = slang && random.Next(100) < SlangShare ? Pick(CallOpenersSlang, random) : Pick(CallOpeners, random);
        var typed = Noise(opener + Pick(names, random) + Pick(CallSuffixes, random), random);
        return typed.Length <= MaxLength ? typed : names[0];
    }

    /// <summary>Words of a bot that won the round.</summary>
    public static string Won(bool slang, Random random) =>
        Said(WonSuggested, WonWords, WonSlang, [""], WonTails, slang, random);

    /// <summary>Words of a bot that lost the round.</summary>
    public static string Lost(bool slang, Random random) =>
        Said(LostSuggested, LostWords, LostSlang, [""], LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish — never a claim about the board.</summary>
    public static string Idle(bool slang, Random random) =>
        Said(IdleSuggested, IdleWords, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s smileys, as the client sends one: "Emotion_N" (ChatPopup3979.ts:446-451).</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return SicboWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The ways players name a gate (the first one its plain name): Đôi 5, Bão 6 or Bộ ba 6, Cặp 1-2, mặt 4 or con 4,
    /// Tổng 11 or 11 điểm. A triple's face is said right after "Bão"; any triple is "Bão" with no face after it.
    /// </summary>
    internal static string[] NamesOf(Gate gate) => gate.Kind switch
    {
        GateKind.Tai => ["Tài"],
        GateKind.Xiu => ["Xỉu"],
        GateKind.Even => ["Chẵn"],
        GateKind.Odd => ["Lẻ"],
        GateKind.SpecificDouble => [Name("Đôi {0}", gate.Face)],
        GateKind.AnyTriple => ["Bão", "Bão bất kỳ"],
        GateKind.SpecificTriple => [Name("Bão {0}", gate.Face), Name("Bộ ba {0}", gate.Face)],
        GateKind.TwoDiceCombination => [Name("Cặp {0}-{1}", gate.Face, gate.OtherFace), Name("cặp {0} {1}", gate.Face, gate.OtherFace)],
        GateKind.SingleFace => [Name("mặt {0}", gate.Face), Name("con {0}", gate.Face)],
        GateKind.Total => [Name("Tổng {0}", gate.Total), Name("{0} điểm", gate.Total)],
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate.Kind, "Not a gate kind."),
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
    // trailing plain vowel stretched now and then ("Tàiii", "nàooo").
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

    private static string Name(string format, params object[] numbers) => string.Format(CultureInfo.InvariantCulture, format, numbers);

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

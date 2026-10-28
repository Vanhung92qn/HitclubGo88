using System.Globalization;
using Games.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What a guest of Rồng Hổ's virtual table says (bot chat, owner Q3 2026-10-28: as Lộc Thú's): a call of the gate it just put
/// the most on, how it did once the round is paid, an idle word — in words, or as one of the client's emotions, which its chat
/// popup sends as the emotion's node name, "emo_1" to "emo_16" (RongHoUserChatTextItem.ts:62-65). The words are Rồng Hổ's —
/// Rồng, Hổ, Hòa, the colours, the cards — each line a few pieces put together with a person's noise (casing, a stretched
/// vowel, a tail), as Bầu Cua's composer does with its own words.
/// <para>
/// It decides nothing and knows no state: <see cref="RongHoBotChatter"/> asks for a call only of a gate the guest took, a win
/// only of a guest that won. A call names its gate and never the size of the stake; the won, lost and idle words name no gate;
/// no line speaks of a jackpot.
/// </para>
/// <para>
/// Every line is one the client takes and shows as a player's: no longer than its chat box (<see cref="RongHoChatVoice.MaxLength"/>,
/// the EditBox's 65), no word longer than <see cref="MaxWordLength"/>, and no emoji of two UTF-16 units — the client's chat box
/// strips them (RHChatItem.ts:83-100): the faces here are typed ones.
/// </para>
/// </summary>
internal static class RongHoChatComposer
{
    /// <summary>The longest word a line carries (as Bầu Cua's: a bubble refuses longer ones), in UTF-16 units.</summary>
    public const int MaxWordLength = 10;

    /// <summary>An emotion as the client sends one: emo_1 to emo_16 (RongHoUserChatTextItem.ts:62-65).</summary>
    public const string EmotionPrefix = "emo_";

    // The emotions by mood, as Bầu Cua's composer reads the shared base emotions (assumed the same sixteen pictures; the
    // Rồng Hổ prefab names its nodes emo_1..emo_16 alike).
    public static readonly IReadOnlyList<int> WinEmotions = [7, 8, 9, 11];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 6];
    public static readonly IReadOnlyList<int> IdleEmotions = [2, 4, 13];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ngon lành", "gỡ lại rồi", "lên tiền",
        "đỏ quá", "thơm", "đẹp", "về rồi", "nay ăn lẩu", "ăn no rồi", "bài đẹp", "lật chuẩn", "lá này ngon",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật", "đen vãi",
        "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi", "về đáy",
        "hết cứu", "xa bờ quá", "lỗ rồi", "xịt rồi", "bài xấu quá", "lật gì kì vậy", "thiếu một nút",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "cay vãi", "toang vl"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "lật bài đi", "lật nhanh nào", "hóng ván này", "ván này sao ae", "ngồi hoài luôn", "lai rai thôi", "đánh đều tay thôi",
        "căng thật", "nay máu phết", "ván này căng", "xin vía ae", "nay đỏ không ae", "chơi cho vui thôi", "chúc ae may mắn",
        "tối nay vui ghê", "ai còn thức ko", "soi cầu đi ae", "cầu đẹp ghê", "alo", "alo ae", "ae ơi", "hello ae", "vào đi ae",
        "hóng", "666", "=))", "kkk", "<3",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    // A tail as it is typed, after the words: a laugh, a sigh, a typed face.
    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi", " :))"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^", " ;)"];

    // Before an idle word now and then; each reads naturally before any of them ("ê lật bài đi", "chà căng thật").
    internal static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    private static readonly string[] NoPrefix = [""];

    // A call: the gate's name ({0}) the ways players put it. None names an amount or a number.
    private static readonly string[] CallForms =
    [
        "{0}", "{0}", "{0}", "{0}!", "{0} đi", "{0} đi", "{0} ơi", "{0} nào", "{0} nha", "{0} đê", "{0} đi ae", "{0} nào ae",
        "{0} thôi ae", "{0} chắc kèo", "{0} chắc luôn", "{0} ván này", "{0} phát này", "{0} về đi", "{0} ra đi",
        "vào {0}", "vào {0} đi", "theo {0}", "theo {0} nha", "ôm {0}", "đánh {0}", "chơi {0} thôi", "lên {0}",
        "xin {0}", "xin {0} ván này", "bắt {0}", "về {0} đi", "tin {0}", "đặt {0} thôi", "ván này {0}",
    ];

    private static readonly string[] CallFormsSlang = ["phang {0}", "múc {0} đi", "quất {0}", "đập {0} ae", "táng {0}", "{0} đi đm"];

    private static readonly string[] AnyGateCalls = ["Anh em cứ theo tôi ;)", "theo cầu thôi ae"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a call names no gate, "Anh em cứ theo tôi" (per cent).</summary>
    private const int AnyGateCallChance = 4;

    /// <summary>How often a call chants the gate's plain name, "Rồng Rồng Rồng" (per cent).</summary>
    private const int ChantChance = 8;

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call of gate <paramref name="gateId"/> (1–7): its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var names = NamesOf(Gates.Of(gateId));
        if (random.Next(100) < AnyGateCallChance)
        {
            return Pick(AnyGateCalls, random);
        }

        if (random.Next(100) < ChantChance)
        {
            return Noise(string.Join(' ', Enumerable.Repeat(names[0], random.Next(2, 4))), random);
        }

        var form = slang && random.Next(100) < SlangShare ? Pick(CallFormsSlang, random) : Pick(CallForms, random);
        return Noise(string.Format(CultureInfo.InvariantCulture, form, Pick(names, random)), random);
    }

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) => Said(WonWords, WonSlang, NoPrefix, WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) => Said(LostWords, LostSlang, NoPrefix, LostTails, slang, random);

    /// <summary>An idle word of <paramref name="words"/>: a greeting, a laugh, a wish — never a claim about the table.</summary>
    public static string Idle(IReadOnlyList<string> words, bool slang, Random random) =>
        Said(words, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: "emo_N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The ways players name a gate, its plain name first.</summary>
    internal static string[] NamesOf(Gate gate) => gate switch
    {
        Gate.Dragon => ["Rồng", "con rồng", "cửa rồng"],
        Gate.Tiger => ["Hổ", "con hổ", "cửa hổ"],
        Gate.Tie => ["Hòa", "cửa hòa"],
        Gate.DragonBlack => ["Rồng đen"],
        Gate.TigerBlack => ["Hổ đen"],
        Gate.DragonRed => ["Rồng đỏ"],
        Gate.TigerRed => ["Hổ đỏ"],
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate."),
    };

    private static string Said(IReadOnlyList<string> words, string[] slangWords, string[] prefixes, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var core = slang && random.Next(100) < SlangShare ? Pick(slangWords, random) : Pick(words, random);
        return Noise(Pick(prefixes, random) + core, random) + Pick(tails, random);
    }

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a
    // trailing plain vowel stretched now and then ("điii") — two or three more letters, still a word the client takes.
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

    private static string Pick(IReadOnlyList<string> pool, Random random) => pool[random.Next(pool.Count)];
}

/// <summary>What Rồng Hổ's guests may say: the longest line its chat box takes (the EditBox's 65), and its idle words.</summary>
internal sealed record RongHoChatVoice(int MaxLength, IReadOnlyList<string> IdleWords)
{
    /// <summary>The game's voice: 65 characters (RongHoUserChatPopup's EditBox _maxLength), the composer's idle words.</summary>
    public static RongHoChatVoice Production { get; } = new(65, RongHoChatComposer.IdleWords);
}

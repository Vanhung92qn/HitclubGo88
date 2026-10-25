using System.Globalization;
using Games.BauCua;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What a guest of a Bầu Cua virtual table says (bot chat, owner 2026-10-15; the classic game's as Lộc Thú's, 2026-10-16): a
/// call of the animal it just put the most on, how it did once the round is paid, an idle word — in words, or as one of the
/// client's emotions, which its chat popup sends as the emotion's node name, "emo_N" (Lộc Thú: BauCuaUserChatTextItem.ts:63-69;
/// classic: BetGameUserChatTextItem.ts:57-59). The words are Bầu Cua's — Nai, Bầu, Gà, Cá, Cua, Tôm, the bowl, the shake —
/// seeded with the client's own quick lines (each version's prefab_baucua: the chat popup's <c>text</c>, the same twelve), each
/// line a few pieces put together with a person's noise (casing, a stretched vowel, a tail), as Sicbo's composer does with its
/// own words (<see cref="Sicbo.SicboChatComposer"/>). What differs between the versions — the longest line a chat box takes,
/// the idle words that name a version — is the version's <see cref="BauCuaChatVoice"/>.
/// <para>
/// It decides nothing and knows no state: <see cref="BauCuaBotChatter"/> asks for a call only of an animal the guest took, a
/// win only of a guest that won. So nothing here claims what a player could see is false: a call names its animal — the
/// client's "Nuôi cá hay gà" asks between two — and never the size of the stake; the won, lost and idle words name no
/// animal; no line speaks of a jackpot, which Bầu Cua does not have (owner Q3).
/// </para>
/// <para>
/// Every line is one the client takes and shows as a player's: one line of text that shows
/// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), no longer than the version's chat box takes
/// (<see cref="BauCuaChatVoice.MaxLength"/>), no word longer than <see cref="MaxWordLength"/>, and no underscore but an
/// emotion's — a line with "e_" in it is shown as an emotion (Lộc Thú: BauCuaController.ts:1066-1070; classic:
/// BauCuaFullScreenGameView.ts:314-320).
/// </para>
/// </summary>
internal static class BauCuaChatComposer
{
    /// <summary>
    /// The longest word the clients take: Lộc Thú's chat popup sends no line with a longer one (BauCuaUserChatPopup.ts:80-88),
    /// and both clients' bubble shows "Không được chat quá dài!" in place of such a line (base BubbleChat.ts:94-99). A word is
    /// what lies between two spaces, in UTF-16 units, as JavaScript counts it.
    /// </summary>
    public const int MaxWordLength = 10;

    /// <summary>
    /// An emotion as the clients send one: its node's name, emo_1 to emo_16 (the children of each prefab_baucua's
    /// emotion_node), which a bubble plays as that emotion (BubbleChat.ts:100-103).
    /// </summary>
    public const string EmotionPrefix = "emo_";

    // The clients' emotions by mood, read off their pictures (baucualocthu/data/spines/emoticons/N.json, emo_N's skeleton in
    // Lộc Thú's prefab_baucua; the classic's, base-emotions/N.json, are the same files byte for byte, 1 to 16). Win: laughing out loud, a big grin, a dance, laughing to tears. Loss: sad and shrinking, in tears, red
    // with anger, sick under an ice pack. Thinking: anxious and sweating, a doubtful look aside. Idle: a tongue out, a kiss and
    // a heart, a wave. Left out: 10 (rolling with laughter, as Sicbo leaves its own out), 14 (slapped, bleeding), 16 (drooling,
    // a nosebleed).
    public static readonly IReadOnlyList<int> WinEmotions = [7, 8, 9, 11];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 6];
    public static readonly IReadOnlyList<int> IdleEmotions = [2, 4, 13];

    // The clients' quick lines (each prefab_baucua's chat popup text, the same twelve), said whole: one that names an
    // animal only by a guest on it — "Nuôi cá hay gà" by one on the fish or the rooster —, "Anh em cứ theo tôi" by any guest
    // that just bet. Left out: "Trúng không trượt phát nào 😎" (not one gate missed: a guest's net does not tell), and the
    // two of the jackpot, "Nhắm mắt đưa tay ăn ngay cái hũ 🤑" and "Đặt 1 phát nổ hũ luôn 🤑".
    internal static readonly string[] DeerSuggested = ["Thịt nai ăn ngon phết 🤑", "Hủ tiếu Nai không bao giờ sai 🤑"];
    internal static readonly string[] RoosterSuggested = ["Lên nóc nhà là bắt con gà 😆", "Nuôi cá hay gà anh em? 🤔"];
    internal static readonly string[] FishSuggested = ["Câu cá anh em ơi 😆", "Nuôi cá hay gà anh em? 🤔"];
    internal static readonly string[] ShrimpSuggested = ["Tổ tôm sao bằng nổ Tôm! 😆"];
    internal static readonly string[] AnyAnimalSuggested = ["Anh em cứ theo tôi 😉"];
    internal static readonly string[] WonSuggested = ["Dễ ăn vl 😀"];
    internal static readonly string[] LostSuggested = ["Còn thở là còn gỡ 😤"];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ngon lành", "gỡ lại rồi", "lên tiền",
        "đỏ quá", "thơm", "đẹp", "nổ rồi", "về rồi", "nay ăn lẩu", "có tiền ăn lẩu", "ăn no rồi", "mở bát đẹp", "lắc chuẩn",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật", "đen vãi",
        "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi", "về đáy",
        "hết cứu", "xa bờ quá", "lỗ rồi", "xịt rồi", "nay nhịn đói", "bát này đen", "lắc gì kì vậy",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "cay vãi", "toang vl"];

    /// <summary>The family's idle words; two name Lộc Thú, which another version leaves out (<see cref="BauCuaChatVoice.Without"/>).</summary>
    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "lắc đi", "lắc nhanh nào", "lắc mạnh lên", "hóng bát này", "mở bát đi", "bát này sao ae", "ngồi hoài luôn",
        "lai rai thôi", "đánh đều tay thôi", "căng thật", "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae",
        "nay đỏ không ae", "chơi cho vui thôi", "chúc ae may mắn", "tối nay vui ghê", "ai còn thức ko", "hóng Lộc Thú",
        "Lộc Thú ơi", "alo", "alo ae", "ae ơi", "hello ae", "vào đi ae", "hóng", "666", "=))", "kkk", "<3",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "đm", "căng vl", "hóng vl"];

    // A tail as it is typed, after the words: a laugh, a sigh, a face — the faces those of the client's own quick lines.
    internal static readonly string[] WonTails =
        ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " yeah", " ^^", " ae ơi", " 😀", " 😆", " 🤑", " 😎"];

    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =((", " ...", " chán", " 😤"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^", " 😉", " 😆"];

    // Before an idle word now and then; each reads naturally before any of them ("ê lắc đi", "chà căng thật").
    internal static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "chà ", "ơ ", "mà "];

    private static readonly string[] NoPrefix = [""];

    // A call: the animal's name ({0}) the ways players put it. None names an amount or a number.
    private static readonly string[] CallForms =
    [
        "{0}", "{0}", "{0}", "{0}!", "{0} đi", "{0} đi", "{0} ơi", "{0} nào", "{0} nha", "{0} đê", "{0} đi ae", "{0} nào ae",
        "{0} đi anh em", "{0} thôi ae", "{0} chắc kèo", "{0} chắc luôn", "{0} ván này", "{0} phát này", "{0} về đi", "{0} ra đi",
        "vào {0}", "vào {0} đi", "vào {0} nào ae", "theo {0}", "theo {0} nha", "ôm {0}", "đánh {0}", "chơi {0} thôi", "lên {0}",
        "xin {0}", "xin {0} ván này", "bắt {0}", "ra {0} đi", "ra {0} đi anh em", "về {0} đi", "nổ {0} đi", "tin {0}",
        "đặt {0} thôi", "ván này {0}",
    ];

    private static readonly string[] CallFormsSlang = ["phang {0}", "múc {0} đi", "quất {0}", "đập {0} ae", "táng {0}", "{0} đi đm"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a call is the client's "Anh em cứ theo tôi", which names no animal (per cent).</summary>
    private const int AnyAnimalCallChance = 4;

    /// <summary>How often a call is one of the client's own quick lines of its animal, when it has one (per cent).</summary>
    private const int SuggestedCallChance = 15;

    /// <summary>How often a call chants the animal's plain name, "Cua Cua Cua" (per cent).</summary>
    private const int ChantChance = 8;

    /// <summary>How often a won or lost line is the client's own quick line (per cent).</summary>
    private const int SuggestedChance = 8;

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call of gate <paramref name="gateId"/> (0–5): its animal's name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var animal = Gates.Of(gateId);
        var roll = random.Next(100);
        if (roll < AnyAnimalCallChance)
        {
            return Pick(AnyAnimalSuggested, random);
        }

        var suggested = SuggestedCallsOf(animal);
        if (suggested.Length > 0 && roll < AnyAnimalCallChance + SuggestedCallChance)
        {
            return Pick(suggested, random);
        }

        var names = NamesOf(animal);
        if (random.Next(100) < ChantChance)
        {
            return Noise(string.Join(' ', Enumerable.Repeat(names[0], random.Next(2, 4))), random);
        }

        var form = slang && random.Next(100) < SlangShare ? Pick(CallFormsSlang, random) : Pick(CallForms, random);
        return Noise(string.Format(CultureInfo.InvariantCulture, form, Pick(names, random)), random);
    }

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) =>
        Said(WonSuggested, WonWords, WonSlang, NoPrefix, WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) =>
        Said(LostSuggested, LostWords, LostSlang, NoPrefix, LostTails, slang, random);

    /// <summary>An idle word of the version's <paramref name="words"/>: a greeting, a laugh, a wish — never a claim about the table.</summary>
    public static string Idle(IReadOnlyList<string> words, bool slang, Random random) =>
        Said([], words, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: "emo_N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The ways players name an animal, its plain name first: Nai or con nai, Bầu or quả bầu, Gà or con gà, ….</summary>
    internal static string[] NamesOf(Animal animal) => animal switch
    {
        Animal.Deer => ["Nai", "con nai"],
        Animal.Gourd => ["Bầu", "quả bầu"],
        Animal.Rooster => ["Gà", "con gà"],
        Animal.Fish => ["Cá", "con cá"],
        Animal.Crab => ["Cua", "con cua"],
        Animal.Shrimp => ["Tôm", "con tôm"],
        _ => throw new ArgumentOutOfRangeException(nameof(animal), animal, "Not an animal."),
    };

    /// <summary>The client's quick lines that call <paramref name="animal"/>: none for the gourd and the crab.</summary>
    private static string[] SuggestedCallsOf(Animal animal) => animal switch
    {
        Animal.Deer => DeerSuggested,
        Animal.Rooster => RoosterSuggested,
        Animal.Fish => FishSuggested,
        Animal.Shrimp => ShrimpSuggested,
        _ => [],
    };

    private static string Said(string[] suggested, IReadOnlyList<string> words, string[] slangWords, string[] prefixes, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (suggested.Length > 0 && random.Next(100) < SuggestedChance)
        {
            return Pick(suggested, random);
        }

        // The words as a person types them; a tail — a laugh, a sigh, a face — as it is: ":D" never turns ":d".
        var core = slang && random.Next(100) < SlangShare ? Pick(slangWords, random) : Pick(words, random);
        return Noise(Pick(prefixes, random) + core, random) + Pick(tails, random);
    }

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a
    // trailing plain vowel stretched now and then ("Cuaaa", "điii") — two or three more letters, still a word the client takes.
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

/// <summary>
/// What one version's guests may say beyond the family's words (<see cref="BauCuaChatComposer"/>): the longest line its client's
/// chat box takes — Lộc Thú's 200, the classic's 150 —, and its idle words: the family's, less those that name another version.
/// </summary>
internal sealed record BauCuaChatVoice(int MaxLength, IReadOnlyList<string> IdleWords)
{
    /// <summary>The family's idle words but those that name <paramref name="version"/>: a version's guests never name another.</summary>
    public static IReadOnlyList<string> Without(string version) =>
        [.. BauCuaChatComposer.IdleWords.Where(word => !word.Contains(version, StringComparison.OrdinalIgnoreCase))];
}

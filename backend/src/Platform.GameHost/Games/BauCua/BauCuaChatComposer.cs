using System.Collections.Frozen;
using System.Globalization;
using Games.BauCua;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// The words a guest of a Bầu Cua table says (bot chat, owner 2026-10-15), for every version whose guests talk: a call of the animal
/// it just put the most on, how it did once the round is paid, an idle word — or one of the client's emotions, which its chat popup
/// sends as <c>:1</c> … <c>:12</c>. The words are Bầu Cua's — Nai, Bầu, Gà, Cá, Cua, Tôm, the bowl, the shake —, each line a few pieces
/// put together with a person's noise (casing, a stretched vowel, a tail). None is one of the client's own quick lines (the owner,
/// 2026-12-26: "bot chat như người gõ thật"). The generation-B table's guests say them in their own hand, with what its soi cầu shows
/// (<see cref="BauCuaGuestLines"/>); the Live table's take them as they are (Live/BauCuaLiveChatComposer).
/// <para>
/// It decides nothing and knows no state: a call is asked only of an animal the guest took, a win only of a guest that won. So nothing
/// here claims what a player could see is false: a call names its animal and never the size of the stake; the won, lost and idle words
/// name no animal; no line speaks of a jackpot, which not every version has.
/// </para>
/// <para>
/// Every line is one the clients take and show as a player's: one line of text that shows (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>),
/// no longer than the version's chat box takes (<see cref="BauCuaChatVoice.MaxLength"/>), no word longer than <see cref="MaxWordLength"/>.
/// </para>
/// </summary>
internal static class BauCuaChatComposer
{
    /// <summary>
    /// The longest word of a line here, a word being what lies between two spaces, in UTF-16 units: the Live page drops a line with a
    /// longer one than its own (BauCuaLiveChatComposer.MostWordLength), and no Vietnamese word is this long.
    /// </summary>
    public const int MaxWordLength = 10;

    /// <summary>
    /// An emotion as the generation-B client sends one: its popup's own code, <c>:1</c> … <c>:12</c> (ChatInGamePopupBauCua.prefab,
    /// <c>ChatEmoItem.onClickThis</c>), which every page plays over the writer's seat (GameController.ts:1132-1142).
    /// </summary>
    public const string EmotionPrefix = ":";

    // The client's emotions by mood, by their faces (Spines/Emotion: the animation N the room plays for ":N"), as Xóc Đĩa 2009's: 6, 11 and
    // 12 grin, 8 grins slyly, 9 wears dark glasses and a cigar; 1 pleads, 10 cries; 3 and 4 frown, 5 zips its mouth; 2 laughs
    // embarrassed, 7 is smug.
    public static readonly IReadOnlyList<int> WinEmotions = [6, 8, 9, 11, 12];
    public static readonly IReadOnlyList<int> LossEmotions = [1, 5, 10];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [3, 4, 7];
    public static readonly IReadOnlyList<int> IdleEmotions = [2, 6, 7, 12];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt", "về bờ", "vào tiền rồi", "ăn đẹp", "lãi rồi", "có ăn", "chuẩn", "đúng kèo",
        "biết ngay mà", "phán chuẩn", "ăn tiếp thôi", "húp", "quá dễ", "trúng rồi", "ngon lành", "gỡ lại rồi", "lên tiền",
        "đỏ quá", "thơm", "đẹp", "nổ rồi", "về rồi", "nay ăn lẩu", "có tiền ăn lẩu", "ăn no rồi", "mở bát đẹp", "lắc chuẩn",
        "may quá", "hên quá", "ấm rồi", "sướng", "phê", "đã bảo mà", "thấy chưa", "bảo rồi ko nghe", "tay thơm quá", "xin thêm bát nữa",
        "thế chứ", "ez", "bát đẹp", "mãi mới được ván", "tiền cơm có rồi", "tiền về", "gỡ được tí", "suýt thì đổi con",
        "ko uổng công chờ", "nay có lộc", "cuối cùng cũng về",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "ăn đậm vl", "húp trọn", "đỉnh vl", "bú đẹp", "ngon vãi", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "gãy rồi", "đen quá", "lại thua", "mất rồi", "hụt rồi", "sai kèo", "cay thật", "đen vãi",
        "trượt rồi", "bay màu", "thôi xong", "cay", "đen thôi", "gần ăn", "lại hụt", "mất tiền", "nghỉ thôi", "về đáy",
        "hết cứu", "xa bờ quá", "lỗ rồi", "xịt rồi", "nay nhịn đói", "bát này đen", "lắc gì kì vậy",
        "chán", "chán chả buồn nói", "sai bét", "đánh đâu trượt đấy", "nghỉ tay tí", "gỡ ván sau", "đổi con là ra", "bỏ thì ra theo thì trượt",
        "ra gì kỳ vậy", "ôi trời", "trời ơi", "đau ví", "ko có vía rồi", "tay đen thật", "bát này lạ thế", "suýt nữa", "lại nộp học phí",
        "mất toi", "chưa ván nào ăn", "theo hoài ko ra",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "thua đm", "cay vl", "tạch cmnr", "cay vãi", "toang vl"];

    /// <summary>The family's idle words; two name Lộc Thú, which another version leaves out (<see cref="BauCuaChatVoice.Without"/>).</summary>
    internal static readonly string[] IdleWords =
    [
        "chào mọi người", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "vui là chính",
        "lắc đi", "lắc nhanh nào", "lắc mạnh lên", "hóng bát này", "mở bát đi", "bát này sao ae", "ngồi hoài luôn",
        "lai rai thôi", "đánh đều tay thôi", "căng thật", "nay máu phết", "ván này căng", "ae ván này sao", "xin vía ae",
        "nay đỏ không ae", "chơi cho vui thôi", "chúc ae may mắn", "tối nay vui ghê", "ai còn thức ko", "hóng Lộc Thú",
        "Lộc Thú ơi", "alo", "alo ae", "ae ơi", "hello ae", "vào đi ae", "hóng", "666", "=))", "kkk", "<3",
        "có ai ko", "đông vui phết", "nay khó đoán", "soi mãi ko ra", "đánh nhỏ thôi", "chậm mà chắc", "từ từ gỡ", "ngồi hóng tí", "xem đã",
        "bỏ ván này", "ván này xem thôi", "ai soi giỏi chỉ với", "ae đánh con gì đấy", "theo ai giờ", "có cao thủ nào ko", "xin tí vía",
        "cho mượn vía tí", "mạng lag quá", "lag ko ae", "run tay", "nghiện trò này mất", "thua thì nghỉ", "vợ gọi rồi", "ai mời ly trà đá",
        "ngồi đây từ nãy", "mở nhanh lên", "lắc kỹ vào", "đại gia đâu hết rồi", "bác trên đánh ghê thế", "mấy ông vào to thế", "tí nghỉ",
        "thêm ván nữa rồi nghỉ", "đang tính bỏ mà", "mới vào ae ơi", "ae cho hỏi tí", "con nào đẹp ae", "đánh con nào giờ", "ko dám vào luôn",
        "đánh theo cảm tính thôi", "yên cho người ta soi", "nhạc hay phết", "lú luôn rồi", "như chơi tết ấy nhỉ",
        "giống hội làng ghê", "ai dẫn kèo đi", "rải đều cho lành", "đánh hai con thôi", "lắc gì lâu thế",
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
        "đặt {0} thôi", "ván này {0}", "{0} nhẹ", "{0} lấy vía", "{0} xem sao", "{0} ai theo ko", "{0} có ai ko", "{0} về bờ",
        "{0} tiếp", "thử {0} phát", "làm tí {0}", "tay này {0} nhé", "linh cảm {0}", "tin {0} lần nữa", "nuôi {0}", "nuôi {0} tới khi ra",
        "kết {0}", "kiểu gì cũng {0}", "ko {0} thì nghỉ", "canh {0} nãy giờ", "đợi mỗi {0}", "{0} mà ko ra thì chịu", "mọi người theo {0} đi",
        "ai {0} cùng ko", "dồn {0}", "nghe mùi {0}", "lại {0}", "cho xin {0}",
    ];

    private static readonly string[] CallFormsSlang = ["phang {0}", "múc {0} đi", "quất {0}", "đập {0} ae", "táng {0}", "{0} đi đm"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a call chants the animal's plain name, "Cua Cua Cua" (per cent).</summary>
    private const int ChantChance = 8;

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call of gate <paramref name="gateId"/> (0–5): its animal's name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var names = NamesOf(Gates.Of(gateId));
        if (random.Next(100) < ChantChance)
        {
            return Noise(string.Join(' ', Enumerable.Repeat(names[0], random.Next(2, 4))), random);
        }

        var form = slang && random.Next(100) < SlangShare ? Pick(CallFormsSlang, random) : Pick(CallForms, random);
        return Noise(string.Format(CultureInfo.InvariantCulture, form, Pick(names, random)), random);
    }

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) =>
        Said(WonWords, WonSlang, NoPrefix, WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) =>
        Said(LostWords, LostSlang, NoPrefix, LostTails, slang, random);

    /// <summary>An idle word of the version's <paramref name="words"/>: a greeting, a laugh, a wish — never a claim about the table.</summary>
    public static string Idle(IReadOnlyList<string> words, bool slang, Random random) =>
        Said(words, IdleSlang, IdlePrefixes, IdleTails, slang, random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: ":N".</summary>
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

    private static string Said(IReadOnlyList<string> words, string[] slangWords, string[] prefixes, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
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
/// chat box takes, and its idle words: the family's, less those that name another version.
/// </summary>
internal sealed record BauCuaChatVoice(int MaxLength, IReadOnlyList<string> IdleWords)
{
    private readonly FrozenSet<string> _clientKeys = FrozenSet<string>.Empty;

    /// <summary>
    /// The quick lines of the version's own chat popup, which a guest never says — whatever its marks and case
    /// (<see cref="ChatHand.KeyOf"/>): a real player types, a bot would click (the owner, 2026-12-26).
    /// </summary>
    public IReadOnlyList<string> ClientLines
    {
        get;
        init
        {
            field = value;
            _clientKeys = value.Select(ChatHand.KeyOf).ToFrozenSet(StringComparer.Ordinal);
        }
    } = [];

    /// <summary>Whether <paramref name="line"/> is one of <see cref="ClientLines"/>.</summary>
    public bool IsClientLine(string line) => _clientKeys.Contains(ChatHand.KeyOf(line));

    /// <summary>The family's idle words but those that name <paramref name="version"/>: a version's guests never name another.</summary>
    public static IReadOnlyList<string> Without(string version) =>
        [.. BauCuaChatComposer.IdleWords.Where(word => !word.Contains(version, StringComparison.OrdinalIgnoreCase))];
}

using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using Games.XocDia;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// What a guest of 2009's house rooms says, composed as a person types it (the owner, 2026-12-26: never the client's sample lines) — a
/// form for what just happened to it, filled with its gate, then written in the guest's own hand (<see cref="Hand"/>): with or without
/// Vietnamese marks, shortened (r, ko, dc, j…), a letter slipped, a vowel stretched, a laugh or a sigh at the end. Its emotions are the
/// client's, sent as its popup sends them: <c>:1</c> … <c>:12</c> (ChatInGamePopup.prefab: <c>ChatEmoItem.onClickThis</c>; shown over the
/// seat by GameController.ts:1134-1142).
/// <para>
/// It decides nothing and claims nothing the room did not show: a call names the gate the guest just clicked, a won or a lost line one it
/// won or lost on, a line of the soi cầu only what the soi cầu shows (<see cref="XocDiaRoad"/>), a line of the hũ only where the room shows
/// one. No line is one of the client's quick lines (<see cref="IsClientLine"/>). Pure: the random source is given.
/// </para>
/// </summary>
internal static class XocDiaSevenGatesChatComposer
{
    /// <summary>The client's emotions a player clicks: <c>:1</c> … <c>:12</c>.</summary>
    public const int EmotionCount = 12;

    /// <summary>The longest line a guest says: short, as a line typed between two bets is.</summary>
    public const int MostLength = 45;

    // The draws a line gets to fit before the guest says nothing.
    private const int Attempts = 8;

    // The emotions by mood, by their faces (Spines/Emotion: the animation N the room plays for ":N"): 6, 11 and 12 grin, 8 grins slyly, 9
    // wears dark glasses and a cigar; 1 pleads, 10 cries; 3 and 4 frown, 5 zips its mouth; 2 laughs embarrassed, 7 is smug.

    public static IReadOnlyList<int> WinEmotions { get; } = [6, 8, 9, 11, 12];

    public static IReadOnlyList<int> LossEmotions { get; } = [1, 10, 5];

    public static IReadOnlyList<int> ThinkingEmotions { get; } = [3, 4, 7];

    public static IReadOnlyList<int> IdleEmotions { get; } = [2, 6, 7, 12];

    /// <summary>The client's quick lines, as its chat popup lists them in a room with a jackpot (XocDiaController.ts:1463-1465): never a guest's.</summary>
    private static readonly FrozenSet<string> ClientLines = new[]
    {
        "Tất tay nào anh em!", "Bạc đỏ muốn thua cũng khó", "Má! Bẻ cầu lại thua đau thật", "Ăn thông nhé bà con. Toàn chuẩn vị",
        "Cầu này khó quá. Đánh chậm lại nhé ae!", "Đặt chẵn ra lẻ, đặt lẻ ra chẵn. Đời quá đen",
        "Tới cầu của tôi rồi nhé. Các ông theo tôi kiếm tiền", "Đm cầu ảo vãi", "Xin 1 tay chuẩn vị nào anh em", "Chẵn đi ae", "Lẻ đi ae",
        "Gãy phát này đau quá", "Thôi rồi Lẻ ơi!", "Chẵn ơi, em ở đâu!", "1 ván thành vô sản luôn, đậu xanh !!!", "Moá lại sập cầu",
        "Thời tới khó cản", "Đỏ rồi ae ơi", "Hũ ơi em ở đâu ?", "Mày chạy đâu cho thoát Hũ ơi",
    }.Select(KeyOf).ToFrozenSet(StringComparer.Ordinal);

    // {0}: the gate the guest just clicked.
    private static readonly string[] CallForms =
    [
        "{0}", "{0}", "{0} nhé", "{0} nha", "{0} nào", "{0} thôi", "{0} đi", "{0} phát", "{0} tay này", "{0} tiếp", "{0} nhẹ", "{0} cho máu",
        "{0} lấy vía", "{0} xem sao", "{0} chắc luôn", "{0} 100%", "{0} ai theo ko", "{0} có ai ko", "{0} về bờ", "{0} cái coi", "{0} đê ae",
        "vào {0}", "vào {0} đây", "theo {0}", "theo {0} thôi", "ôm {0}", "múc {0}", "đánh {0}", "chơi {0}", "bắt {0}", "kết {0}", "vote {0}",
        "lại {0}", "thử {0} phát", "làm tí {0}", "ván này {0}", "bát này {0}", "tay này {0} nhé", "linh cảm {0}", "tin {0} lần nữa",
        "cho xin {0}", "xin con {0}", "cắm {0}", "dồn {0}", "nghe mùi {0}", "kiểu gì cũng {0}", "chắc {0} rồi", "ko {0} thì nghỉ", "canh {0} nãy giờ",
        "đợi mỗi {0}", "{0} mà ko ra thì chịu", "nhắm mắt đánh {0}", "cả nhà theo {0} đi", "ai {0} cùng ko",
    ];

    // The guest's call of the side the soi cầu runs on, and of the side it does not ({1}: the one it runs on).
    private static readonly string[] RideForms =
        ["bệt {0} cứ theo", "đang bệt {0} mà", "ôm bệt {0}", "đu {0} tiếp", "còn {0} nữa", "{0} chưa gãy đâu", "{0} nữa là đẹp", "bệt thì cứ {0} thôi", "cứ {0} mà táng"];

    private static readonly string[] BendForms =
        ["bẻ {0}", "bẻ cầu đây {0}", "{1} mãi rồi {0} đi", "bệt {1} dài quá bẻ thôi", "phải ra {0} rồi chứ", "{0} bẻ phát xem", "đến lúc {0} rồi", "bẻ {0} ai theo"];

    private static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon luôn", "về bờ", "lãi rồi", "có ăn", "đẹp", "đẹp quá", "chuẩn", "quá chuẩn", "ngọt", "ngọt luôn", "húp", "húp trọn",
        "vào tiền", "lên tiền rồi", "gỡ được tí", "may quá", "hên quá", "biết ngay", "đã bảo mà", "thấy chưa", "bảo rồi ko nghe", "ấm rồi",
        "sướng", "phê", "cảm ơn nhà cái", "xin thêm bát nữa", "tay thơm quá", "ăn thêm phát nữa", "suýt thì đổi cửa", "thế chứ", "ez", "bát đẹp",
        "mãi mới được ván", "ăn rồi ae ơi", "tiền cơm có rồi", "tiền về",
    ];

    // {0}: a gate the round paid the guest on.
    private static readonly string[] WonOnForms =
    [
        "ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon", "{0} chuẩn bài", "đã bảo {0} mà", "cảm ơn {0}", "yêu {0}",
        "{0} cứu tôi", "{0} ko trượt", "{0} thật kìa", "{0} rồi nhé",
    ];

    private static readonly string[] WonFourForms = ["{0} nổ rồi", "{0} 1 ăn 15", "ối {0} thật kìa", "trúng {0} phê thật", "{0} về đúng lúc", "{0} mơ à"];

    private static readonly string[] WonSlang = ["ngon vl", "ngon vãi", "đậm vl", "húp vl", "ăn dày vãi", "dễ vl", "phê vl", "sướng vãi", "ngon vcl", "đỉnh vl"];

    private static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kk", " haha", " :))", " hihi", " ^^", " yeah", " 😁", " 😎", " 🤑"];

    private static readonly string[] LostWords =
    [
        "toang", "toang rồi", "tạch", "cay", "cay thật", "đen", "đen quá", "đen thế", "lại thua", "mất rồi", "hụt", "hụt rồi", "xịt", "bay màu",
        "thôi xong", "trượt", "lại trượt", "chán", "chán chả buồn nói", "sai bét", "đánh đâu trượt đấy", "nghỉ tay cái", "gỡ ván sau", "đổi cửa là ra",
        "bỏ thì ra theo thì trượt", "ra gì kỳ vậy", "ôi trời", "trời ơi", "đau ví", "ko có vía rồi", "hết cứu", "tay đen thật", "bát này lạ thế",
        "gần ăn rồi", "suýt nữa", "lại nộp học phí",
    ];

    // {0}: a gate the round took the guest's money on.
    private static readonly string[] LostOnForms =
    [
        "{0} ơi là {0}", "tin {0} mà toang", "{0} phản rồi", "{0} đâu rồi", "theo {0} là tạch", "lỡ {0}", "ko ra {0} à", "{0} chạy đâu mất",
        "mất niềm tin vào {0}", "bỏ {0} thôi", "{0} hại tôi", "thua vì {0}",
    ];

    private static readonly string[] LostSlang = ["cay vl", "đen vl", "dm cay", "toang vl", "tạch mẹ rồi", "ảo vl", "đen vãi", "vãi thật", "clgt", "dm hụt", "ảo ma vcl"];

    private static readonly string[] LostTails = ["", "", "", "", " huhu", " hic", " :(", " :((", " haizz", " T_T", " =((", " ...", " nản", " 😭", " 🥲"];

    // The soi cầu, said only when it shows it. {0}: the side it is on; {1}: the other; {2}: how many rounds.
    private static readonly string[] StreakForms =
    [
        "bệt {0} {2} tay rồi", "{0} bệt kìa", "bệt {0} dài phết", "{0} mãi thế", "{0} {2} bát liền", "cầu {0} đẹp", "{0} chưa chịu gãy", "ai bẻ {0} đi",
        "bệt {0} cứ ôm thôi", "{2} {0} liền luôn", "bệt {0} ai theo ko", "đang bệt {0} đó", "{0} hoài vậy", "bao giờ mới ra {1}",
    ];

    // {0}: the side that broke it; {1}: the side that ran {2} rounds.
    private static readonly string[] BrokenForms =
    [
        "gãy {1} rồi", "bệt {1} gãy rồi", "thế là hết bệt {1}", "{0} bẻ rồi", "đang {1} tự nhiên {0}", "ai còn ôm {1} ko", "bẻ cầu gắt thế", "{2} {1} rồi mới ra {0}",
        "cầu gãy rồi", "gãy đúng lúc ghê",
    ];

    private static readonly string[] JumpForms =
        ["cầu 1 1 kìa", "nhảy 1 1 đều phết", "cầu nhảy rồi", "1 1 dễ đánh", "đảo liên tục luôn", "cứ ngược lại mà đánh", "cầu đảo đều ghê", "1 1 ai bắt được ko"];

    // {0}: 4 Đỏ or 4 Trắng, the bowl just opened.
    private static readonly string[] FourForms = ["vừa ra {0} kìa", "{0} hiện hình rồi", "ai dính {0} ko", "ra {0} rồi à", "{0} mà ko ai ăn", "lại {0} nữa ko ae"];

    private static readonly string[] JackpotForms =
    [
        "hũ to phết", "hũ béo quá", "nổ hũ đi", "hũ nổ phát cho ấm", "bao giờ nổ hũ đây", "nuôi hũ hoài", "canh hũ thôi", "dính hũ phát là nghỉ",
        "phượng ơi nổ đi", "đợi phượng bay", "hũ này về tay ai đây", "mơ trúng hũ", "ngồi đây vì cái hũ", "thèm hũ quá", "ai ăn hũ bao giờ chưa",
        "hũ ơi về với anh", "nổ hũ chia đều ae", "hũ vẫn đang tăng", "nhìn hũ mà thèm", "hũ nổ cửa nào đây", "có ai săn hũ ko",
    ];

    // Small talk that claims neither the soi cầu, nor the hour, nor anybody's luck: what a guest says of itself or of the room, which may
    // open on a sigh and end on a laugh...
    private static readonly string[] IdleForms =
    [
        "đông vui phết", "nay cầu khó đoán", "soi mãi ko ra", "đánh nhỏ thôi", "chậm mà chắc", "ngồi hóng tí", "bỏ ván này", "ván này xem thôi", "mạng lag quá",
        "bát này căng", "hồi hộp", "run tay", "nghiện cái này mất", "chơi vui thôi", "hết tiền ăn luôn", "vợ gọi rồi", "ngồi đây từ nãy", "đông thế",
        "bác trên đánh ghê thế", "mấy ông vào to thế", "chơi hoài chưa về", "thêm ván nữa rồi nghỉ", "ko dám vào luôn", "đánh theo cảm tính thôi",
        "nhạc hay phết", "nhìn cầu mà lú", "lú luôn rồi",
    ];

    // ... and what it says to the others — a greeting, a question, a plea —, said as it is.
    private static readonly string[] IdleSaidForms =
    [
        "chào ae", "hi cả nhà", "alo alo", "alo có ai ko", "từ từ gỡ", "hóng", "xem đã", "ai soi cầu giỏi chỉ với", "ae đánh gì đấy", "theo ai giờ",
        "có cao thủ nào ko", "xin vía", "xin tí vía", "cho mượn vía cái", "lag ko ae", "thua thì nghỉ", "ai mời ly trà đá", "mở bát đi", "mở nhanh lên",
        "lắc kỹ vào", "lắc mạnh lên", "phòng này đông nhỉ", "đại gia đâu hết rồi", "tí nghỉ", "ai hướng dẫn với", "mới vào ae ơi", "ae cho hỏi tí",
        "cửa nào đẹp ae", "đánh cửa nào giờ", "tập trung nào", "yên cho người ta soi", "đánh đều tay thôi", "=))", "???", "...",
    ];

    private static readonly string[] IdleSlang = ["căng vl", "khó vãi", "lag vl", "máu vl", "đông vãi", "cầu gì kỳ vcl", "hóng vl", "run vl", "lú vl", "nản vl"];

    private static readonly string[] IdleHeads = ["", "", "", "", "", "", "", "", "ui ", "ôi ", "haiz ", "trời "];

    private static readonly string[] IdleTails = ["", "", "", "", "", "", " =))", " :))", " hehe", " kk", " :v", " ^^", " haha", " 😂"];

    // How a player shortens a word, by the word: one of its short forms, any.
    private static readonly FrozenDictionary<string, string[]> Short = new Dictionary<string, string[]>
    {
        ["rồi"] = ["r", "r", "rùi", "ròi"],
        ["ko"] = ["k", "hok", "khum"],
        ["được"] = ["dc", "đc"],
        ["gì"] = ["j"],
        ["quá"] = ["qá", "wá"],
        ["luôn"] = ["lun"],
        ["thôi"] = ["thui"],
        ["đi"] = ["đê"],
        ["tiếp"] = ["típ"],
        ["giờ"] = ["h"],
        ["cũng"] = ["cg"],
        ["biết"] = ["bít"],
        ["người"] = ["ng"],
        ["này"] = ["nì", "nài"],
        ["với"] = ["vs"],
        ["vậy"] = ["z", "v"],
        ["thế"] = ["thía"],
        ["trời"] = ["chời"],
        ["chẵn"] = ["c", "chẵn", "chẵn"],
        ["lẻ"] = ["l", "lẻ", "lẻ"],
        ["trắng"] = ["trắng", "trg"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>A gate in a word players type for it.</summary>
    private static string[] WordsOf(Gate gate) => gate switch
    {
        Gate.Even => ["chẵn"],
        Gate.Odd => ["lẻ"],
        Gate.FourRed => ["4 đỏ", "4 đỏ", "tứ đỏ", "đỏ hết"],
        Gate.FourWhite => ["4 trắng", "4 trắng", "tứ trắng", "trắng hết"],
        Gate.ThreeRed => ["3 đỏ", "3 đỏ", "3 đỏ 1 trắng"],
        Gate.ThreeWhite => ["3 trắng", "3 trắng", "3 trắng 1 đỏ"],
        Gate.DoublePair => ["sấp đôi", "sấp đôi", "2 2", "2 đỏ 2 trắng"],
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not one of the seven gates."),
    };

    /// <summary>A guest's call of the gate it just clicked, with the run or against it when the soi cầu runs; null when none fits.</summary>
    public static string? Call(long guestId, Gate gate, XocDiaRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Written(guestId, random, _ =>
        {
            var word = Pick(WordsOf(gate), random);
            var runs = road.Streak >= XocDiaRoad.LeastBroken && random.Next(100) < 45;
            var forms = runs && gate == road.Side ? RideForms : runs && gate == road.Other ? BendForms : CallForms;
            return Fill(Pick(forms, random), word, road.Side is { } side ? Pick(WordsOf(side), random) : string.Empty);
        });
    }

    /// <summary>Words of a guest the round paid, <paramref name="on"/> the gate that paid it the most stake.</summary>
    public static string? Won(long guestId, Gate on, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Written(guestId, random, hand =>
        {
            var words = hand.Slang && random.Next(100) < 40 ? Pick(WonSlang, random)
                : random.Next(100) >= 40 ? Pick(WonWords, random)
                : Fill(Pick(on is Gate.FourRed or Gate.FourWhite ? WonFourForms : WonOnForms, random), Pick(WordsOf(on), random));
            return words + Pick(WonTails, random);
        });
    }

    /// <summary>Words of a guest the round took money from, <paramref name="on"/> the gate it lost the most on.</summary>
    public static string? Lost(long guestId, Gate on, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Written(guestId, random, hand =>
        {
            var words = hand.Slang && random.Next(100) < 40 ? Pick(LostSlang, random)
                : random.Next(100) >= 35 ? Pick(LostWords, random)
                : Fill(Pick(LostOnForms, random), Pick(WordsOf(on), random));
            return words + Pick(LostTails, random);
        });
    }

    /// <summary>
    /// A guest's idle line: of the soi cầu when it shows something, of the hũ where the room shows one (<paramref name="jackpotShown"/>),
    /// otherwise small talk.
    /// </summary>
    public static string? Idle(long guestId, XocDiaRoad road, bool jackpotShown, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Written(guestId, random, hand =>
        {
            if (random.Next(100) < 40 && OfRoad(road, random) is { } read)
            {
                return read;
            }

            if (jackpotShown && random.Next(100) < 25)
            {
                return Pick(JackpotForms, random) + Pick(IdleTails, random);
            }

            return hand.Slang && random.Next(100) < 25 ? Pick(IdleSlang, random)
                : random.Next(IdleForms.Length + IdleSaidForms.Length) < IdleSaidForms.Length ? Pick(IdleSaidForms, random)
                : Pick(IdleHeads, random) + Pick(IdleForms, random) + Pick(IdleTails, random);
        });
    }

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: <c>:N</c>.</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return ":" + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A line's words alone — no marks, no case, nothing but letters and digits —, so that "Chẵn đi ae!" and "chan di ae" are one line; a
    /// line without any ("=))") is itself.
    /// </summary>
    public static string KeyOf(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var key = string.Concat(Bare(line).Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return key.Length > 0 ? key : line;
    }

    /// <summary>Whether <paramref name="line"/> is one of the client's quick lines, whatever its marks and case.</summary>
    public static bool IsClientLine(string line) => ClientLines.Contains(KeyOf(line));

    // What the soi cầu shows, or null when it shows nothing worth a word.
    private static string? OfRoad(XocDiaRoad road, Random random)
    {
        if (road is not { Side: { } side, Other: { } other })
        {
            return null;
        }

        var (forms, count) = road switch
        {
            { Four: not null } when random.Next(2) == 0 => (FourForms, 0),
            { Streak: >= XocDiaRoad.LeastStreak } => (StreakForms, road.Streak),
            { Broken: >= XocDiaRoad.LeastBroken } => (BrokenForms, road.Broken),
            { Jumps: true } => (JumpForms, 0),
            _ => (null, 0),
        };
        return forms is null
            ? null
            : Fill(Pick(forms, random), Pick(WordsOf(ReferenceEquals(forms, FourForms) ? road.Four!.Value : side), random), Pick(WordsOf(other), random), count);
    }

    // A line drawn until it fits and is none of the client's, in the guest's hand; null when none did.
    private static string? Written(long guestId, Random random, Func<Hand, string> draw)
    {
        var hand = Hand.Of(guestId);
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var line = hand.Write(draw(hand), random);
            if (line.Length is > 0 and <= MostLength && !IsClientLine(line))
            {
                return line;
            }
        }

        return null;
    }

    private static string Fill(string form, params object[] words) => string.Format(CultureInfo.InvariantCulture, form, words);

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];

    // The line without Vietnamese marks, as typed without a Vietnamese keyboard.
    private static string Bare(string line)
    {
        var bare = new StringBuilder(line.Length);
        foreach (var character in line.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                bare.Append(character switch { 'đ' => 'd', 'Đ' => 'D', _ => character });
            }
        }

        return bare.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// How one guest types, by its id and so always the same: without Vietnamese marks, shortening its words, slipping a letter, using slang,
    /// beginning with a capital as a phone does.
    /// </summary>
    private readonly record struct Hand(bool NoMarks, bool Shortens, bool Slips, bool Slang, bool Capital)
    {
        public static Hand Of(long guestId)
        {
            // A murmur-style finalizer (BotPersonas'): neighbouring ids type unlike each other, the same in every process.
            var h = (ulong)guestId;
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            h *= 0xC4CEB9FE1A85EC53UL;
            h ^= h >> 33;
            bool Chance(int shift, int percent) => (h >> shift) % 128 * 100 / 128 < (ulong)percent;
            return new Hand(NoMarks: Chance(0, 40), Shortens: Chance(8, 60), Slips: Chance(16, 35), Slang: Chance(24, 35), Capital: Chance(32, 25));
        }

        public string Write(string line, Random random)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < words.Length; i++)
            {
                if (Shortens && Short.TryGetValue(words[i], out var forms) && random.Next(100) < 60)
                {
                    words[i] = Pick(forms, random);
                }
            }

            if (Slips && random.Next(100) < 18)
            {
                Slip(words, random);
            }

            var written = string.Join(' ', words);
            if (random.Next(100) < 10)
            {
                written = Stretch(written, random);
            }

            if (NoMarks)
            {
                written = Bare(written);
            }

            return random.Next(100) < 3 ? written.ToUpperInvariant()
                : Capital && written.Length > 0 ? char.ToUpperInvariant(written[0]) + written[1..]
                : written;
        }

        // One word's two inner letters swapped, or its last letter struck twice.
        private static void Slip(string[] words, Random random)
        {
            var at = random.Next(words.Length);
            var word = words[at];
            if (word.Length < 4 || !word.All(char.IsLetter))
            {
                return;
            }

            var inner = random.Next(1, word.Length - 2);
            words[at] = random.Next(2) == 0
                ? word + word[^1]
                : string.Concat(word.AsSpan(0, inner), [word[inner + 1]], [word[inner]], word.AsSpan(inner + 2));
        }

        // The last vowel held: "điiii".
        private static string Stretch(string line, Random random) =>
            line.Length > 0 && "aeiouyơưô".Contains(line[^1], StringComparison.Ordinal) ? line + new string(line[^1], random.Next(1, 4)) : line;
    }
}

/// <summary>The words of <see cref="XocDiaSevenGatesChatComposer"/> as the family's chatter asks for them.</summary>
internal sealed class XocDiaSevenGatesChatVoice(int? jackpotRoom) : IXocDiaChatVoice
{
    public IReadOnlyList<int> WinEmotions => XocDiaSevenGatesChatComposer.WinEmotions;

    public IReadOnlyList<int> LossEmotions => XocDiaSevenGatesChatComposer.LossEmotions;

    public IReadOnlyList<int> ThinkingEmotions => XocDiaSevenGatesChatComposer.ThinkingEmotions;

    public IReadOnlyList<int> IdleEmotions => XocDiaSevenGatesChatComposer.IdleEmotions;

    public string? Call(long guestId, Gate gate, XocDiaRoad road, Random random) => XocDiaSevenGatesChatComposer.Call(guestId, gate, road, random);

    public string? Won(long guestId, Gate on, Random random) => XocDiaSevenGatesChatComposer.Won(guestId, on, random);

    public string? Lost(long guestId, Gate on, Random random) => XocDiaSevenGatesChatComposer.Lost(guestId, on, random);

    public string? Idle(int room, long guestId, XocDiaRoad road, Random random) => XocDiaSevenGatesChatComposer.Idle(guestId, road, room == jackpotRoom, random);

    public string Emotion(IReadOnlyList<int> mood, Random random) => XocDiaSevenGatesChatComposer.Emotion(mood, random);

    public string KeyOf(string line) => XocDiaSevenGatesChatComposer.KeyOf(line);
}

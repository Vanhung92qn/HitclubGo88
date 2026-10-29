using System.Globalization;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe;

/// <summary>A number a crowd name calls in a Lô Đề chat: what it would play — a kind of the game's own — and its numbers.</summary>
internal sealed record LoDeCall(BetKind Kind, IReadOnlyList<string> Numbers);

/// <summary>What a call's numbers did on a sheet, by the game's own rules: won or not, its matches, its numbers that came out.</summary>
internal sealed record LoDeCallOutcome(bool Won, int Hits, IReadOnlyList<string> NumbersOut);

/// <summary>
/// What the crowd's names say in a Lô Đề chat (docs/THIET-KE-LO-DE.md §18; Baccarat's composer, BaccaratChatComposer): a call
/// of a number before a draw closes, how it did once the draw is shown, a line about the sheet just shown, an idle word —
/// each a few pieces put together with a person's noise (casing, a stretched vowel, a tail). Plain words: the chat takes no
/// smiley (LDSTChatItemView shows text).
/// <para>
/// It decides nothing about a draw: what a call did is the game's own rule (<see cref="OutcomeOf"/>: BetKinds.FaceOf and
/// MatchOf, as Settlement reads a ticket), and a line about a sheet takes its numbers from that sheet. So nothing here claims
/// what a player could see is false: a won line only of a call that won, a lost line only of one that did not, a result line
/// only of what the sheet shows; a call never names a stake, a won line never an amount; an idle word says nothing about the
/// board. Every line is one line of text of at most <see cref="MaxLength"/> characters.
/// </para>
/// </summary>
internal static class LoDeChatComposer
{
    /// <summary>The client takes 150 (its EditBox); a person types far less: no line is longer than this.</summary>
    public const int MaxLength = 40;

    /// <summary>The kinds a crowd name calls, as people do: lô and đề most, now and then a xiên, three digits, a head or a tail.</summary>
    internal static readonly IReadOnlyList<(BetKind Kind, int Weight)> Called =
    [
        (BetKind.AnyPrize2, 40), (BetKind.Special2, 25), (BetKind.AllOf2, 12), (BetKind.Special3, 8), (BetKind.SpecialTens, 8), (BetKind.SpecialUnits, 7),
    ];

    private static readonly string[] CallOpeners = ["", "", "", "", "vào ", "đánh ", "chơi ", "nuôi ", "theo ", "ôm ", "xin "];
    private static readonly string[] CallOpenersSlang = ["phang ", "quất ", "táng ", "múc "];
    private static readonly string[] CallSuffixes =
        ["", "", "", " đi ae", " nào", " nha", " chắc kèo", " kỳ này", " phát này", " thôi", " nhé", "!", " ae ơi", " khung này"];

    internal static readonly string[] WonWords = ["ăn rồi", "ngon", "ngọt", "về bờ", "chuẩn", "đúng kèo", "biết ngay mà", "húp", "lên tiền", "thơm"];
    internal static readonly string[] LostWords = ["tạch", "toang", "đen quá", "lại trượt", "cay thật", "bay màu", "thôi xong", "gần ăn", "xa bờ quá"];
    internal static readonly string[] WonTails = ["", "", "", " =))", " hehe", "!!", " ngon", " ae ơi", " kkk"];
    internal static readonly string[] LostTails = ["", "", "", " haizz", " hic", " :(", " cay", " chán", " ..."];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "nay đánh con gì ae", "xin số ae", "ae nuôi con gì", "kỳ này về đầu mấy nhỉ", "hóng kết quả",
        "chơi nhẹ thôi", "vui là chính", "nuôi số mệt ghê", "ai theo 1p không", "5p chờ lâu quá", "quay nhanh ghê",
        "đánh đều tay thôi", "nay máu phết", "xin vía ae", "ai chỉ số với", "soi cầu mỏi mắt", "ae ơi", "alo", "hóng", "kkk",
        ":D", "=))", "lai rai thôi", "về bờ chưa ae", "nay đỏ không ae", "chơi tiếp nào", "ai còn thức không", "3p vừa nhịp",
        "tính đề tính lô", "nay cầu khó ghê", "ghi số đi ae",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl", "đen vl"];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " ^^"];
    private static readonly string[] IdlePrefixes = ["", "", "", "", "", "ê ", "ôi ", "chà ", "mà ", "haiz "];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>How often a line that may reach for slang does (per cent).</summary>
    private const int SlangShare = 35;

    /// <summary>A call a crowd name might make: a kind by <see cref="Called"/>'s weights, with numbers of its digits, none twice.</summary>
    public static LoDeCall DrawCall(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.Next(Called.Sum(kind => kind.Weight));
        var kind = Called.First(candidate => (roll -= candidate.Weight) < 0).Kind;
        var digits = BetKinds.DigitsOf(kind);
        var (least, _) = BetKinds.NumbersOf(kind);
        var numbers = new List<string>(least);
        while (numbers.Count < least)
        {
            var number = random.Next((int)Math.Pow(10, digits)).ToString(new string('0', digits), CultureInfo.InvariantCulture);
            if (!numbers.Contains(number, StringComparer.Ordinal))
            {
                numbers.Add(number);
            }
        }

        return new LoDeCall(kind, numbers);
    }

    /// <summary>
    /// What <paramref name="call"/> did on <paramref name="sheet"/>, by the game's rules (BetKinds.FaceOf and MatchOf, as
    /// Settlement.SettleOne reads a ticket of the same kind and numbers).
    /// </summary>
    public static LoDeCallOutcome OutcomeOf(LoDeCall call, PrizeSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(sheet);
        var picked = new HashSet<string>(call.Numbers, StringComparer.Ordinal);
        var came = new HashSet<string>(StringComparer.Ordinal);
        var matched = 0;
        foreach (var position in sheet.Positions)
        {
            if (BetKinds.FaceOf(call.Kind, sheet.Layout, position) is { } face && picked.Contains(face))
            {
                matched++;
                came.Add(face);
            }
        }

        var numbersOut = call.Numbers.Where(came.Contains).ToList();
        var (won, hits) = BetKinds.MatchOf(call.Kind) switch
        {
            TicketMatch.PerMatch => (matched > 0, matched),
            TicketMatch.AllAppear => numbersOut.Count == call.Numbers.Count ? (true, 1) : (false, 0),
            TicketMatch.NoneAppear => numbersOut.Count == 0 ? (true, 1) : (false, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(call), call.Kind, "Not a bet kind of Lô Đề."),
        };
        return new LoDeCallOutcome(won, hits, numbersOut);
    }

    /// <summary>The call itself, before the draw closes: its kind and numbers, often a word before or after, a stream's tag first.</summary>
    public static string Call(LoDeCall call, string streamTag, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(streamTag);
        ArgumentNullException.ThrowIfNull(random);
        var opener = slang && random.Next(100) < SlangShare ? Pick(CallOpenersSlang, random) : Pick(CallOpeners, random);
        var said = Noise(streamTag + opener + Pick(NamesOf(call), random) + Pick(CallSuffixes, random), random);
        return Fit(said, NamesOf(call)[0]);
    }

    /// <summary>A crowd name's word on its own call once the draw is shown: won by <paramref name="outcome"/>, or not.</summary>
    public static string Reaction(LoDeCall call, LoDeCallOutcome outcome, Random random)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(random);
        var pool = outcome.Won ? WonOf(call, outcome) : LostOf(call);
        var core = random.Next(100) < 25 ? Pick(outcome.Won ? WonWords : LostWords, random) : Pick(pool, random);
        var said = Noise(core, random) + Pick(outcome.Won ? WonTails : LostTails, random);
        return Fit(said, core);
    }

    /// <summary>A line about the sheet just shown — its numbers, read off it, a stream's tag first.</summary>
    public static string Result(PrizeSheet sheet, string streamTag, Random random)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(streamTag);
        ArgumentNullException.ThrowIfNull(random);
        var special = sheet.Special;
        var lines = new List<string>
        {
            $"đề về {special[^2..]}",
            $"ĐB về {special[^2..]}",
            $"đặc biệt {special}",
            $"đầu {special[^2]} đuôi {special[^1]}",
            $"3 càng {special[^3..]}",
        };
        // The head prize is the North's first (SheetLayout.HeadPrize): Lô Đề Nhanh draws the North's sheet.
        if (sheet.Layout == SheetLayout.North && sheet.NumbersOf(Prize.First) is [var first, ..])
        {
            lines.Add($"giải nhất {first}");
        }

        // The lô that came out the most, when more than once: a person reads it off the sheet.
        var repeated = sheet.Numbers.GroupBy(number => number[^2..], StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
            .FirstOrDefault();
        if (repeated is not null)
        {
            lines.Add($"lô {repeated.Key} về {repeated.Count()} nháy");
        }

        var core = Pick([.. lines], random);
        return Fit(Noise(streamTag + core, random) + Pick(IdleTails, random), core);
    }

    /// <summary>An idle word: a greeting, a laugh, a wish — never a claim about the board.</summary>
    public static string Idle(bool slang, Random random) => Idle(IdleWords, slang, random);

    /// <summary>An idle word of <paramref name="words"/> — a game's own (Lô Đề's speaks of stations, Lô Đề Nhanh's of streams) —, typed as a person types.</summary>
    public static string Idle(IReadOnlyList<string> words, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(random);
        var core = slang && random.Next(100) < SlangShare ? Pick(IdleSlang, random) : words[random.Next(words.Count)];
        return Fit(Noise(Pick(IdlePrefixes, random) + core, random) + Pick(IdleTails, random), core);
    }

    /// <summary>The ways people name a call (the first one plain).</summary>
    internal static string[] NamesOf(LoDeCall call) => call.Kind switch
    {
        BetKind.AnyPrize2 => [$"lô {call.Numbers[0]}", $"bao lô {call.Numbers[0]}", $"con {call.Numbers[0]}"],
        BetKind.Special2 => [$"đề {call.Numbers[0]}", $"ĐB {call.Numbers[0]}", $"đề con {call.Numbers[0]}"],
        BetKind.AllOf2 => [$"xiên {call.Numbers[0]}-{call.Numbers[1]}", $"xiên 2 {call.Numbers[0]} {call.Numbers[1]}"],
        BetKind.Special3 => [$"3 càng {call.Numbers[0]}", $"ba càng {call.Numbers[0]}"],
        BetKind.SpecialTens => [$"đầu {call.Numbers[0]}"],
        BetKind.SpecialUnits => [$"đuôi {call.Numbers[0]}"],
        _ => throw new ArgumentOutOfRangeException(nameof(call), call.Kind, "Not a kind the crowd calls."),
    };

    // A won call's words: what came, as a person who called it says it.
    private static string[] WonOf(LoDeCall call, LoDeCallOutcome outcome) => call.Kind switch
    {
        BetKind.AnyPrize2 when outcome.Hits > 1 =>
            [$"{call.Numbers[0]} nổ {outcome.Hits} nháy", $"về {outcome.Hits} nháy {call.Numbers[0]}", $"lô {call.Numbers[0]} về rồi"],
        BetKind.AnyPrize2 => [$"{call.Numbers[0]} về rồi", $"lô {call.Numbers[0]} về rồi", $"ăn lô {call.Numbers[0]} rồi"],
        BetKind.Special2 => [$"đề {call.Numbers[0]} về rồi", $"ăn đề {call.Numbers[0]}", $"trúng đề {call.Numbers[0]}"],
        BetKind.AllOf2 => [$"xiên {call.Numbers[0]}-{call.Numbers[1]} nổ", "ăn xiên rồi", "xiên về đủ cả"],
        BetKind.Special3 => [$"3 càng {call.Numbers[0]} về", $"ăn 3 càng {call.Numbers[0]}"],
        BetKind.SpecialTens => [$"đầu {call.Numbers[0]} ăn rồi", $"đầu {call.Numbers[0]} về"],
        BetKind.SpecialUnits => [$"đuôi {call.Numbers[0]} ăn rồi", $"đuôi {call.Numbers[0]} về"],
        _ => throw new ArgumentOutOfRangeException(nameof(call), call.Kind, "Not a kind the crowd calls."),
    };

    // A lost call's words: what did not come, never a number that did.
    private static string[] LostOf(LoDeCall call) => call.Kind switch
    {
        BetKind.AnyPrize2 => [$"trượt {call.Numbers[0]} rồi", $"{call.Numbers[0]} không về", $"lô {call.Numbers[0]} tạch"],
        BetKind.Special2 => [$"đề {call.Numbers[0]} tạch", "trượt đề rồi", $"đề không về {call.Numbers[0]}"],
        BetKind.AllOf2 => ["xiên gãy rồi", "xiên trượt", "gãy xiên rồi"],
        BetKind.Special3 => ["3 càng tạch", "trượt càng rồi"],
        BetKind.SpecialTens => [$"đầu {call.Numbers[0]} trượt", "trượt đầu rồi"],
        BetKind.SpecialUnits => [$"đuôi {call.Numbers[0]} trượt", "trượt đuôi rồi"],
        _ => throw new ArgumentOutOfRangeException(nameof(call), call.Kind, "Not a kind the crowd calls."),
    };

    // A person's typing: mostly as written, now and then all lower case, a capital first letter or a shout in capitals, and a
    // trailing plain vowel stretched now and then ("đii", "nàooo"). A number is never touched: only letters change case.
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

    // The line when it fits, else its plain core.
    private static string Fit(string line, string core) => line.Length <= MaxLength ? line : core;

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

using System.Globalization;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// What a guest of Aviator's table says: the rate it means to leave at, how it did, an idle word. Aviator's chat draws plain text (AviatorChatItemView.ts:268) and has no emotions.
/// It decides nothing: <see cref="AviatorSunPhungBotChatter"/> asks for a call only of a target the guest holds, and a call speaks of that target, never of the flight. Every line is one a
/// player could type: no word longer than the client's <see cref="MaxWordLength"/> (AviatorChatController.ts:141-144), and never a brag's marks; a brag is the server's own line.
/// </summary>
internal static class AviatorSunPhungChatComposer
{
    /// <summary>The longest word the client's chat box lets through, in UTF-16 units.</summary>
    public const int MaxWordLength = 8;

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "chốt kịp", "về bờ", "rút kịp", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "chốt non", "rút sớm", "may ghê", "húp", "lên tiền", "đẹp", "thơm",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "toang", "tham quá", "quên rút", "chậm tay", "tạch", "cay", "đen quá", "lại thua", "mất rồi", "hụt rồi", "phụng ơi", "chết rồi", "thôi xong", "bay màu", "gỡ thôi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "cay vl", "toang vl", "tạch cmnr"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "bay cao đi", "phụng ơi", "bay đi phụng", "hóng ván này", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi",
        "hello ae", "hồi hộp ghê", "căng thật", "vào kèo thôi", "lai rai thôi", "tối nay vui ghê", "hóng", "666", "=))", "kkk",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " ^^"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =(("];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // {0}: the rate, as players write it. No form says what the bird will do.
    private static readonly string[] CallForms =
    [
        "{0} là rút", "{0} thôi", "chốt {0}", "chốt {0} thôi", "{0} nha ae", "ván này {0}", "{0} là đủ", "đợi {0}", "tới {0} rút", "cố {0} đi", "{0} ăn thôi", "{0} nhé",
    ];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>A rate as players write it: x2, x1.5, x1.37.</summary>
    public static string RateWord(int rate)
    {
        var whole = (rate / 100).ToString(CultureInfo.InvariantCulture);
        return (rate % 100) switch
        {
            0 => "x" + whole,
            var cents when cents % 10 == 0 => string.Create(CultureInfo.InvariantCulture, $"x{whole}.{cents / 10}"),
            var cents => string.Create(CultureInfo.InvariantCulture, $"x{whole}.{cents:00}"),
        };
    }

    /// <summary>A guest's call of the rate it means to leave at.</summary>
    public static string Call(int targetRate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Noise(string.Format(CultureInfo.InvariantCulture, Pick(CallForms, random), RateWord(targetRate)), random);
    }

    /// <summary>Words of a guest that left in time.</summary>
    public static string Won(bool slang, Random random) => Said(WonWords, WonSlang, WonTails, slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) => Said(LostWords, LostSlang, LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish, never a claim about the table.</summary>
    public static string Idle(bool slang, Random random) => Said(IdleWords, IdleSlang, IdleTails, slang, random);

    private static string Said(string[] words, string[] slangWords, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var core = slang && random.Next(100) < 35 ? Pick(slangWords, random) : Pick(words, random);
        return Noise(core, random) + Pick(tails, random);
    }

    // A person's typing: mostly as written, now and then all lower case or a capital first.
    private static string Noise(string line, Random random)
    {
        var roll = random.Next(100);
        return roll < 65 ? line
            : roll < 90 ? line.ToLower(Vietnamese)
            : char.ToUpper(line[0], Vietnamese) + line[1..];
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

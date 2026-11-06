using System.Globalization;
using Games.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// What a guest of Sun Rồng's table says: the colour it just bet, how it did once the result is out, an idle word. It decides nothing:
/// <see cref="SunRongBotChatter"/> asks for a call only of a colour the guest holds, and for a reaction only after the result frame (1956) told the colour.
/// Every line is one a player could type: under the client's <see cref="MostLength"/> (SDBChatController.ts:121 refuses 75 characters and more).
/// </summary>
internal static class SunRongChatComposer
{
    /// <summary>The longest line the client's chat box lets through.</summary>
    public const int MostLength = 74;

    /// <summary>The colours in the words players use for them (the client's rules picture, "Màu ngọc").</summary>
    public static string ColourWord(Gem gem) => gem switch
    {
        Gem.Yellow => "vàng",
        Gem.Pink => "hồng",
        Gem.Red => "đỏ",
        Gem.Purple => "tím",
        Gem.Blue => "lam",
        Gem.Green => "lục",
        Gem.White => "trắng",
        _ => throw new ArgumentOutOfRangeException(nameof(gem), gem, "A colour is 1 to 7."),
    };

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "may ghê", "húp", "lên tiền", "đẹp", "thơm", "về bờ", "nổ rồi", "trúng rồi",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "toang", "cay", "tạch", "đen quá", "lại thua", "mất rồi", "hụt rồi", "thôi xong", "bay màu", "gỡ thôi", "xịt rồi", "lệch màu", "trật rồi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "cay vl", "toang vl", "tạch cmnr"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi", "hello ae", "hồi hộp ghê",
        "căng thật", "vào kèo thôi", "lai rai thôi", "tối nay vui ghê", "hóng", "666", "=))", "kkk", "rồng ơi", "quay đẹp nha", "cầu đẹp ghê", "đánh nhỏ thôi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " ^^"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =(("];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // {0}: the colour the guest just bet. No form says where the wheel stops.
    private static readonly string[] CallForms =
    [
        "{0} thôi", "{0} nha ae", "ván này {0}", "theo {0}", "vào {0}", "{0} đi ae", "tất tay {0}", "{0} nhé", "đánh {0}", "{0} chắc rồi", "lại {0}", "{0} ơi",
    ];

    // {0}: the colour the wheel stopped on, already told by the result frame.
    private static readonly string[] HitForms = ["ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>A guest's call of a colour it just bet.</summary>
    public static string Call(Gem gem, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Noise(string.Format(CultureInfo.InvariantCulture, Pick(CallForms, random), ColourWord(gem)), random);
    }

    /// <summary>Words of a guest whose colour came, now that the result is told: now and then naming it.</summary>
    public static string Won(Gem stoppedOn, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.Next(100) < 40
            ? Noise(string.Format(CultureInfo.InvariantCulture, Pick(HitForms, random), ColourWord(stoppedOn)), random) + Pick(WonTails, random)
            : Said(WonWords, WonSlang, WonTails, slang, random);
    }

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) => Said(LostWords, LostSlang, LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish, never a claim about the round.</summary>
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

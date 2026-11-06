using System.Globalization;
using Games.Qilin;

namespace Platform.GameHost.Games.Qilin;

/// <summary>
/// What a guest of Kỳ Lân's table says: the gate it just bet, how it did once the payout is out, an idle word. It decides nothing:
/// <see cref="QilinBotChatter"/> asks for a call only of a gate the guest holds, and for a reaction only after the payout (908) told the stop. Every line
/// is one a player could type: within the client's <see cref="MostLength"/> (its chat box takes 50 characters, <see cref="QilinChatCommand.MaxLength"/>).
/// </summary>
internal static class QilinChatComposer
{
    /// <summary>The longest line the client's chat box lets through.</summary>
    public const int MostLength = QilinChatCommand.MaxLength;

    /// <summary>The gates in the words players use for them (the client's rules picture).</summary>
    public static string GateWord(Gate gate) => gate switch
    {
        Gate.Even => "chẵn",
        Gate.Odd => "lẻ",
        Gate.Yellow => "vàng",
        Gate.Pink => "hồng",
        Gate.Red => "đỏ",
        Gate.Purple => "tím",
        Gate.Blue => "lam",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 6."),
    };

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "may ghê", "húp", "lên tiền", "đẹp", "thơm", "về bờ", "trúng rồi",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "toang", "cay", "tạch", "đen quá", "lại thua", "mất rồi", "hụt rồi", "thôi xong", "bay màu", "gỡ thôi", "xịt rồi", "lệch ô", "trật rồi",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "cay vl", "toang vl", "tạch cmnr"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi", "hello ae", "hồi hộp ghê",
        "căng thật", "vào kèo thôi", "lai rai thôi", "tối nay vui ghê", "hóng", "666", "=))", "kkk", "lân ơi", "đi đẹp nha", "cầu đẹp ghê", "đánh nhỏ thôi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " ^^"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =(("];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " <3", " ^^"];

    // {0}: the gate the guest just bet. No form says where the qilin stops.
    private static readonly string[] CallForms =
    [
        "{0} thôi", "{0} nha ae", "ván này {0}", "theo {0}", "vào {0}", "{0} đi ae", "tất tay {0}", "{0} nhé", "đánh {0}", "{0} chắc rồi", "lại {0}", "{0} ơi",
    ];

    // {0}: a gate the stop won, already told by the payout.
    private static readonly string[] HitForms = ["ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>A guest's call of a gate it just bet.</summary>
    public static string Call(Gate gate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Noise(string.Format(CultureInfo.InvariantCulture, Pick(CallForms, random), GateWord(gate)), random);
    }

    /// <summary>Words of a guest that won, now that the payout is told: now and then naming a gate the stop won.</summary>
    public static string Won(Gate won, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.Next(100) < 40
            ? Noise(string.Format(CultureInfo.InvariantCulture, Pick(HitForms, random), GateWord(won)), random) + Pick(WonTails, random)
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

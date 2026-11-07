using Games.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What a Xì Hoàng Gia guest says at its table (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q29: as Baccarat's guests): a word as its bet
/// shows, how its hand did once the table has seen it, an idle word — Xì Dách's own words (tụ, dằn, rút, xì dách, xì bàng, ngũ linh, quắc,
/// non), each line a few pieces with a person's noise. It decides nothing and knows no state: <see cref="XiDachBotChatter"/> asks for a win
/// only of a guest whose hand won, and names its kind only when the table has seen it — so no line claims what a player could see is false.
/// Words only: no smiley the client may not draw. Every line is at most <see cref="MaxLength"/> characters.
/// </summary>
internal static class XiDachChatComposer
{
    /// <summary>The longest line a guest says (the cc30 chat box's 40 characters).</summary>
    public const int MaxLength = 40;

    internal static readonly string[] CallWords =
    [
        "vào tụ", "vào nhẹ", "đánh tụ này", "tụ này chắc ăn", "cược nhẹ thôi", "theo nào", "vào tiền", "xin lá đẹp", "cho xin xì dách",
        "ván này dằn sớm", "rút cho máu", "chơi tới bến", "nặn từ từ", "ván này phải ăn", "đặt rồi nha", "tụ to nè", "liều phát",
    ];

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "về bờ", "lãi rồi", "có ăn", "chuẩn", "biết ngay mà", "húp", "ăn nhẹ nhàng", "ngon lành", "lên tiền",
        "dằn là ăn", "rút chuẩn ghê", "nhà cái thua rồi", "ăn đẹp",
    ];

    internal static readonly string[] LostWords =
    [
        "thua rồi", "tạch", "toang", "đen quá", "lại thua", "cay thật", "trượt rồi", "bay màu", "thôi xong", "nhà cái ăn rồi",
        "dằn sớm quá", "lẽ ra rút thêm", "rút hụt rồi", "gần ăn",
    ];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "ae chơi vui nhỉ", "chơi tiếp nào", "hồi hộp ghê", "vui là chính", "nặn bài hồi hộp thật", "chia bài nhanh nào",
        "hóng lật bài", "lai rai thôi", "xin vía ae", "nay đỏ không ae", "ai còn thức ko", "alo ae", "hóng", "kkk", "vào đi ae",
        "16 dằn hay rút ae", "nhà cái hôm nay đỏ ghê", "chơi xì dách vui thật",
    ];

    private static readonly string[] Tails = ["", "", "", "", " =))", " hehe", " kkk", " :D", " ^^"];
    private static readonly string[] SadTails = ["", "", "", "", " haizz", " hic", " :(", " ..."];

    /// <summary>A word as the guest's bet shows.</summary>
    public static string Call(Random random) => Fit(Pick(CallWords, random) + Pick(Tails, random));

    /// <summary>
    /// How a guest's hand did, in the guest's words: <paramref name="kind"/> is what the table saw it holding — a Xì Bàng, a Xì Dách or a
    /// Ngũ Linh is said by name when it won; quắc or non when it lost by it.
    /// </summary>
    public static string Result(HandResult result, HandKind kind, bool underage, Random random)
    {
        if (result is HandResult.Win or HandResult.WinDouble)
        {
            var named = kind switch
            {
                HandKind.DoubleAces => "xì bàng!!",
                HandKind.Blackjack => "xì dách rồi",
                HandKind.FiveCards => "ngũ linh ăn đôi",
                _ => null,
            };
            return Fit((named is not null && random.Next(2) == 0 ? named : Pick(WonWords, random)) + Pick(Tails, random));
        }

        var why = kind is HandKind.Busted or HandKind.OverPoint ? "quắc rồi" : underage ? "non mất rồi" : null;
        return Fit((why is not null && random.Next(2) == 0 ? why : Pick(LostWords, random)) + Pick(SadTails, random));
    }

    /// <summary>A word about nothing in particular.</summary>
    public static string Idle(Random random) => Fit(Pick(IdleWords, random) + Pick(Tails, random));

    private static string Pick(string[] words, Random random) => words[random.Next(words.Length)];

    private static string Fit(string line) => line.Length <= MaxLength ? line : line[..MaxLength];
}

using Games.TaiXiu;
using Games.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// The part of the day a line is said in, on Vietnam's clock — the core's own parts (live-shared-1, <c>DayPart</c>: the same bounds for every
/// Live game): what a person greets with, and whether "ai còn thức ko" makes sense.
/// </summary>
internal enum TaiXiuLiveDayPart
{
    /// <summary>00:00–04:59: the only part a guest asks who is still awake.</summary>
    LateNight,

    /// <summary>05:00–10:59.</summary>
    Morning,

    /// <summary>11:00–12:59.</summary>
    Noon,

    /// <summary>13:00–17:59.</summary>
    Afternoon,

    /// <summary>18:00–23:59.</summary>
    Evening,
}

/// <summary>What a guest's line was about: what another guest may answer, what it may add itself.</summary>
internal enum TaiXiuLiveTalk
{
    Call,
    Won,
    Lost,
    Idle,
    Road,
    Dealer,
    Tip,
    Reply,
}

/// <summary>
/// The Dealer's road as the table has told it (newest first, Tài or Xỉu by the total — the client's road, TXC:1199): the run at its head, the run
/// that head broke, and whether the newest results alternate one by one. Built from results already told (1956), so nothing said from it is
/// said before the dice.
/// </summary>
internal readonly record struct TaiXiuLiveRoad(Side? Head, int Run, int BrokenRun, bool OneByOne)
{
    /// <summary>A run this long or longer is "bệt": the only time a guest says the road runs.</summary>
    public const int Streak = 4;

    /// <summary>The newest results alternating this many in a row is "cầu 1-1".</summary>
    public const int Alternating = 4;

    public static TaiXiuLiveRoad None { get; } = new(null, 0, 0, false);

    /// <summary>The road of these sides, newest first.</summary>
    public static TaiXiuLiveRoad Of(IReadOnlyList<Side> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count == 0)
        {
            return None;
        }

        var head = newestFirst[0];
        var run = 1;
        while (run < newestFirst.Count && newestFirst[run] == head)
        {
            run++;
        }

        var broken = 0;
        if (run < newestFirst.Count)
        {
            var before = newestFirst[run];
            while (run + broken < newestFirst.Count && newestFirst[run + broken] == before)
            {
                broken++;
            }
        }

        var alternating = 1;
        while (alternating < newestFirst.Count && newestFirst[alternating] != newestFirst[alternating - 1])
        {
            alternating++;
        }

        return new TaiXiuLiveRoad(head, run, broken, alternating >= Alternating);
    }

    /// <summary>The road runs (bệt): its head this many or more in a row.</summary>
    public bool IsStreak => Head is not null && Run >= Streak;

    /// <summary>A streak just broke: the newest result ended a run of at least <see cref="Streak"/>.</summary>
    public bool JustBroke => Head is not null && Run == 1 && BrokenRun >= Streak;
}

/// <summary>
/// What a guest of Tài Xỉu Live says beyond the family's words (docs/THIET-KE-TAI-XIU-LIVE.md §12): the family's composer calls Tài and Xỉu and
/// says won, lost, idle and the road (<see cref="TaiXiuChatComposer"/>); here the Live table's own — a call of Chẵn or Lẻ, a word to the Dealer
/// (this is a live table), slang a real room uses (owner 2026-11-16, sandbox: "bú, dcm, clmm, vợ ơi, xui điên…", gated by the guest's tier,
/// <c>BotPersonas.SlangChance</c>), a greeting of the hour, a guess on the road, an answer to another guest, a word added to one's own.
/// Every line fits the family's box (<see cref="TaiXiuChatComposer.MaxLength"/>) and a call never names the other side of its pair.
/// </summary>
internal static class TaiXiuLiveChatComposer
{
    private const int ShortChance = 60;

    private static readonly string[] EvenWords = ["chẵn", "chan", "chẵn", "Chẵn"];
    private static readonly string[] OddWords = ["lẻ", "le", "lẻ", "Lẻ"];

    private static readonly string[] Openers = ["", "", "", "vào ", "theo ", "ôm ", "đánh ", "bắt ", "thêm cửa ", "kèm "];
    private static readonly string[] Tails = ["", "", "", " nhé", " nào", " ae", " đi", " thôi", " cho chắc", " phát này", " chắc kèo"];

    private static readonly string[] EvenShort = ["chẵn", "chẵn đi", "vào chẵn", "ôm chẵn", "chẵn chẵn", "theo chẵn"];
    private static readonly string[] OddShort = ["lẻ", "lẻ đi", "vào lẻ", "ôm lẻ", "lẻ lẻ", "theo lẻ"];

    // A plea to the Dealer for the gate the guest bet: "{side}" is its own gate's word.
    private static readonly string[] DealerPleas =
    [
        "dealer mở {side} đi", "dealer cho {side} đi", "em ơi mở {side}", "lắc ra {side} nha em", "dealer {side} nhé",
        "mở {side} đi em", "{side} đi dealer ơi", "cho anh {side} phát", "dealer ơi {side} nha", "lắc {side} giùm cái",
    ];

    // Slang a bettor throws at the side it did NOT bet: "{other}" is that side's word.
    private static readonly string[] Denials = ["có cl {other}", "{other} cc", "{other} cái gì", "{other} còn lâu", "{other} xa lắm", "không có {other} đâu"];

    // Idle words to the Dealer: nothing about a gate.
    private static readonly string[] DealerTalk =
    [
        "tay to thế ní", "dealer xinh vãi", "em dealer lắc nhẹ thôi", "dealer hôm nay đỏ ko", "lắc mạnh lên em", "dealer cười tí đi",
        "em lắc đẹp thế", "dealer mới à", "tay dealer hôm nay non", "dealer ơi ăn cơm chưa", "dealer đỉnh", "xin vía dealer",
    ];

    private static readonly string[] WonSlang = ["bú", "bú rồi", "bú đẹp", "bu rồi ae", "bú ngon", "bú đậm", "vãi bú", "bú tiếp"];
    private static readonly string[] LostSlang =
        ["dcm", "clmm", "xui điên", "vợ ơi", "vợ ơi anh xin lỗi", "đen vãi", "vãi", "dcm cầu", "clmm đen", "xui vãi", "vãi cả lúa"];
    private static readonly string[] IdleSlang = ["vãi", "dcm", "clmm", "vãi chưởng", "đm cầu này", "vãi thật", "clmm khó đoán"];

    private static readonly string[] Morning = ["chào buổi sáng ae", "sáng sớm đã vào rồi", "cafe sáng làm ván", "sáng nay vào nhẹ", "mới ngủ dậy", "sáng ra soi cầu"];
    private static readonly string[] Noon = ["trưa rồi ae", "ăn trưa chưa ae", "nghỉ trưa làm tí", "trưa nắng vào chơi", "giờ nghỉ trưa"];
    private static readonly string[] Afternoon = ["chiều rồi ae", "chiều chơi tí", "chiều nay cầu sao", "tan làm vào chơi", "chiều buồn vào đây"];
    private static readonly string[] Evening = ["tối rồi vào kiếm tí", "tối nay cầu đẹp ko", "ăn tối xong vào", "tối chơi vài ván", "tối nay đông vui"];
    private static readonly string[] LateNight = ["khuya rồi ae", "ai còn thức ko", "mất ngủ vào chơi", "đêm khuya cầu khó", "thức khuya vãi", "đêm nay cầu đẹp"];

    // On a running road ("{side}" its head): following it, or betting it breaks.
    private static readonly string[] FollowStreak = ["theo bệt {side}", "ôm bệt {side} thôi", "{side} tiếp", "bệt {side} còn dài", "cứ {side} mà theo"];
    private static readonly string[] BreakStreak = ["sắp đảo rồi", "bẻ cầu thôi", "bệt dài quá sắp gãy", "đánh ngược {other} đi", "dài thế sắp đảo"];
    private static readonly string[] OneByOne = ["cầu 1-1 đẹp", "đang 1-1 kìa", "theo 1-1 thôi", "cầu nhảy 1-1", "đánh 1-1 ăn chắc"];

    private static readonly string[] Agree = ["chuẩn", "+1", "theo", "theo ông", "chuẩn vl", "đúng rồi", "t cũng thế", "chuẩn đấy", "ok theo", "ừ"];
    private static readonly string[] Disagree = ["{other} mới đúng", "ngược đi", "ko đâu", "đảo đấy", "{other} chứ", "sai rồi ông"];
    private static readonly string[] Cheer = ["ghê", "đỉnh", "khao đi", "chia tí", "đỉnh vậy", "ăn mãi thế", "ngon thế", "pro"];
    private static readonly string[] Comfort = ["kệ gỡ sau", "bình tĩnh", "từ từ", "ván sau gỡ", "nghỉ tí đi", "đen thôi", "thua vặt"];
    private static readonly string[] RoadReply = ["bệt dài thế", "theo thôi", "sắp gãy đấy", "đừng bẻ cầu", "cầu đẹp thật", "soi chuẩn"];
    private static readonly string[] IdleReply = ["ừ", "=))", "kkk", "chuẩn", "đúng thế", "hi", "chào", "haha", ":D"];
    private static readonly string[] DealerReply = ["=))", "dealer nghe đấy", "tay to thật", "kkk", "chuẩn", "ní nói đúng"];
    private static readonly string[] TipReply = ["tip đẹp", "chịu chơi", "đại gia", "ghê ông", "ông chủ", "tip nhiều thế"];

    private static readonly string[] CallMore = ["lần này chắc", "ae theo t", "tin t đi", "vào nhiều rồi", "chắc ăn", "phát này về"];
    private static readonly string[] WonMore = ["ăn tiếp", "ván sau tiếp", "rút thôi", "nay đỏ", "về bờ rồi", "ngon"];
    private static readonly string[] LostMore = ["chán thật", "nghỉ tí", "gỡ thôi", "ván sau gỡ", "cay thật", "lại thua"];
    private static readonly string[] IdleMore = ["=))", "kkk", ":D", "hehe", "haha"];

    /// <summary>The part of the day at a local hour of Vietnam.</summary>
    public static TaiXiuLiveDayPart PartOf(int localHour) => localHour switch
    {
        >= 5 and < 11 => TaiXiuLiveDayPart.Morning,
        >= 11 and < 13 => TaiXiuLiveDayPart.Noon,
        >= 13 and < 18 => TaiXiuLiveDayPart.Afternoon,
        >= 18 => TaiXiuLiveDayPart.Evening,
        _ => TaiXiuLiveDayPart.LateNight,
    };

    /// <summary>A guest calls the parity it just bet: <paramref name="even"/> for Chẵn, else Lẻ.</summary>
    public static string CallParity(bool even, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (random.Next(100) < ShortChance)
        {
            return Pick(even ? EvenShort : OddShort, random);
        }

        return Pick(Openers, random) + Pick(even ? EvenWords : OddWords, random) + Pick(Tails, random);
    }

    /// <summary>
    /// A guest calls the gate it just bet: mostly as the family's bots do (Tài, Xỉu) or <see cref="CallParity"/>; now and then a plea to the Dealer
    /// for its own gate; with slang, a jab at the side it did not bet ("có cl xỉu" from a Tài bettor) — never a word for the other side's win.
    /// </summary>
    public static string Call(TaiXiuLiveGate gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.Next(100);
        if (roll < 15)
        {
            return Fit(Pick(DealerPleas, random).Replace("{side}", WordOf(gate), StringComparison.Ordinal));
        }

        if (slang && roll < 27 && OtherOf(gate) is { } other)
        {
            return Fit(Pick(Denials, random).Replace("{other}", WordOf(other), StringComparison.Ordinal));
        }

        return gate switch
        {
            TaiXiuLiveGate.Tai => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, slang, random),
            TaiXiuLiveGate.Xiu => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallXiu, slang, random),
            _ => CallParity(gate == TaiXiuLiveGate.Even, random),
        };
    }

    /// <summary>What a guest says of its own result: the family's words, or with slang the room's ("bú", "dcm", "vợ ơi").</summary>
    public static string Reaction(bool won, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < 45)
        {
            return Pick(won ? WonSlang : LostSlang, random);
        }

        return TaiXiuChatComposer.Compose(won ? TaiXiuChatEvent.Won : TaiXiuChatEvent.Lost, slang, random);
    }

    /// <summary>
    /// Idle talk in <paramref name="part"/> of the day: a greeting of the hour now and then, a word to the Dealer, the room's slang, or the family's
    /// banter — whose "ai còn thức ko" comes only late at night (owner 2026-11-16).
    /// </summary>
    public static (string Text, TaiXiuLiveTalk Talk) Idle(TaiXiuLiveDayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.Next(100);
        if (roll < 14)
        {
            return (Pick(GreetingsOf(part), random), TaiXiuLiveTalk.Idle);
        }

        if (roll < 28)
        {
            return (Pick(DealerTalk, random), TaiXiuLiveTalk.Dealer);
        }

        if (slang && roll < 40)
        {
            return (Pick(IdleSlang, random), TaiXiuLiveTalk.Idle);
        }

        return (TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, slang, random, lateNight: part == TaiXiuLiveDayPart.LateNight), TaiXiuLiveTalk.Idle);
    }

    /// <summary>
    /// What the road says, when it says anything: a run of four or more ("bệt tài rồi", or a guess — follow it, or bet it breaks), a run of four or
    /// more just broken ("gãy cầu rồi"), the newest alternating ("cầu 1-1"); null when the road says nothing — a streak is never named unless real.
    /// </summary>
    public static string? Road(TaiXiuLiveRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (road.JustBroke)
        {
            return TaiXiuChatComposer.Compose(TaiXiuChatEvent.Broke, allowSlang: false, random);
        }

        if (road is { IsStreak: true, Head: { } head })
        {
            var side = head == Side.Tai ? TaiXiuLiveGate.Tai : TaiXiuLiveGate.Xiu;
            var roll = random.Next(100);
            if (roll < 50)
            {
                return TaiXiuChatComposer.Compose(head == Side.Tai ? TaiXiuChatEvent.StreakTai : TaiXiuChatEvent.StreakXiu, allowSlang: false, random);
            }

            var pool = roll < 80 || road.Run < TaiXiuLiveRoad.Streak + 1 ? FollowStreak : BreakStreak;
            return Fit(
                Pick(pool, random).Replace("{side}", WordOf(side), StringComparison.Ordinal).Replace("{other}", WordOf(OtherOf(side)!.Value), StringComparison.Ordinal));
        }

        return road.OneByOne ? Pick(OneByOne, random) : null;
    }

    /// <summary>
    /// Another guest's answer to a line about <paramref name="talk"/> (a call of <paramref name="gate"/>): agreeing or not with a call, cheering a
    /// win, comforting a loss, on the road, the Dealer or a tip; now and then naming whom it answers.
    /// </summary>
    public static string Reply(TaiXiuLiveTalk talk, TaiXiuLiveGate? gate, string speaker, Random random)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        ArgumentNullException.ThrowIfNull(random);
        var words = talk switch
        {
            TaiXiuLiveTalk.Call when gate is { } called && random.Next(100) < 30 && OtherOf(called) is { } other =>
                Pick(Disagree, random).Replace("{other}", WordOf(other), StringComparison.Ordinal),
            TaiXiuLiveTalk.Call => Pick(Agree, random),
            TaiXiuLiveTalk.Won => Pick(Cheer, random),
            TaiXiuLiveTalk.Lost => Pick(Comfort, random),
            TaiXiuLiveTalk.Road => Pick(RoadReply, random),
            TaiXiuLiveTalk.Dealer => Pick(DealerReply, random),
            TaiXiuLiveTalk.Tip => Pick(TipReply, random),
            _ => Pick(IdleReply, random),
        };
        return random.Next(100) < 30 ? Fit("@" + speaker + " " + words, fallback: words) : words;
    }

    /// <summary>What a guest adds to its own line about <paramref name="talk"/> a few seconds later.</summary>
    public static string More(TaiXiuLiveTalk talk, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Pick(talk switch
        {
            TaiXiuLiveTalk.Call => CallMore,
            TaiXiuLiveTalk.Won => WonMore,
            TaiXiuLiveTalk.Lost => LostMore,
            _ => IdleMore,
        }, random);
    }

    private static string[] GreetingsOf(TaiXiuLiveDayPart part) => part switch
    {
        TaiXiuLiveDayPart.Morning => Morning,
        TaiXiuLiveDayPart.Noon => Noon,
        TaiXiuLiveDayPart.Afternoon => Afternoon,
        TaiXiuLiveDayPart.Evening => Evening,
        _ => LateNight,
    };

    private static string WordOf(TaiXiuLiveGate gate) => gate switch
    {
        TaiXiuLiveGate.Tai => "tài",
        TaiXiuLiveGate.Xiu => "xỉu",
        TaiXiuLiveGate.Even => "chẵn",
        _ => "lẻ",
    };

    private static TaiXiuLiveGate? OtherOf(TaiXiuLiveGate gate) => gate switch
    {
        TaiXiuLiveGate.Tai => TaiXiuLiveGate.Xiu,
        TaiXiuLiveGate.Xiu => TaiXiuLiveGate.Tai,
        TaiXiuLiveGate.Even => TaiXiuLiveGate.Odd,
        TaiXiuLiveGate.Odd => TaiXiuLiveGate.Even,
        _ => null,
    };

    // Within the family's box: a line too long (a long name) falls back to its words alone, cut if it must be.
    private static string Fit(string line, string? fallback = null)
    {
        if (line.EnumerateRunes().Count() <= TaiXiuChatComposer.MaxLength)
        {
            return line;
        }

        var shorter = fallback ?? line;
        return shorter.EnumerateRunes().Count() <= TaiXiuChatComposer.MaxLength
            ? shorter
            : string.Concat(shorter.EnumerateRunes().Take(TaiXiuChatComposer.MaxLength).Select(rune => rune.ToString()));
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

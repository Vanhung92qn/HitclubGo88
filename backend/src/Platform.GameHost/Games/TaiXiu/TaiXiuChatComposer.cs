using System.Globalization;
using System.Text;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// What a bot "says" in Tài Xỉu chat (P7a.3). Rather than a fixed list that repeats, lines are COMPOSED from small fragment
/// pools through a few templates per event — openers × side × number × intensity × suffix, with human noise (casing,
/// elongation, an occasional emoji) — so the surface forms run into the hundreds of thousands from a few KB held in memory
/// (owner's ask of 2026-10-11: "soi lâu cũng không thấy lặp"). The real old corpus seeds the fragments, so it reads human.
/// <para>
/// The composer never decides WHEN or WHO: it only renders the event the director asks for. "Correct to the bot" is the
/// director's job (it asks <see cref="TaiXiuChatEvent.Won"/> only for a bot that won, <see cref="TaiXiuChatEvent.CallTai"/>
/// only for one that bet Tài, a streak line only when the board really runs) — the composer holds no game state and reads
/// no money. Every line it returns is at most <see cref="MaxLength"/> characters and shows as one line of text.
/// </para>
/// </summary>
internal static class TaiXiuChatComposer
{
    /// <summary>The client's chat box and <c>game.chat_message</c> both hold 50 characters (TaiXiuChatCommand.MaxLength).</summary>
    public const int MaxLength = 50;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    // A total for Tài (11–17) or Xỉu (4–10): a bot's guess for the round, never anything it was told. Blank often, so a
    // call is as often "vào tài nào" as "tài 13".
    private static readonly string[] TaiNumbers = ["", "", "", "11", "12", "13", "14", "15", "16", "17"];
    private static readonly string[] XiuNumbers = ["", "", "", "4", "5", "6", "7", "8", "9", "10"];

    private static readonly string[] CallOpeners =
        ["", "", "", "vào ", "theo ", "kết ", "ôm ", "đánh ", "chơi ", "vô ", "bắt ", "all in ", "quất ", "ae ", "lên "];
    private static readonly string[] CallOpenersSlang = ["bú ", "đập ", "phang ", "nổ ", "gánh ", "múc "];

    private static readonly string[] CallIntensity =
        ["", "", " nhẹ", " mạnh tay", " chắc kèo", " chắc cú", " 100%", " cái nào", " phát này", " đi", " thôi", " con này"];
    private static readonly string[] CallIntensitySlang = [" sml", " tất tay", " full", " căng", " hết mình"];

    private static readonly string[] CallSuffix =
        ["", "", "", " nào", " nhé", " ae", " ae ơi", " đê", " ko", " đi anh em", " nè", " thôi", " cùng tao", " ai theo ko"];

    private static readonly string[] TaiWords = ["tài", "tai", "tài", "Tài"];
    private static readonly string[] XiuWords = ["xỉu", "xiu", "xỉu", "Xỉu"];

    private static readonly string[] Won =
    [
        "ăn rồi", "ngon", "ngon quá", "ngọt rồi", "về bờ", "thắng nhẹ", "vào rồi", "ăn chắc", "quá chuẩn", "đúng kèo",
        "ăn đẹp", "lãi rồi", "có ăn", "ngon nghẻ", "gỡ được rồi", "chuẩn không cần chỉnh", "biết ngay mà", "ăn tiếp",
        "đẹp", "ăn dày", "ngon lành", "trúng rồi", "nhẹ nhàng", "ez", "quá dễ", "bắt chuẩn", "theo là ăn", "vào tiền rồi",
    ];
    private static readonly string[] WonSlang =
        ["ăn lồz rồi", "bú đẹp", "húp trọn", "ngon vl", "đúng kèo vcl", "ăn sấp mặt", "ngon dã man", "ăn đậm vl"];
    private static readonly string[] WonTail = ["", "", " =))", " hehe", " kkk", " ha ha", " yeah", " he he", " hihi", " 😁", " 😎"];

    private static readonly string[] Lost =
    [
        "thua rồi", "gãy rồi", "tạch", "toang", "lại thua", "đen quá", "mất rồi", "trật rồi", "hụt rồi", "sai kèo",
        "cay thật", "đen vãi", "lại gãy", "mất tong", "nghỉ thôi", "thôi xong", "hỏng", "đen thôi đỏ quên đi", "lại trượt",
        "trượt vỏ chuối", "mất ăn", "cay", "gần ăn", "thua tí", "đi rồi", "bay màu", "lại hụt", "đúng bỏ thì ăn",
    ];
    private static readonly string[] LostSlang =
        ["thua dmm", "gãy như chó", "đen vl", "tạch mẹ rồi", "mất sạch", "toang thật sự", "đen vãi lồz", "cay vl"];
    private static readonly string[] LostTail = ["", "", " haizz", " hic", " :(", " T_T", " =((", " ...", " nản", " chán"];

    private static readonly string[] CauTai =
        ["bệt tài rồi", "cầu tài đẹp", "tài đang bệt", "ôm bệt tài thôi", "cầu bệt tài ngon", "theo bệt tài", "tài liên tục"];
    private static readonly string[] CauXiu =
        ["bệt xỉu rồi", "cầu xỉu đẹp", "xỉu đang bệt", "ôm bệt xỉu thôi", "cầu bệt xỉu ngon", "theo bệt xỉu", "xỉu liên tục"];
    private static readonly string[] Broke =
        ["gãy cầu rồi", "đảo rồi", "dứt dây", "bẻ cầu rồi", "gãy thật", "cầu gãy", "đảo cầu", "hết bệt", "gãy", "nhảy cầu"];

    private static readonly string[] Idle =
    [
        "ae chơi vui nhỉ", "hôm nay máu phết", "ngồi hoài luôn", "chơi tiếp nào", "vào bàn nào ae", "ai còn thức ko",
        "chơi cho vui thôi", "căng thật", "hồi hộp ghê", "vào kèo thôi", "chơi nhẹ nhàng thôi", "đánh nhỏ thôi",
        "vui là chính", "nay cầu khó phết", "chào cả nhà", "ra gì rồi ae", "kèo gì đây ae", "hóng cầu tí", "vào ăn tiền nào",
        "đánh đều đều thôi", "nay đỏ phết", "cầu này khó đoán", "soi cầu cái", "ngày đẹp trời", "chơi tí cho vui",
        "ai bắt cầu giỏi chỉ cái", "theo ai giờ", "hồi hộp vãi", "lai rai thôi", "ngồi mãi chưa về", "đánh chắc cú nào",
    ];
    private static readonly string[] IdleTail = ["", "", "", " =))", " hehe", " :D", " kkk", " 😄", " <3", " 666", " hihi", " ^^"];

    // A short interjection a line may open with, so idle banter does not saturate its pool: core × prefix × tail runs into
    // the thousands. Mostly blank, and each reads naturally before any core ("ê vào kèo thôi", "chà căng thật").
    private static readonly string[] IdlePrefix =
        ["", "", "", "", "ê ", "ôi ", "trời ", "haiz ", "ui ", "chà ", "haha ", "kkk ", "ơ ", "thôi ", "mà "];

    /// <summary>
    /// How often a line is a TERSE one (a word, a letter, a number, a short curse) instead of the fuller template — most
    /// real Tài Xỉu chatter is short (owner 2026-10-12: "thêm các kiểu chat ngắn"). Casing and a stretched vowel vary on top.
    /// </summary>
    private const int ShortChance = 64;

    // Short calls: a side word, its abbreviation (t / x), a doubled form, or a bare predicted total (a number alone calls
    // that side). None of the Tài forms contain 'x', none of the Xỉu forms contain 'tài'/'tai' — a terse call never reads
    // as the other side.
    private static readonly string[] CallTaiShort =
        ["tài", "tai", "t", "tt", "tài tài", "11", "12", "13", "14", "15", "16", "17", "18", "tài đi", "vào tài", "lên tài", "ôm tài", "theo tài"];
    private static readonly string[] CallXiuShort =
        ["xỉu", "xiu", "x", "xx", "xỉu xỉu", "4", "5", "6", "7", "8", "9", "10", "xỉu đi", "vào xỉu", "ôm xỉu", "theo xỉu"];

    private static readonly string[] WonShort = ["ngon", "ăn", "đẹp", "ez", "ngon quá", "vào", "ăn rồi", "ngon nghẻ", "chuẩn", "ngot"];
    private static readonly string[] WonShortSlang = ["ngon vl", "bú đậm", "bú đậm ae", "ăn đậm", "húp", "ngon vcl", "ăn lol"];

    private static readonly string[] LostShort = ["tạch", "toang", "gãy", "đen", "cay", "hụt", "trượt", "mất rồi", "thua", "hỏng"];
    private static readonly string[] LostShortSlang = ["vl", "vcl", "dm", "cc", "đen vl", "gãy cc", "tạch cc", "ăn lol", "clm"];

    private static readonly string[] IdleShort =
        ["alo", "alo ae", "hello ae", "ae", "ae ơi", "top", "lên", "chơi đi", "vào", "hóng", "666", "=))", "kkk", ":D", "<3", "ai còn ko", "thức ko", "vào đi ae"];
    private static readonly string[] IdleShortSlang =
        ["vl", "vcl", "dm", "clm", "cc", "meo", "cút", "bú", "hoàn cc", "trả cc", "vcl hoàn", "đm", "im đi", "nổ đi", "max cc"];

    // The idle lines that ask who is still awake: right only late at night (owner 2026-11-16, Tài Xỉu Live: "ban ngày vẫn ra câu đêm").
    private static readonly HashSet<string> NightOnly = ["ai còn thức ko", "thức ko"];
    private static readonly string[] IdleByDay = [.. Idle.Where(line => !NightOnly.Contains(line))];
    private static readonly string[] IdleShortByDay = [.. IdleShort.Where(line => !NightOnly.Contains(line))];

    /// <param name="lateNight">
    /// Whether it is late at night where the room is: false leaves out the idle lines asking who is still awake. True — the family's own bots —
    /// keeps every line as before.
    /// </param>
    public static string Compose(TaiXiuChatEvent chatEvent, bool allowSlang, Random rng, bool lateNight = true)
    {
        ArgumentNullException.ThrowIfNull(rng);
        // Up to a few tries to land within the length; the final fallback is a bare atom, which is always short.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var slang = allowSlang && attempt < 2;
            var line = rng.Next(100) < ShortChance
                ? Short(chatEvent, slang, rng, lateNight)
                : Noise(Draft(chatEvent, slang, rng, lateNight), chatEvent, rng);
            if (Fits(line))
            {
                return line;
            }
        }

        return chatEvent switch
        {
            TaiXiuChatEvent.CallTai => Pick(TaiWords, rng).ToLowerInvariant(),
            TaiXiuChatEvent.CallXiu => Pick(XiuWords, rng).ToLowerInvariant(),
            TaiXiuChatEvent.Won => "ăn rồi",
            TaiXiuChatEvent.Lost => "thua rồi",
            TaiXiuChatEvent.StreakTai => "bệt tài",
            TaiXiuChatEvent.StreakXiu => "bệt xỉu",
            TaiXiuChatEvent.Broke => "gãy cầu",
            _ => "chơi tiếp nào",
        };
    }

    private static string Draft(TaiXiuChatEvent chatEvent, bool slang, Random rng, bool lateNight) => chatEvent switch
    {
        TaiXiuChatEvent.CallTai => Call(TaiWords, TaiNumbers, slang, rng),
        TaiXiuChatEvent.CallXiu => Call(XiuWords, XiuNumbers, slang, rng),
        TaiXiuChatEvent.Won => Pick(slang && rng.Next(100) < 35 ? WonSlang : Won, rng) + Pick(WonTail, rng),
        TaiXiuChatEvent.Lost => Pick(slang && rng.Next(100) < 35 ? LostSlang : Lost, rng) + Pick(LostTail, rng),
        TaiXiuChatEvent.StreakTai => Pick(CauTai, rng),
        TaiXiuChatEvent.StreakXiu => Pick(CauXiu, rng),
        TaiXiuChatEvent.Broke => Pick(Broke, rng),
        _ => Pick(IdlePrefix, rng) + Pick(lateNight ? Idle : IdleByDay, rng) + Pick(IdleTail, rng),
    };

    private static string Call(string[] sideWords, string[] numbers, bool slang, Random rng)
    {
        var opener = slang && rng.Next(100) < 40 ? Pick(CallOpenersSlang, rng) : Pick(CallOpeners, rng);
        var side = Pick(sideWords, rng);
        var number = Pick(numbers, rng);
        var intensity = slang && rng.Next(100) < 30 ? Pick(CallIntensitySlang, rng) : Pick(CallIntensity, rng);
        var suffix = Pick(CallSuffix, rng);
        var numberPart = number.Length == 0 ? string.Empty : " " + number;
        return opener + side + numberPart + intensity + suffix;
    }

    // A terse line: a word, a letter, a number, a short curse — with its own casing and stretch (a short line carries more
    // of both than a sentence does). The side pools keep a terse call on its own side; streak/broke reuse their short pools.
    private static string Short(TaiXiuChatEvent chatEvent, bool slang, Random rng, bool lateNight)
    {
        var pool = chatEvent switch
        {
            TaiXiuChatEvent.CallTai => CallTaiShort,
            TaiXiuChatEvent.CallXiu => CallXiuShort,
            TaiXiuChatEvent.Won => slang && rng.Next(100) < 45 ? WonShortSlang : WonShort,
            TaiXiuChatEvent.Lost => slang && rng.Next(100) < 45 ? LostShortSlang : LostShort,
            TaiXiuChatEvent.StreakTai => CauTai,
            TaiXiuChatEvent.StreakXiu => CauXiu,
            TaiXiuChatEvent.Broke => Broke,
            _ => slang && rng.Next(100) < 45 ? IdleShortSlang : lateNight ? IdleShort : IdleShortByDay,
        };
        return ShortCase(Pick(pool, rng), rng);
    }

    // Casing a short line the way a real player types it: usually lower, sometimes ALL CAPS or Capitalised, now and then a
    // trailing vowel stretched ("tàiii", "xỉuu", "BÚ").
    private static string ShortCase(string token, Random rng)
    {
        var roll = rng.Next(100);
        var cased = roll < 55 ? token : roll < 80 ? token.ToUpper(Vietnamese) : Capitalize(token);
        return rng.Next(100) < 22 ? Elongate(cased, rng) : cased;
    }

    private static string Capitalize(string token) =>
        token.Length == 0 ? token : char.ToUpper(token[0], Vietnamese) + token[1..];

    // Human imperfection, applied lightly: now and then ALL CAPS for a shout, a trailing vowel stretched, a tail added
    // (an emoji or a laugh). Each is rare so the line stays readable; the stretch only touches a plain trailing vowel.
    private static string Noise(string line, TaiXiuChatEvent chatEvent, Random rng)
    {
        if (line.Length == 0)
        {
            return line;
        }

        if (rng.Next(100) < 10)
        {
            line = Elongate(line, rng);
        }

        var excitable = chatEvent is TaiXiuChatEvent.Won or TaiXiuChatEvent.CallTai or TaiXiuChatEvent.CallXiu;
        if (excitable && rng.Next(100) < 6)
        {
            line = line.ToUpper(Vietnamese);
        }

        return line;
    }

    private static string Elongate(string line, Random rng)
    {
        var last = line[^1];
        const string vowels = "aeiouy";
        if (!vowels.Contains(char.ToLowerInvariant(last), StringComparison.Ordinal))
        {
            return line;
        }

        return line + new string(last, rng.Next(2, 5));
    }

    private static bool Fits(string line)
    {
        var runes = 0;
        foreach (var _ in line.EnumerateRunes())
        {
            if (++runes > MaxLength)
            {
                return false;
            }
        }

        return runes > 0;
    }

    private static string Pick(string[] pool, Random rng) => pool[rng.Next(pool.Length)];
}

/// <summary>What a bot is reacting to, chosen by the director from the bot's OWN state and the public board.</summary>
internal enum TaiXiuChatEvent
{
    /// <summary>The bot bet Tài this round and is calling it during the betting window.</summary>
    CallTai,

    /// <summary>The bot bet Xỉu this round and is calling it.</summary>
    CallXiu,

    /// <summary>The bot won the round just revealed.</summary>
    Won,

    /// <summary>The bot lost the round just revealed.</summary>
    Lost,

    /// <summary>The public board is on a Tài run (bệt tài): streak talk, true for everyone.</summary>
    StreakTai,

    /// <summary>The public board is on a Xỉu run (bệt xỉu).</summary>
    StreakXiu,

    /// <summary>A run just broke (gãy cầu).</summary>
    Broke,

    /// <summary>Idle banter: greetings, laughs, chit-chat — context-free, always safe to say.</summary>
    Idle,
}

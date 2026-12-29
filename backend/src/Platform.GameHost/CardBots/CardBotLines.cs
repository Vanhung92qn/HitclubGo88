using System.Collections.Frozen;
using System.Globalization;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.CardBots;

/// <summary>What a bot at a card table speaks of: what its table shows everybody, or nothing of the game's — never a card (<see cref="CardBotTalk"/>).</summary>
internal enum CardTalk
{
    /// <summary>It has just sat down at a table people play at.</summary>
    Arrive,

    /// <summary>To somebody new who was dealt in.</summary>
    Welcome,

    /// <summary>It won the round.</summary>
    Won,

    /// <summary>It won a great many stakes.</summary>
    WonBig,

    /// <summary>It won its last rounds, all of them.</summary>
    WonRun,

    /// <summary>It won after a run of losses.</summary>
    WonAtLast,

    /// <summary>It lost the round.</summary>
    Lost,

    /// <summary>It lost a great many stakes.</summary>
    LostBig,

    /// <summary>It lost its last rounds, all of them.</summary>
    LostRun,

    /// <summary>To somebody else who won a great many stakes.</summary>
    Cheer,

    /// <summary>To somebody who takes long over a turn.</summary>
    Hurry,

    /// <summary>No round is on, and nobody starts one.</summary>
    Begin,

    /// <summary>Nothing in particular.</summary>
    Idle,

    /// <summary>It is about to leave.</summary>
    Leave,

    /// <summary>Back to a greeting.</summary>
    Hello,

    /// <summary>Back to somebody in a hurry.</summary>
    Patience,

    /// <summary>To somebody who complains, or lost a great many stakes.</summary>
    Comfort,

    /// <summary>To somebody who boasts.</summary>
    Tease,

    /// <summary>To somebody who says goodbye.</summary>
    Bye,

    /// <summary>To somebody who laughs.</summary>
    Laugh,
}

/// <summary>A thing to say, with the amount it is about and how many rounds of it, where it has them.</summary>
internal readonly record struct CardTopic(CardTalk Talk, long Amount = 0, int Count = 0);

/// <summary>A line, and the form it was put together from: neither is said again for a while.</summary>
internal readonly record struct CardLine(string Text, string Form);

/// <summary>What a card game's own words are: how its players hurry each other, what they say of it, and how long a turn may take before anybody does.</summary>
internal sealed record CardGameWords(TimeSpan Slow, string[] Hurry, string[] Idle);

/// <summary>
/// The words of the card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §13; the owner: bots chat as people type): short lines put together from forms
/// (<see cref="ChatForms"/>) and typed by the bot's own hand (<see cref="ChatHand"/>). No line is one of the client's quick lines, none says
/// anything of a hand, and none carries so many digits — or words the client reads as digits — that its chat box would hide it and, for ten
/// minutes, whoever wrote it (CheckContentChatInvalid.ts). Pure: the random source is given.
/// </summary>
internal static class CardBotLines
{
    /// <summary>What a player's own box takes at a card table (ChatController.ts, <c>setChatInput</c>): nobody there writes a longer line.</summary>
    public const int MostCharacters = 40;

    // The least amount worth naming.
    private const long LeastNamed = 1_000;

    private static readonly FrozenDictionary<CardTalk, string[]> Forms = new Dictionary<CardTalk, string[]>
    {
        [CardTalk.Arrive] =
        [
            "chào (cả nhà|ae|mn|bàn mình)", "hi (ae|mn|cả nhà)", "cho (mình|em) chơi với", "xin một chân (nha|nhé)", "mới vào, xin vía cái", "alo ae",
            "bàn này vui (không|ko) ae", "vào làm vài ván", "góp vui (tí|với ae)", "ngồi đây xem có đỏ hơn (ko|không)", "chuyển bàn đổi vía", "(lại|) là tui đây",
        ],
        [CardTalk.Welcome] =
        [
            "chào (bạn mới|bạn|ae|cả nhà|mn)", "hi (bạn|ae|cả nhà)", "có (người|bạn) mới kìa", "vào (việc|trận) thôi ae", "chúc ae may mắn", "hello (bạn|ae)",
            "thêm người thêm vui", "chơi vui nha (ae|bạn|)", "đông vui rồi đây", "nay ai đỏ đây", "xin chào xin chào", "chào nha, chơi nhẹ thôi",
        ],
        [CardTalk.Won] =
        [
            "+{a}", "(húp|lụm|được|xin) {a}", "ăn (rồi|nhẹ|tí)", "có ăn (là vui|rồi)", "(ấm|thơm|ngọt)", "nhẹ nhàng (thôi|)", "{a} (nha|nhé) ae", "được ván này",
            "may (quá|thật|ghê)", "hên (thôi|ghê)", "(cảm ơn|xin) ae", "trời thương", "vía tốt (ghê|rồi)", "thắng nhẹ cho vui", "ván này (được|ổn) đấy",
            "ly cà phê sáng mai", "đang vào form", "(khà khà|hehe) {a}", "nhận {a} nha", "vậy là có ăn", "cũng ra gì đấy chứ", "ván này đẹp", "nay ngồi đúng chỗ rồi",
            "ăn cái này đi ngủ được rồi", "lụm lẹ {a}",
        ],
        [CardTalk.WonBig] =
        [
            "húp (đậm|đẫm)", "{a} (quá đã|ấm luôn|ngon)", "ăn (đậm|dày) rồi", "quá đã", "ván này đáng (thật|ghê)", "(ôi|trời) {a}", "về bờ (rồi|luôn)", "(đỏ|đã) quá",
            "một ván bằng cả buổi", "sướng (quá|run người)", "tim đập nhanh ghê", "ấm cả ngày", "+{a} (chất|đỉnh)", "ăn dày thế này (mới|) đã", "{a} trong một ván",
        ],
        [CardTalk.WonRun] =
        [
            "{n} ván liền (rồi|nha|)", "thắng {n} ván liền ảo (ghê|thật)", "đang đỏ đừng cản", "nay (số|vía) đẹp (ghê|)", "ngồi ghế này là ăn", "dây đỏ (rồi|)",
            "có ai cản được không", "bàn này hợp mình (ghê|)", "ăn {n} ván rồi", "nay gánh cả bàn", "tay đang (nóng|thơm)",
        ],
        [CardTalk.WonAtLast] =
        [
            "cuối cùng cũng ăn", "giờ mới được một ván", "hết đen rồi", "(gỡ|có) lại {a}", "gỡ từ từ thôi", "thấy (bờ|ánh sáng) rồi", "đổi vận rồi đây", "chờ mãi mới có ván này",
            "ơn trời", "thua mãi giờ mới ăn",
        ],
        [CardTalk.Lost] =
        [
            "-{a}", "mất {a} (rồi|)", "(bay|đi) {a}", "đen (quá|thật|ghê)", "xui (thật|quá)", "hụt (rồi|mất)", "tiếc (ghê|quá|thật)", "ván sau gỡ", "cay (thật|ghê)",
            "chưa vào form", "tạch (rồi|)", "chán (thật|ghê)", "không sao còn ván sau", "nhả tí thôi", "nay số nhọ (quá|)", "đánh thế mà vẫn thua", "cúng bàn {a}",
            "ngồi (sai ghế|nhầm chỗ) rồi", "thua cái đã", "rồi, xong {a}", "ván này coi như bỏ", "ủa thua luôn", "đi mua muối đây",
        ],
        [CardTalk.LostBig] =
        [
            "mất {a} (đau|xót) quá", "đau (quá|thật)", "bay {a} nhanh quá", "xa bờ (rồi|quá)", "ván này (đau|thấm)", "-{a} khóc", "(về|chuẩn bị về) quê",
            "ôi {a} của tôi", "(sốc|choáng) nhẹ", "ván này cay thật", "nghỉ uống nước cái", "tím mặt", "thủng túi (rồi|mất)", "{a} đi không lời từ biệt", "thở cái đã",
        ],
        [CardTalk.LostRun] =
        [
            "{n} ván chưa (ăn|thắng)", "thua {n} ván liền", "nhọ {n} ván rồi", "đổi (vía|ghế) thôi", "ai giải đen (cho|) với", "bao giờ mới ăn (đây|trời)", "đi rửa mặt (cái|phát) đã",
            "nay ra đường quên xem ngày", "chưa thấy bờ đâu", "đi liền {n} ván rồi", "xin vía ae",
        ],
        [CardTalk.Cheer] =
        [
            "chúc mừng (nha|nhé|)", "đỉnh (thật|quá|)", "ghê (thật|vậy)", "số (hưởng|đỏ) thật", "xin (tí|ít) vía", "nhất bạn", "ăn dày thế", "khao (đi|cả bàn đi)", "kinh (thật|quá)",
            "đỏ thế", "gặp cao thủ rồi", "chịu (luôn|thật)", "hay đấy", "ván đẹp", "bái phục", "ngưỡng mộ ghê", "đang đỏ kìa ae",
        ],
        [CardTalk.Begin] =
        [
            "bắt đầu (đi|thôi) ae", "chia bài (đi|thôi) ae", "chủ bàn (đâu rồi|ơi)", "sẵn sàng chưa ae", "vào ván thôi", "làm ván nữa (đi|nào)", "chờ gì nữa ae", "ván mới (đi|nào|thôi)",
            "chơi tiếp chứ ae", "bấm bắt đầu đi chủ bàn", "ngồi chờ hơi lâu rồi đấy", "đủ người chưa ae",
        ],
        [CardTalk.Idle] =
        [
            "nay (đông|vắng) (nhỉ|ghê)", "ai cà phê chưa", "đang trốn việc chơi tí", "chơi vui là chính", "nghe nhạc chơi bài là phê", "vừa ăn vừa chơi", "mạng hơi lag",
            "xong bàn này đi (tắm|ăn)", "đói (quá|rồi)", "mấy giờ rồi ae", "mai được nghỉ không ae", "nhà gọi rồi mà chưa về", "pin sắp hết", "chơi nhỏ thôi cho lâu",
            "bàn này vui (ghê|phết)", "ngồi bàn này từ nãy giờ", "lâu lâu mới vào lại", "vừa xem bóng vừa chơi", "ae bàn này hiền ghê", "ai chơi lâu chưa", "ván nữa rồi nghỉ",
            "nói nghỉ mà chưa nghỉ được", "trà đá không ae", "cuối tuần đi đâu ae", "chơi từ từ thôi ae", "ae quê đâu thế", "đang nằm chơi", "ngồi máy tính mỏi lưng ghê",
            "nay ai đỏ nhất bàn", "mấy bàn bên đông ghê", "có ai chơi từ sáng không", "chơi cho đỡ buồn", "tay run ghê", "con mèo nằm lên bàn phím", "ae im thế", "nói gì đi ae",
            "đang chờ đồ ăn tới", "chơi xong ván này rửa bát", "vui là được ae ạ", "mắt mờ rồi",
        ],
        [CardTalk.Leave] =
        [
            "(mình|t|em) (nghỉ|out) đây", "nghỉ tí ae", "đi ăn đã", "bye (ae|cả nhà)", "chơi tiếp nha ae", "hẹn ae lần sau", "bận tí việc", "off đây ae", "thôi (nghỉ|về) đây",
            "pp ae", "đi có việc tí", "ae ở lại vui", "đứng dậy đi lại tí",
        ],
        [CardTalk.Hello] = ["chào (bạn|bác|)", "hi (bạn|)", "hello (bạn|)", "chào nha", "chơi vui nha", "chào chào", "alo alo", "hi hi"],
        [CardTalk.Patience] =
        [
            "từ từ (đã|nào|thôi)", "gấp gì bạn", "bình tĩnh nào", "nghĩ tí đã chứ", "đợi tí", "từ từ rồi cũng xong", "gì mà vội thế", "khoan đã nào", "có ngay có ngay",
        ],
        [CardTalk.Comfort] =
        [
            "ván sau gỡ lại thôi", "cố lên (bạn|ae)", "từ từ gỡ bạn", "không sao còn dài", "bình tĩnh nào", "chia buồn (nha|nhé)", "rồi sẽ đỏ thôi", "thua keo này bày keo khác",
            "nay ai cũng có lúc đen", "thôi còn ván sau", "gỡ được mà",
        ],
        [CardTalk.Tease] =
        [
            "ghê (vậy|thật)", "đỏ thế", "nhường ae với", "xin vía", "ván sau tính tiếp", "chờ đó", "chưa hết ngày đâu", "cho xin tí", "căng đấy", "nay tự tin ghê", "để xem",
        ],
        [CardTalk.Bye] = ["bye (bạn|nha|)", "pp nha", "mai gặp", "đi sớm thế", "nghỉ sớm vậy", "lần sau gặp", "ok bye", "nghỉ ngơi nha"],
        [CardTalk.Laugh] = ["haha", "hihi", "kkk", "cười gì (thế|vậy)", "vui ghê", "hehe"],
    }.ToFrozenDictionary();

    // What any game's players say to somebody slow.
    private static readonly string[] AnyHurry =
    [
        "nhanh (lên|nào) ae", "lâu (thế|vậy|quá)", "ngủ (quên|gật) rồi à", "tới ai (thế|vậy)", "ai đang nghĩ (đấy|thế)", "mau mau nào", "chờ dài cổ", "mạng lag à", "hóng quá",
        "còn đó không bạn", "đến lượt ai (đấy|nhỉ)", "nghĩ kỹ ghê", "lẹ lẹ nào", "đi đâu rồi bạn ơi", "chờ mòn mỏi", "pha ấm trà xong rồi đây",
    ];

    private static readonly string[] ShedHurry = ["đánh đi bạn", "đánh lẹ ae ơi", "ra bài đi nào", "đánh gì cũng được mà"];
    private static readonly string[] BetHurry = ["theo hay úp nào", "quyết đi bạn", "theo không bạn ơi", "nghĩ kỹ thế"];

    private static readonly string[] TienLenIdle = ["tiến lên phải lì", "giữ heo lâu dễ thối lắm", "đánh bài này vui nhất", "đánh nhanh cho vui ae", "về nhất mới sướng"];
    private static readonly string[] SamIdle = ["sâm bị chặn là đau lắm", "báo sâm phải gan", "chơi sâm hồi hộp thật", "sâm căng não ghê"];
    private static readonly string[] LiengIdle = ["liêng chơi cân não ghê", "tố ít thôi ae", "liêng là phải lì", "chơi liêng nhức đầu thật"];
    private static readonly string[] XiToIdle = ["xì tố cân não ghê", "tố nhẹ nhẹ cho vui", "chơi xì tố phải lì", "theo mãi mệt ghê"];
    private static readonly string[] PokerIdle = ["poker cần kiên nhẫn", "chơi poker nhức đầu thật", "bớt tất tay ae ơi", "chip ít chơi kỹ tí", "poker đêm là phê"];
    private static readonly string[] PhomIdle = ["phỏm phải nhớ bài mới hay", "đánh phỏm vui nhất", "chơi phỏm như hồi sinh viên", "ù một ván là ấm"];
    private static readonly string[] MauBinhIdle = ["xếp binh đau đầu thật", "xếp kỹ kẻo lủng ae", "sợ nhất là binh lủng", "chơi binh phải từ từ"];
    private static readonly string[] CatteIdle = ["chơi catte vui phết", "catte phải giữ bài", "vòng cuối mới hồi hộp", "chưa có tùng là run"];
    private static readonly string[] CaoRuaIdle = ["cào rùa nhanh gọn", "lật bài mà run tay", "cào rùa chơi hên xui thôi", "nặn từ từ cho hồi hộp"];

    private static readonly CardGameWords Any = new(TimeSpan.FromSeconds(10), AnyHurry, []);

    /// <summary>The words of each card game, by its canonical id; a game without any of its own has <see cref="Any"/>'s.</summary>
    private static readonly FrozenDictionary<int, CardGameWords> Games = new Dictionary<int, CardGameWords>
    {
        [6] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. BetHurry], PokerIdle),
        [603] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. ShedHurry], CatteIdle),
        [604] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, "lật bài đi ae", "mở bài lẹ nào", "nặn gì lâu thế"], CaoRuaIdle),
        [2001] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. ShedHurry], [.. TienLenIdle, "đếm lá căng lắm", "còn nhiều lá là đau"]),
        [2002] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. ShedHurry], SamIdle),

        // Everybody lays out thirteen cards at once, a minute and a half of them: nobody is slow before half a minute of silence.
        [2004] = new(TimeSpan.FromSeconds(35), [.. AnyHurry, "xếp xong chưa bạn", "xếp kỹ thế", "xếp gì lâu thế", "mở bài đi ae"], MauBinhIdle),
        [2005] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. BetHurry], LiengIdle),
        [2007] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. BetHurry], XiToIdle),
        [2008] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. ShedHurry], PhomIdle),
        [3001] = new(TimeSpan.FromSeconds(10), [.. AnyHurry, .. ShedHurry], [.. TienLenIdle, "tiến lên miền nam là nhất"]),
    }.ToFrozenDictionary();

    private static readonly string[] Night = ["khuya rồi vẫn đông nhỉ", "chưa ngủ à ae", "mai còn đi làm nữa", "ván cuối rồi đi ngủ", "khuya thế này đói ghê", "thức khuya hại da lắm ae"];
    private static readonly string[] Morning = ["sáng ra làm vài ván", "cà phê chưa ae", "chào buổi sáng", "mới sáng đã đông thế", "ăn sáng chưa ae", "đi làm mà vẫn ngó tí"];
    private static readonly string[] Noon = ["nghỉ trưa làm vài ván", "cơm nước gì chưa ae", "trưa không ngủ à ae", "ăn xong vào làm tí"];
    private static readonly string[] Evening = ["tối nay đông vui phết", "tan làm rồi vào chơi tí", "cơm tối xong là vào ngay", "tối nay xem ai đỏ", "tắm xong vào chơi là phê"];

    private static readonly FrozenSet<CardTalk> Glad = FrozenSet.ToFrozenSet([CardTalk.Won, CardTalk.WonBig, CardTalk.WonRun, CardTalk.WonAtLast, CardTalk.Cheer, CardTalk.Tease]);
    private static readonly FrozenSet<CardTalk> Sorry = FrozenSet.ToFrozenSet([CardTalk.Lost, CardTalk.LostBig, CardTalk.LostRun]);
    private static readonly string[] Laughs = [" =))", " =)))", " haha", " hihi", " kkk", " :))", " hehe", " :v"];
    private static readonly string[] Sighs = [" =((", " :((", " huhu", "...", " hic"];

    // What somebody else's line is about, by the words in it without their marks: the first that is there. Whole words; a line that asks
    // about a bot is nothing's.
    private static readonly (string Words, CardTalk Answer)[] Heard =
    [
        ("bye", CardTalk.Bye), ("pp", CardTalk.Bye), ("off", CardTalk.Bye), ("di ngu", CardTalk.Bye), ("nghi day", CardTalk.Bye), ("nghi thoi", CardTalk.Bye), ("hen gap", CardTalk.Bye),
        ("chao", CardTalk.Hello), ("hi", CardTalk.Hello), ("hello", CardTalk.Hello), ("helo", CardTalk.Hello), ("alo", CardTalk.Hello), ("hey", CardTalk.Hello),
        ("haha", CardTalk.Laugh), ("hihi", CardTalk.Laugh), ("hehe", CardTalk.Laugh), ("kkk", CardTalk.Laugh), ("=))", CardTalk.Laugh), ("=)))", CardTalk.Laugh), (":))", CardTalk.Laugh),
        ("den luot", CardTalk.Patience), ("nhanh", CardTalk.Patience), ("le", CardTalk.Patience), ("lau", CardTalk.Patience), ("mau", CardTalk.Patience),
        ("danh di", CardTalk.Patience), ("suy nghi", CardTalk.Patience), ("nghi gi", CardTalk.Patience),
        ("den", CardTalk.Comfort), ("thua", CardTalk.Comfort), ("xui", CardTalk.Comfort), ("chan", CardTalk.Comfort), ("tach", CardTalk.Comfort), ("toang", CardTalk.Comfort),
        ("cay", CardTalk.Comfort), ("nho", CardTalk.Comfort), ("dau qua", CardTalk.Comfort), ("mat het", CardTalk.Comfort),
        ("thang", CardTalk.Tease), ("hup", CardTalk.Tease), ("chap", CardTalk.Tease), ("an roi", CardTalk.Tease), ("an het", CardTalk.Tease), ("am roi", CardTalk.Tease), ("yeah", CardTalk.Tease),
    ];

    private static readonly FrozenSet<string> OfABot = FrozenSet.ToFrozenSet(["bot", "auto", "robot", "tool", "hack"]);

    /// <summary>The game's own words, or any game's.</summary>
    public static CardGameWords Of(int gameId) => Games.GetValueOrDefault(gameId, Any);

    /// <summary>
    /// A line about <paramref name="topic"/> at a table of game <paramref name="gameId"/>, typed by <paramref name="hand"/> at
    /// <paramref name="hour"/> o'clock (Vietnam), or null when what was drawn needs an amount or a count the topic has not got, or is longer
    /// than a player's box takes: the caller draws again.
    /// </summary>
    public static CardLine? Compose(CardTopic topic, int gameId, ChatHand hand, int hour, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var form = ChatForms.Pick(PoolOf(topic.Talk, Of(gameId), hour, random), random);
        if ((form.Contains("{a}", StringComparison.Ordinal) && topic.Amount < LeastNamed) || (form.Contains("{n}", StringComparison.Ordinal) && topic.Count < 2))
        {
            return null;
        }

        var glad = Glad.Contains(topic.Talk);
        var sorry = Sorry.Contains(topic.Talk);
        var words = ChatForms.Line([form], random)
            .Replace("{a}", Money(topic.Amount, random), StringComparison.Ordinal)
            .Replace("{n}", topic.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Trim();
        var line = hand.Write(hand.Slang && (glad || sorry) && random.Next(100) < 18 ? words + ChatForms.Pick([" vl", " vãi", " vcl"], random) : words, random);
        if ((glad || sorry) && random.Next(100) < 28 && ChatForms.Pick(glad ? Laughs : Sighs, random) is var tail && line.Length + tail.Length <= MostCharacters)
        {
            line += tail;
        }

        return line.Length <= MostCharacters ? new CardLine(line, form) : null;
    }

    /// <summary>
    /// What a bot may say back to somebody's line, or null for one it lets pass: most lines, and every line that asks about a bot — a bot
    /// never says it is none.
    /// </summary>
    public static CardTalk? AnswerTo(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var words = line.Split([' ', ',', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries).Select(ChatHand.KeyOf).ToList();
        if (words.Exists(OfABot.Contains))
        {
            return null;
        }

        var said = $" {string.Join(' ', words)} ";
        foreach (var (heard, answer) in Heard)
        {
            if (said.Contains($" {heard} ", StringComparison.Ordinal))
            {
                return answer;
            }
        }

        return null;
    }

    /// <summary>An amount as players write it, cut down to its first figures: 350k · 1tr2 · 12 củ · 1 tỷ 2.</summary>
    internal static string Money(long amount, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return amount switch
        {
            < 1_000_000 => $"{amount / 1_000}k",
            < 1_000_000_000 => Parted(amount, 1_000_000, ChatForms.Pick(["tr", "tr", "m", " củ"], random)),
            _ => Parted(amount, 1_000_000_000, ChatForms.Pick([" tỷ", "tỷ"], random)),
        };
    }

    private static string Parted(long amount, long unit, string name)
    {
        var whole = amount / unit;
        var tenth = amount % unit * 10 / unit;
        return whole >= 10 || tenth == 0 ? $"{whole}{name}" : name.StartsWith(' ') ? $"{whole}{name} {tenth}" : $"{whole}{name}{tenth}";
    }

    private static string[] PoolOf(CardTalk talk, CardGameWords words, int hour, Random random) => talk switch
    {
        CardTalk.Hurry => words.Hurry,
        CardTalk.Idle when words.Idle.Length > 0 && random.Next(100) < 22 => words.Idle,
        CardTalk.Idle when random.Next(100) < 25 => hour switch
        {
            >= 23 or < 5 => Night,
            < 11 => Morning,
            < 14 => Noon,
            >= 18 => Evening,
            _ => Forms[CardTalk.Idle],
        },
        _ => Forms[talk],
    };
}
